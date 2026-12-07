using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;

namespace OrTracker.Api.Patients;

/// <summary>
/// Builds the doctor's patient list with a stage strip and time since the last step (issue #3).
/// </summary>
public sealed class PatientListService(IPatientListQueries q, IOptions<PatientListOptions> options)
{
    private readonly PatientListOptions _o = options.Value;

    public Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, int? number, int page, int pageSize, CancellationToken ct) =>
        BuildAsync(doctor, from, to, tab, stage, theatre, emergencyOnly, number, page, pageSize, DateTime.Now, ct);

    /// <summary>
    /// <paramref name="number"/> searches in HIS for an MRN, admission request number or admission number, on any date (the period does not apply; the tab does). The stage, theatre and emergency filters work on the
    /// stage strip built here, so the page is cut after them; a page past the end gives the first page.
    /// </summary>
    public async Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, int? number, int page, int pageSize, DateTime now, CancellationToken ct)
    {
        // Tabs may need a wider HIS window than the date filter the UI shows.
        var (queryFrom, queryTo) = TabWindow(tab, from, to, now);
        var anyDate = number is not null && tab.Equals("all", StringComparison.OrdinalIgnoreCase);
        if (anyDate) (queryFrom, queryTo) = (new DateOnly(2000, 1, 1), DateOnly.FromDateTime(now).AddYears(2));
        var rows = await q.ListAsync(doctor.DoctorId, queryFrom.ToDateTime(TimeOnly.MinValue),
            queryTo.AddDays(1).ToDateTime(TimeOnly.MinValue), number, ct);
        var ids = rows.Select(r => r.ReservationId).ToList();
        var labs = await q.LabsAsync(ids, ct);
        var labsByRes = labs.GroupBy(l => l.ReservationId).ToDictionary(g => g.Key, g => g.ToList());

        var patients = new List<PatientRow>();
        foreach (var r in rows)
        {
            labsByRes.TryGetValue(r.ReservationId, out var resLabs);
            patients.Add(BuildRow(r, resLabs ?? [], now));
        }

        var theatres = patients.Select(p => p.Theatre).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).Cast<string>().ToList();

        IEnumerable<PatientRow> filtered = patients;
        filtered = tab.ToLowerInvariant() switch
        {
            "today" => filtered.Where(p => p.OrDate?.Date == now.Date),
            "upcoming" => filtered.Where(p => p.OrDate?.Date >= now.Date && p.Stages.First(s => s.Id == "or-ended").Status != "done"),
            "in-hospital" => filtered.Where(p =>
            {
                if (p.Stages.First(s => s.Id == "or-ended").Status != "done") return false;
                var src = rows.First(x => x.ReservationId == p.ReservationId);
                return src.DischargeDate is null || src.DischargeDate > now;
            }),
            "discharged" => filtered.Where(p =>
            {
                var src = rows.First(x => x.ReservationId == p.ReservationId);
                return src.DischargeDate is { } d && d >= now.Date.AddDays(-30) && d <= now;
            }),
            _ when anyDate => filtered,
            _ => filtered.Where(p => p.OrDate is { } d && d.Date >= from.ToDateTime(TimeOnly.MinValue) && d.Date <= to.ToDateTime(TimeOnly.MinValue)),
        };

        if (!string.IsNullOrWhiteSpace(stage))
            filtered = filtered.Where(p => p.CurrentStage?.Equals(stage, StringComparison.OrdinalIgnoreCase) == true
                || p.Stages.Any(s => s.Id.Equals(stage, StringComparison.OrdinalIgnoreCase) && s.Status is "pending" or "missing"));
        if (!string.IsNullOrWhiteSpace(theatre))
            filtered = filtered.Where(p => string.Equals(p.Theatre, theatre, StringComparison.OrdinalIgnoreCase));
        if (emergencyOnly == true)
            filtered = filtered.Where(p => p.Emergency);

        var sorted = filtered
            .OrderBy(p => p.OrDate ?? DateTime.MaxValue)
            .ThenBy(p => p.OrTime ?? DateTime.MaxValue)
            .ThenByDescending(p => p.WaitHours ?? 0)
            .ToList();
        if ((page - 1) * pageSize >= sorted.Count) page = 1;
        var shown = sorted.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        // The Post-Op dot (as on the journey page), read for the patients on this page only.
        var shownIds = shown.Select(p => p.ReservationId).ToList();
        var recoveryT = q.RecoveryAsync(shownIds, ct);
        var vitalsT = q.VitalsAsync(shownIds, ct);
        await Task.WhenAll(recoveryT, vitalsT);
        var recovery = recoveryT.Result.ToDictionary(x => x.ReservationId);
        var vitals = vitalsT.Result.ToLookup(x => x.ReservationId);
        var source = rows.ToDictionary(x => x.ReservationId);
        shown = shown.Select(p => p with
        {
            Stages = [.. p.Stages, PostOp(source[p.ReservationId], labsByRes.GetValueOrDefault(p.ReservationId) ?? [],
                recovery.GetValueOrDefault(p.ReservationId), vitals[p.ReservationId])],
        }).ToList();

        return new PatientListDto(
            new DoctorRef(doctor.DoctorId, doctor.DoctorName),
            from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), tab, now,
            new PatientListSettings(_o.WaitThresholdHours), theatres, shown, sorted.Count, page, pageSize);
    }

    /// <summary>
    /// Everything after surgery as one marker, by the journey page's rule: recovery (PACU) records, vitals after the end of surgery,
    /// and lab orders after its start. Done when any of them is recorded, pending while post-op labs await results, missing when none is.
    /// </summary>
    private static StageMarker PostOp(PatientListRow r, List<PatientLabFactRow> labs, PatientRecoveryRow? recovery, IEnumerable<PatientVitalRow> vitals)
    {
        var surgeryStart = HisTime.At(r.OperationDate, r.ActualStart);
        var surgeryEnd = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End;
        var postVitals = surgeryStart is null ? [] : vitals
            .Select(v => HisTime.At(v.VitalSignDate, v.ActualTimeTaken) ?? v.VitalSignDate)
            .Where(at => at >= (surgeryEnd ?? surgeryStart.Value)).ToList();
        var postLabs = surgeryStart is null ? [] : labs.Where(l => (l.OrderDate ?? l.ResultedOn) is { } at && at >= surgeryStart).ToList();

        var parts = new List<(string Name, string Status, DateTime? When)>();
        if (recovery is not null) parts.Add(("Recovery (PACU)", "done", recovery.LastAt));
        if (postVitals.Count > 0) parts.Add(($"Post-op vitals ({postVitals.Count})", "done", postVitals.Max()));
        if (postLabs.Count > 0)
            parts.Add((postLabs.All(l => l.HasResult) ? "Post-op labs" : "Post-op labs awaiting results",
                postLabs.All(l => l.HasResult) ? "done" : "pending", postLabs.Max(l => l.ResultedOn ?? l.OrderDate)));

        var status = parts.Count == 0 ? "missing" : parts.Any(x => x.Status == "pending") ? "pending" : "done";
        return new StageMarker("postop", "Post-Op", status, parts.Max(x => x.When), null,
            parts.Count == 0 ? "Nothing recorded in HIS after surgery yet" : string.Join(", ", parts.Select(x => x.Name)));
    }

    private static (DateOnly From, DateOnly To) TabWindow(string tab, DateOnly from, DateOnly to, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        return tab.ToLowerInvariant() switch
        {
            "today" => (today, today),
            "upcoming" => (today, today.AddDays(30)),
            "in-hospital" => (today.AddDays(-14), today.AddDays(1)),
            "discharged" => (today.AddDays(-30), today),
            _ => (from, to),
        };
    }

    private PatientRow BuildRow(PatientListRow r, List<PatientLabFactRow> labs, DateTime now)
    {
        var surgeryStart = HisTime.At(r.OperationDate, r.ActualStart);
        var surgeryEnd = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End;
        var anesthesiaStart = HisTime.At(r.OperationDate, r.AnesthesiaStart);
        var planned = HisTime.At(r.OperationDate, r.TimeStart);
        var preLabs = labs.Where(l => surgeryStart is null || (l.OrderDate ?? l.ResultedOn) is not { } at || at < surgeryStart).ToList();

        StageMarker M(string id, string status, DateTime? when, string? who, string? detail) =>
            new(id, OrFlow.Label(id), status, when, Tidy(who), detail);
        string Has(bool yes) => yes ? "done" : "missing";

        var (booking, bookingText) = OrFlow.Booking(r.BookingNo, r.BookingRequestDate, r.BookingStatus, r.ConfirmedOn);
        var evalStatus = OrFlow.Evaluation(r.EvalResultCode, r.HasEvalForm);
        var labStatus = preLabs.Count == 0 ? "missing" : preLabs.All(l => l.HasResult) ? "done" : "pending";

        // The OR flow, in OrFlow.Steps order.
        var stages = new List<StageMarker>
        {
            M("admission-request", Has(r.RequestDate is not null), r.RequestDate, r.RequestingDoctor, r.RequestDate is null ? "Not recorded" : "Requested"),
            M("booking-request", booking, booking == "done" ? r.ConfirmedOn ?? r.BookingRequestDate : r.BookingRequestDate,
                booking == "done" ? r.ConfirmedByName ?? r.BookingDoctor : r.BookingDoctor, bookingText),
            M("admitted", Has(r.AdmissionDate is not null), r.AdmissionDate, null, r.AdmissionDate is null ? "Not admitted" : "Admitted"),
            M("or-scheduled", r.ConfirmedOn is not null ? "done" : "pending", r.ConfirmedOn ?? r.BookedOn ?? planned ?? r.OperationDate,
                Tidy(r.Surgeon) ?? r.ConfirmedByName ?? r.BookedByName,
                $"{Tidy(r.Theatre) ?? "OR"} {r.OperationDate:d MMM} {r.TimeStart}" + (r.ConfirmedOn is not null ? "" : ", not yet confirmed")),
            M("anaesthesia-eval", evalStatus, r.EvalOn, null,
                evalStatus == "done" ? r.EvalResult ?? $"Result code {r.EvalResultCode}" : evalStatus == "pending" ? "Result not recorded" : "Not evaluated"),
            M("or-labs", labStatus, preLabs.MaxBy(l => l.ResultedOn ?? l.OrderDate)?.ResultedOn ?? preLabs.MaxBy(l => l.OrderDate)?.OrderDate, null,
                preLabs.Count == 0 ? "No labs ordered" : labStatus == "done" ? "All resulted" : "Awaiting results"),
            M("or-arrived", Has(r.ArrivedOn is not null), r.ArrivedOn, null, r.ArrivedOn is null ? "Not arrived" : "Arrived"),
            M("or-started", surgeryStart is not null ? "done" : anesthesiaStart is not null ? "pending" : "missing", surgeryStart ?? anesthesiaStart, null,
                surgeryStart is not null ? "Surgery started" : anesthesiaStart is not null ? "Anaesthesia started" : "Not started"),
            M("or-ended", surgeryEnd is not null ? "done" : surgeryStart is not null ? "pending" : "missing", surgeryEnd ?? surgeryStart, null,
                surgeryEnd is not null ? "Surgery ended" : surgeryStart is not null ? "In surgery" : "Not started"),
            M("postop-note", r.OpReportOn is not null ? "done" : surgeryEnd is not null ? "pending" : "missing", r.OpReportOn, null,
                r.OpReportOn is not null ? "Completed" : surgeryEnd is not null ? "Pending" : "Surgery not finished"),
        };

        // Waiting step: the first pending step (started, held up), else the first missing step after the last done one.
        // Wait clock: from the latest step done before it (not a time in the future).
        var lastDoneAny = stages.LastOrDefault(s => s.Status == "done");
        var waiting = stages.FirstOrDefault(s => s.Status == "pending")
            ?? stages.FirstOrDefault(s => s.Status == "missing" && stages.IndexOf(s) > (lastDoneAny is null ? -1 : stages.IndexOf(lastDoneAny)));
        var before = waiting is null ? stages : stages.Take(stages.IndexOf(waiting)).ToList();
        var lastDone = before.Where(s => s.Status == "done" && s.When is { } at && at <= now).MaxBy(s => s.When)
            ?? before.LastOrDefault(s => s.Status == "done");
        var waitFrom = lastDone?.When;
        double? waitHours = waitFrom is { } w ? Math.Max(0, (now - w).TotalHours) : null;
        var waitText = BuildWaitText(lastDone, waiting, waitHours);
        var threshold = waiting is not null && _o.WaitThresholdHours.TryGetValue(waiting.Id, out var th) ? th : (double?)null;
        var warn = waitHours is { } h && threshold is { } t && h >= t;

        var age = r.DateOfBirth is { } dob ? (int?)Math.Max(0, (int)((now.Date - dob.Date).TotalDays / 365.25)) : null;
        var sex = r.Gender switch { 1 => "Male", 2 => "Female", _ => null };
        var current = waiting?.Id ?? lastDone?.Id;

        return new PatientRow(
            r.ReservationId, r.AdmissionRequestNo, r.AdmissionNo, r.PatientId, Tidy(r.PatientName),
            r.PatientId.ToString(CultureInfo.InvariantCulture), age, sex, Lines(r.Procedures), Tidy(r.Theatre),
            r.OperationDate, surgeryStart ?? planned,
            r.Priority is 1 || r.Emergency ? "Emergency" : r.Priority is 2 ? "Elective" : r.Priority?.ToString(),
            r.Emergency || r.Priority is 1, stages, waiting?.Id, waitText, waitHours, warn, current);
    }

    private static string? BuildWaitText(StageMarker? lastDone, StageMarker? waiting, double? waitHours)
    {
        if (waiting is null && lastDone is null) return null;
        if (waiting is null) return lastDone is null ? null : $"{lastDone.Label} done";
        var ago = waitHours is null || lastDone?.When is null ? null : Humanize(waitHours.Value);
        return lastDone is null
            ? $"Waiting on {waiting.Label.ToLowerInvariant()}"
            : waiting.Status == "pending"
                ? $"{lastDone.Label} {ago} ago, {WaitingPhrase(waiting)}"
                : $"{lastDone.Label} {ago} ago, {waiting.Label.ToLowerInvariant()} not recorded";
    }

    private static string WaitingPhrase(StageMarker waiting) => waiting.Id switch
    {
        "booking-request" => "booking not yet approved",
        "or-scheduled" => "OR not yet confirmed",
        "anaesthesia-eval" => "anaesthesia evaluation result awaited",
        "or-labs" => "lab results awaited",
        "or-started" => "surgery not started",
        "or-ended" => "surgery not finished",
        "postop-note" => "post-operative note pending",
        _ => $"{waiting.Label.ToLowerInvariant()} pending",
    };

    private static string Humanize(double hours)
    {
        if (hours < 1) return $"{Math.Max(1, (int)Math.Round(hours * 60))} min";
        if (hours < 48) return $"{Math.Round(hours)} h";
        return $"{Math.Round(hours / 24)} days";
    }

    private static string? Tidy(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string? Lines(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return string.Join("; ", s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).Where(x => x is not null));
    }
}
