using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Dashboard;

/// <summary>
/// Builds the doctor dashboard from what HIS holds (issue #1, "Dashboard widgets"). The queries are in <see cref="DashboardQueries"/>;
/// this class reads the OR times, places readings against the surgery, and decides what needs the doctor's attention.
/// </summary>
public sealed class DashboardService(IDashboardQueries q, IOptions<DashboardOptions> options)
{
    private readonly DashboardOptions _o = options.Value;

    /// <summary>The cards shown in "Recent surgeries": the latest of the period.</summary>
    public const int CardsShown = 12;

    public DashboardSettings Settings => new(_o.HewsThreshold, _o.LateStartMinutes, _o.SurgeryWindowHours, _o.RecoveryHours, _o.AttentionLookbackDays);

    /// <summary>
    /// The whole dashboard at once (the sections below, together). The page loads each section on its own request instead,
    /// so a slow one does not hold up the rest.
    /// </summary>
    public async Task<DashboardDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, DateTime now, CancellationToken ct)
    {
        var attention = AttentionAsync(doctor, from, to, now, ct);
        var recovery = RecoveryAsync(doctor, now, ct);
        var cards = SurgeryCardsAsync(doctor, from, to, ct);
        var disruptions = DisruptionsAsync(doctor, from, to, ct);
        var orTime = OrTimeAsync(doctor, from, to, ct);
        await Task.WhenAll(attention, recovery, cards, disruptions, orTime);
        return new DashboardDto(
            new DoctorRef(doctor.DoctorId, doctor.DoctorName), from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), now, Settings,
            attention.Result, recovery.Result, cards.Result, disruptions.Result, orTime.Result);
    }

    private static (DateTime From, DateTime ToExclusive) Range(DateOnly from, DateOnly to) =>
        (from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue));

    /// <summary>Patient names and procedures (HIS functions), only for the reservations a section shows.</summary>
    private async Task<(Func<int, string?> Name, Func<int, string?> Procedures)> NamesAsync(IEnumerable<int> reservationIds, CancellationToken ct)
    {
        var ids = reservationIds.Distinct().ToList();
        var info = (await q.ReservationInfoAsync(ids, ct)).ToDictionary(r => r.ReservationId);
        return (id => info.TryGetValue(id, out var i) ? Tidy(i.PatientName) : null,
                id => info.TryGetValue(id, out var i) ? Lines(i.Procedures) : null);
    }

    private sealed record Recovering(SurgeryRow Row, DateTime End, List<RecoveryPoint> Points);

    /// <summary>Surgeries that ended within the last RecoveryHours, with their vitals (by admission and a time window).</summary>
    private async Task<List<Recovering>> RecoveringAsync(int doctorId, DateTime now, CancellationToken ct)
    {
        var today = now.Date;
        var recent = await q.SurgeryTimesAsync(doctorId, today.AddDays(-1 - _o.RecoveryHours / 24 - 1), today.AddDays(1), ct);
        var recovering = recent
            .Select(s => (Row: s, End: HisTime.Span(s.OperationDate, s.ActualStart, s.ActualEnd).End))
            .Where(x => x.End is { } e && e <= now && now - e <= TimeSpan.FromHours(_o.RecoveryHours))
            .Select(x => (x.Row, End: x.End!.Value))
            .ToList();
        if (recovering.Count == 0) return [];
        var vitals = await q.VitalsAsync(
            recovering.Where(r => r.Row.AdmissionNo > 0).Select(r => r.Row.AdmissionNo).Distinct().ToList(),
            recovering.Min(r => r.End).Date.AddDays(-1), now.AddDays(1).Date, ct);
        return recovering.Select(r => new Recovering(r.Row, r.End, PointsFor(r.Row, r.End, vitals, now))).ToList();
    }

    // ── 1. Needs my attention: lab results for the surgeries of the period (the patient list's); the rest as of now ──
    public async Task<AttentionSection> AttentionAsync(DoctorInfo doctor, DateOnly from, DateOnly to, DateTime now, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        var today = now.Date;
        var id = doctor.DoctorId;
        var upcomingT = q.UpcomingAsync(id, today, today.AddDays(2 + _o.SurgeryWindowHours / 24), ct);
        var bookingsT = q.UnconfirmedBookingsAsync(id, today.AddDays(-_o.AttentionLookbackDays), ct);
        var labsT = q.UnreviewedLabsAsync(id, f, t, ct);
        var recoveringT = RecoveringAsync(id, now, ct);
        await Task.WhenAll(upcomingT, bookingsT, labsT, recoveringT);

        var readiness = ReadinessItems(upcomingT.Result, now);
        var hews = recoveringT.Result.Select(r => HewsAlert(r.Row, r.End, r.Points)).Where(a => a is not null).Select(a => a!).ToList();
        var (name, _) = await NamesAsync(labsT.Result.Select(l => l.ReservationId)
            .Concat(readiness.Select(r => r.ReservationId)).Concat(hews.Select(h => h.ReservationId!.Value)), ct);

        var items = new List<AttentionItem>();
        items.AddRange(LabItems(labsT.Result, name));
        items.AddRange(readiness.Select(r => r.Item with { PatientName = name(r.ReservationId) }));
        items.AddRange(BookingItems(bookingsT.Result, now));
        items.AddRange(hews.Select(h => h with { PatientName = name(h.ReservationId!.Value) }));
        var ordered = items
            .OrderBy(i => UrgencyRank(i.Urgency)).ThenBy(i => i.At ?? DateTime.MaxValue).ThenBy(i => i.PatientName)
            .ToList();
        return new AttentionSection(ordered, ordered.Count(i => i.Urgency == "critical"), ordered.Count(i => i.Urgency == "high"), ordered.Count(i => i.Urgency == "normal"));
    }

    // ── 2. Post-op recovery trend: as of now ──
    public async Task<IReadOnlyList<RecoveryPatient>> RecoveryAsync(DoctorInfo doctor, DateTime now, CancellationToken ct)
    {
        var recovering = await RecoveringAsync(doctor.DoctorId, now, ct);
        if (recovering.Count == 0) return [];
        var (name, procs) = await NamesAsync(recovering.Select(r => r.Row.ReservationId), ct);
        return recovering.Select(r => new RecoveryPatient(
                r.Row.ReservationId, r.Row.AdmissionNo, r.Row.PatientId, name(r.Row.ReservationId), procs(r.Row.ReservationId), r.End,
                Math.Round((now - r.End).TotalHours, 1), LatestHews(r.Points, r.End), HewsKind(r.Points, r.End), r.Points))
            .OrderBy(p => AlertRank(p.Alert)).ThenBy(p => p.HoursSinceSurgery).ToList();
    }

    // ── 3. Recent surgeries (cards): the period ──
    public async Task<IReadOnlyList<SurgeryCard>> SurgeryCardsAsync(DoctorInfo doctor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        var cards = await q.SurgeriesAsync(doctor.DoctorId, f, t, CardsShown, ct);
        if (cards.Count == 0) return [];
        var (name, procs) = await NamesAsync(cards.Select(c => c.ReservationId), ct);
        return cards.Select(c => Card(c, name(c.ReservationId), procs(c.ReservationId))).ToList();
    }

    // ── 4. Cancellations and reschedules: the period ──
    public async Task<DisruptionSection> DisruptionsAsync(DoctorInfo doctor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        return Disruptions(await q.DisruptionsAsync(doctor.DoctorId, f, t, ct));
    }

    // ── 5. Booked against actual OR time: the period ──
    public async Task<OrTimeSection> OrTimeAsync(DoctorInfo doctor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        var surgeries = await q.SurgeryTimesAsync(doctor.DoctorId, f, t, ct);
        var procs = await q.ProceduresAsync(surgeries.Select(s => s.ReservationId).ToList(), ct);
        var mainProcedure = procs.GroupBy(p => p.ReservationId)
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.LineItemNo).First().ProcedureName ?? g.First().ProcedureId);
        return OrTime(surgeries, mainProcedure);
    }

    /// <summary>HIS names come with empty parts (a missing middle name leaves two spaces).</summary>
    private static string? Tidy(string? text) => string.IsNullOrWhiteSpace(text) ? null : Regex.Replace(text.Trim(), @"\s+", " ");

    /// <summary>HIS lists the procedures one per line; on a card they read as "a; b".</summary>
    private static string? Lines(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : string.Join("; ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // ── 1. Needs my attention ──

    private static int UrgencyRank(string urgency) => urgency switch { "critical" => 0, "high" => 1, _ => 2 };

    private IEnumerable<AttentionItem> LabItems(IReadOnlyList<LabAlertRow> labs, Func<int, string?> name)
    {
        foreach (var g in labs.GroupBy(l => l.ReservationId))
        {
            var rows = g.OrderByDescending(l => l.Critical).ThenBy(l => l.ResultedOn).ToList();
            var critical = rows.Count(l => l.Critical);
            var shown = string.Join(", ", rows.Take(3).Select(l => $"{l.TestName ?? "Test"} {l.Value}{(string.IsNullOrWhiteSpace(l.Flag) ? "" : $" ({l.Flag.Trim()})")}".Trim()));
            var more = rows.Count > 3 ? $" and {rows.Count - 3} more" : "";
            yield return new AttentionItem(
                "labs", critical > 0 ? "critical" : "normal",
                critical > 0 ? $"{critical} critical lab result{(critical > 1 ? "s" : "")} not reviewed" : $"{rows.Count} abnormal lab result{(rows.Count > 1 ? "s" : "")} not reviewed",
                shown + more, rows[0].PatientId, name(g.Key), g.Key, rows[0].AdmissionNo > 0 ? rows[0].AdmissionNo : null, null,
                rows.Min(l => l.ResultedOn));
        }
    }

    private sealed record Ready(int ReservationId, AttentionItem Item);

    /// <summary>A surgery within the window whose pre-op labs, pre-anaesthesia assessment or checklist are not done.</summary>
    private List<Ready> ReadinessItems(IReadOnlyList<UpcomingRow> upcoming, DateTime now)
    {
        var list = new List<Ready>();
        foreach (var u in upcoming)
        {
            var start = HisTime.At(u.OperationDate, u.TimeStart) ?? u.OperationDate.Date;
            if (start > now.AddHours(_o.SurgeryWindowHours) || start < now.AddHours(-2)) continue;
            var missing = new List<string>();
            if (!u.LabsResulted) missing.Add(u.LabsOrdered ? "Pre-op labs not resulted" : "No pre-op labs ordered");
            if (!u.HasPreAnaesthesia) missing.Add("No pre-anaesthesia assessment");
            if (!u.ChecklistSigned) missing.Add("Pre-op checklist not signed");
            var unfit = Journey.OrFlow.IsUnfit(u.EvalResultCode, u.EvalResult);
            if (unfit) missing.Insert(0, $"Anaesthesia evaluation: {u.EvalResult}");
            if (missing.Count == 0) continue;
            var hours = (start - now).TotalHours;
            var when = hours < 0 ? "planned start has passed" : hours < 1 ? "starts within the hour" : $"starts in {Math.Round(hours)} h";
            list.Add(new Ready(u.ReservationId, new AttentionItem(
                "readiness", hours <= 6 || unfit ? "critical" : "high", unfit ? $"Surgery {when}: patient unfit for anaesthesia" : $"Surgery {when}: not ready",
                string.Join("; ", missing),
                u.PatientId, null, u.ReservationId, u.AdmissionNo > 0 ? u.AdmissionNo : null, null, start)));
        }
        return list;
    }

    private static IEnumerable<AttentionItem> BookingItems(IReadOnlyList<BookingRow> bookings, DateTime now)
    {
        foreach (var b in bookings)
        {
            var planned = b.Planned;
            var soon = planned is { } p && p - now <= TimeSpan.FromHours(48);
            var detail = planned is { } pl ? $"Planned {pl:ddd d MMM HH:mm}; requested {b.RequestDate:d MMM}" : $"Requested {b.RequestDate:d MMM}";
            yield return new AttentionItem(
                "booking", soon ? "high" : "normal", "OR booking request not confirmed", detail,
                b.PatientId, Tidy(b.PatientName), null, null, b.BookingNo, planned ?? b.RequestDate);
        }
    }

    // ── 2. Post-op recovery trend ──

    private static DateTime ReadingTime(VitalRow v) => HisTime.At(v.VitalSignDate, v.ActualTimeTaken) ?? v.VitalSignDate;

    private static List<RecoveryPoint> PointsFor(SurgeryRow s, DateTime end, IReadOnlyList<VitalRow> vitals, DateTime now) =>
        s.AdmissionNo <= 0 ? [] : vitals
            .Where(v => v.AdmissionNo == s.AdmissionNo)
            .Select(v => (V: v, At: ReadingTime(v)))
            .Where(x => x.At >= end.AddHours(-12) && x.At <= now)
            .OrderBy(x => x.At)
            .Select(x => new RecoveryPoint(x.At, x.V.Systolic, x.V.Diastolic, x.V.Pulse, x.V.Temperature, x.V.Spo2, x.V.Hews))
            .ToList();

    private static List<int> PostOpHews(IReadOnlyList<RecoveryPoint> points, DateTime end) =>
        points.Where(p => p.At >= end && p.Hews is not null).Select(p => p.Hews!.Value).ToList();

    private static int? LatestHews(IReadOnlyList<RecoveryPoint> points, DateTime end) => PostOpHews(points, end) is { Count: > 0 } h ? h[^1] : null;

    /// <summary>"above": the latest post-op HEWS is at or over the threshold. "rising": it went up by 2 or more since the reading before, or up on each of the last three.</summary>
    private string? HewsKind(IReadOnlyList<RecoveryPoint> points, DateTime end)
    {
        var h = PostOpHews(points, end);
        if (h.Count == 0) return null;
        if (h[^1] >= _o.HewsThreshold) return "above";
        if (h.Count >= 2 && h[^1] - h[^2] >= 2) return "rising";
        if (h.Count >= 3 && h[^1] > h[^2] && h[^2] > h[^3]) return "rising";
        return null;
    }

    private AttentionItem? HewsAlert(SurgeryRow s, DateTime end, IReadOnlyList<RecoveryPoint> points)
    {
        var kind = HewsKind(points, end);
        if (kind is null) return null;
        var h = PostOpHews(points, end);
        var last = points.Last(p => p.At >= end && p.Hews is not null);
        var detail = kind == "above"
            ? $"HEWS {h[^1]} at {last.At:ddd HH:mm}, at or above the threshold of {_o.HewsThreshold}"
            : $"HEWS rising: {string.Join(" → ", h.TakeLast(3))} (latest at {last.At:ddd HH:mm}; threshold {_o.HewsThreshold})";
        return new AttentionItem(
            "hews", kind == "above" ? "critical" : "high", kind == "above" ? "Post-op HEWS above the threshold" : "Post-op HEWS rising", detail,
            s.PatientId, null, s.ReservationId, s.AdmissionNo > 0 ? s.AdmissionNo : null, null, last.At);
    }

    private static int AlertRank(string? alert) => alert switch { "above" => 0, "rising" => 1, _ => 2 };

    // ── 3. Surgery summary cards ──

    private SurgeryCard Card(SurgeryRow s, string? name, string? procedures)
    {
        var planned = HisTime.Span(s.OperationDate, s.TimeStart, s.TimeEnd);
        var actual = HisTime.Span(s.OperationDate, s.ActualStart, s.ActualEnd);
        var histo = s.Specimens == 0 ? "none" : s.HistoTotal == 0 ? "no-order" : s.HistoBack >= s.HistoTotal ? "back" : "pending";
        return new SurgeryCard(
            s.ReservationId, s.AdmissionNo, s.PatientId, name, procedures, s.Surgeon?.Trim(), s.Theatre?.Trim(), s.OperationDate,
            planned.Start, planned.End, actual.Start, actual.End, HisTime.Minutes(planned), HisTime.Minutes(actual), Delay(planned, actual),
            AnesthesiaLabel(s.AnesthesiaType), string.IsNullOrWhiteSpace(s.Asa) ? null : s.Asa.Trim(),
            string.IsNullOrWhiteSpace(s.BloodLoss) ? null : s.BloodLoss.Trim(), string.IsNullOrWhiteSpace(s.Complications) ? null : s.Complications.Trim(),
            s.Specimens, histo);
    }

    private string? AnesthesiaLabel(int? type) =>
        type is null ? null : _o.AnesthesiaTypes.TryGetValue(type.Value, out var label) ? label : $"Type {type}";

    private static int? Delay((DateTime? Start, DateTime? End) planned, (DateTime? Start, DateTime? End) actual) =>
        planned.Start is { } p && actual.Start is { } a ? (int)Math.Round((a - p).TotalMinutes) : null;

    // ── 4. Cancellations and reschedules ──

    /// <summary>A keyword matches at the start of a word, so "lab" finds "labs" but not "unavailable".</summary>
    private bool IsPreOp(string reason) =>
        _o.PreOpReasonKeywords.Any(k => !string.IsNullOrWhiteSpace(k) && Regex.IsMatch(reason, @"\b" + Regex.Escape(k.Trim()), RegexOptions.IgnoreCase));

    private DisruptionSection Disruptions(IReadOnlyList<DisruptionRow> rows)
    {
        var typed = rows.Select(r =>
        {
            var recorded = !string.IsNullOrWhiteSpace(r.ReasonText) || r.ReasonCode is not null;
            var reason = !string.IsNullOrWhiteSpace(r.ReasonText) ? r.ReasonText.Trim()
                : r.ReasonCode is not null ? $"Reason {r.ReasonType}/{r.ReasonCode} (no text in HIS)" : "No reason recorded";
            return (Row: r, Reason: reason, Recorded: recorded, PreOp: recorded && IsPreOp(reason));
        }).ToList();

        var cancelled = typed.Count(t => t.Row.Kind == "Cancelled");
        var rescheduled = typed.Count(t => t.Row.Kind == "Rescheduled");
        var preOp = typed.Count(t => t.PreOp);
        var byReason = typed.GroupBy(t => t.Reason)
            .Select(g => new ReasonCount(g.Key, g.Count(t => t.Row.Kind == "Cancelled"), g.Count(t => t.Row.Kind == "Rescheduled"), g.Count(), g.First().PreOp))
            .OrderByDescending(r => r.Total).ThenBy(r => r.Reason).ToList();
        var items = typed.Take(30).Select(t => new DisruptionItem(
            t.Row.Kind, t.Row.WhenDate, t.Row.PatientId, Tidy(t.Row.PatientName), t.Row.ReservationId, t.Row.BookingNo, t.Reason, t.Recorded, t.PreOp)).ToList();
        return new DisruptionSection(cancelled, rescheduled, typed.Count, preOp, typed.Count == 0 ? null : (double)preOp / typed.Count, byReason, items, _o.PreOpReasonKeywords);
    }

    // ── 5. Booked against actual OR time ──

    private OrTimeSection OrTime(IReadOnlyList<SurgeryRow> surgeries, IReadOnlyDictionary<int, string> mainProcedure)
    {
        var rows = surgeries.Select(s =>
        {
            var planned = HisTime.Span(s.OperationDate, s.TimeStart, s.TimeEnd);
            var actual = HisTime.Span(s.OperationDate, s.ActualStart, s.ActualEnd);
            return (Row: s, Planned: HisTime.Minutes(planned), Actual: HisTime.Minutes(actual), Delay: Delay(planned, actual));
        }).ToList();

        OrTimeGroup Group(string key, IEnumerable<(SurgeryRow Row, int? Planned, int? Actual, int? Delay)> g)
        {
            var list = g.ToList();
            var timed = list.Where(x => x.Planned is not null && x.Actual is not null).ToList();
            var starts = list.Where(x => x.Delay is not null).ToList();
            return new OrTimeGroup(
                key, list.Count, timed.Count,
                timed.Count == 0 ? null : Math.Round(timed.Average(x => x.Planned!.Value), 1),
                timed.Count == 0 ? null : Math.Round(timed.Average(x => x.Actual!.Value), 1),
                timed.Count == 0 ? null : Math.Round(timed.Average(x => x.Actual!.Value - x.Planned!.Value), 1),
                starts.Count, starts.Count(x => x.Delay > _o.LateStartMinutes),
                starts.Count == 0 ? null : Math.Round(starts.Average(x => x.Delay!.Value), 1));
        }

        return new OrTimeSection(
            Group("All surgeries", rows),
            rows.GroupBy(r => r.Row.Surgeon?.Trim() is { Length: > 0 } n ? n : "Surgeon not recorded")
                .Select(g => Group(g.Key, g)).OrderByDescending(g => g.Cases).ThenBy(g => g.Key).ToList(),
            rows.GroupBy(r => mainProcedure.TryGetValue(r.Row.ReservationId, out var p) && !string.IsNullOrWhiteSpace(p) ? p.Trim() : "No procedure recorded")
                .Select(g => Group(g.Key, g)).OrderByDescending(g => g.Cases).ThenBy(g => g.Key).ToList());
    }
}
