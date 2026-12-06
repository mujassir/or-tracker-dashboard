using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Patients;

/// <summary>
/// Builds the doctor's patient list with a stage strip and time since the last step (issue #3).
/// </summary>
public sealed class PatientListService(IPatientListQueries q, IOptions<PatientListOptions> options)
{
    private readonly PatientListOptions _o = options.Value;

    private static readonly (string Id, string Label)[] StageDefs =
    [
        ("request", "Admission request"),
        ("labs", "Pre-op labs"),
        ("vitals", "Pre-op vitals"),
        ("booking", "OR booking"),
        ("anaesthesia", "Anaesthesia"),
        ("surgery", "Surgery"),
        ("postop-vitals", "Post-op vitals"),
        ("postop-labs", "Post-op labs"),
    ];

    public Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, string? search, CancellationToken ct) =>
        BuildAsync(doctor, from, to, tab, stage, theatre, emergencyOnly, search, DateTime.Now, ct);

    public async Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, string? search, DateTime now, CancellationToken ct)
    {
        // Tabs may need a wider HIS window than the date filter the UI shows.
        var (queryFrom, queryTo) = TabWindow(tab, from, to, now);
        var rows = await q.ListAsync(doctor.DoctorId, queryFrom.ToDateTime(TimeOnly.MinValue),
            queryTo.AddDays(1).ToDateTime(TimeOnly.MinValue), ct);
        var ids = rows.Select(r => r.ReservationId).ToList();
        var labsT = q.LabsAsync(ids, ct);
        var vitalsT = q.VitalsAsync(ids, ct);
        await Task.WhenAll(labsT, vitalsT);
        var labsByRes = labsT.Result.GroupBy(l => l.ReservationId).ToDictionary(g => g.Key, g => g.ToList());
        var vitalsByRes = vitalsT.Result.GroupBy(v => v.ReservationId).ToDictionary(g => g.Key, g => g.ToList());

        var patients = new List<PatientRow>();
        foreach (var r in rows)
        {
            labsByRes.TryGetValue(r.ReservationId, out var labs);
            vitalsByRes.TryGetValue(r.ReservationId, out var vitals);
            patients.Add(BuildRow(r, labs ?? [], vitals ?? [], now));
        }

        var theatres = patients.Select(p => p.Theatre).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).Cast<string>().ToList();

        IEnumerable<PatientRow> filtered = patients;
        filtered = tab.ToLowerInvariant() switch
        {
            "today" => filtered.Where(p => p.OrDate?.Date == now.Date),
            "upcoming" => filtered.Where(p => p.OrDate?.Date >= now.Date && p.Stages.First(s => s.Id == "surgery").Status != "done"),
            "in-hospital" => filtered.Where(p =>
            {
                if (p.Stages.First(s => s.Id == "surgery").Status != "done") return false;
                var src = rows.First(x => x.ReservationId == p.ReservationId);
                return src.DischargeDate is null || src.DischargeDate > now;
            }),
            "discharged" => filtered.Where(p =>
            {
                var src = rows.First(x => x.ReservationId == p.ReservationId);
                return src.DischargeDate is { } d && d >= now.Date.AddDays(-30) && d <= now;
            }),
            _ => filtered.Where(p => p.OrDate is { } d && d.Date >= from.ToDateTime(TimeOnly.MinValue) && d.Date <= to.ToDateTime(TimeOnly.MinValue)),
        };

        if (!string.IsNullOrWhiteSpace(stage))
            filtered = filtered.Where(p => p.CurrentStage?.Equals(stage, StringComparison.OrdinalIgnoreCase) == true
                || p.Stages.Any(s => s.Id.Equals(stage, StringComparison.OrdinalIgnoreCase) && s.Status is "pending" or "missing"));
        if (!string.IsNullOrWhiteSpace(theatre))
            filtered = filtered.Where(p => string.Equals(p.Theatre, theatre, StringComparison.OrdinalIgnoreCase));
        if (emergencyOnly == true)
            filtered = filtered.Where(p => p.Emergency);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var qtext = search.Trim();
            filtered = filtered.Where(p =>
                (p.PatientName?.Contains(qtext, StringComparison.OrdinalIgnoreCase) ?? false)
                || (p.Mrn?.Contains(qtext, StringComparison.OrdinalIgnoreCase) ?? false)
                || p.PatientId.ToString(CultureInfo.InvariantCulture).Contains(qtext, StringComparison.OrdinalIgnoreCase));
        }

        var sorted = filtered
            .OrderBy(p => p.OrDate ?? DateTime.MaxValue)
            .ThenBy(p => p.OrTime ?? DateTime.MaxValue)
            .ThenByDescending(p => p.WaitHours ?? 0)
            .ToList();

        return new PatientListDto(
            new DoctorRef(doctor.DoctorId, doctor.DoctorName),
            from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), tab, now,
            new PatientListSettings(_o.WaitThresholdHours), theatres, sorted);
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

    private PatientRow BuildRow(PatientListRow r, List<PatientLabFactRow> labs, List<PatientVitalFactRow> vitals, DateTime now)
    {
        var surgeryStart = HisTime.At(r.OperationDate, r.ActualStart);
        var surgeryEnd = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End;
        var anesthesiaStart = HisTime.At(r.OperationDate, r.AnesthesiaStart);
        var anesthesiaEnd = HisTime.Span(r.OperationDate, r.AnesthesiaStart, r.AnesthesiaEnd).End;
        var planned = HisTime.At(r.OperationDate, r.TimeStart);

        var preLabs = labs.Where(l => surgeryStart is null || (l.OrderDate ?? l.ResultedOn) is not { } at || at < surgeryStart).ToList();
        var postLabs = labs.Where(l => surgeryStart is not null && (l.OrderDate ?? l.ResultedOn) is { } at && at >= surgeryStart).ToList();
        var preVitals = vitals.Select(v => (v, At: HisTime.At(v.VitalSignDate, v.ActualTimeTaken) ?? v.VitalSignDate))
            .Where(x => surgeryStart is null || x.At < surgeryStart).ToList();
        var postVitals = vitals.Select(v => (v, At: HisTime.At(v.VitalSignDate, v.ActualTimeTaken) ?? v.VitalSignDate))
            .Where(x => surgeryEnd is not null && x.At >= surgeryEnd).ToList();

        StageMarker Marker(string id, string label, string status, DateTime? when, string? who, string? detail) =>
            new(id, label, status, when, Tidy(who), detail);

        string LabStatus(List<PatientLabFactRow> set) =>
            set.Count == 0 ? "missing" : set.All(l => l.HasResult) ? "done" : "pending";

        var stages = new List<StageMarker>
        {
            Marker("request", "Admission request", r.RequestDate is null ? "missing" : "done", r.RequestDate, r.RequestingDoctor, null),
            Marker("labs", "Pre-op labs", LabStatus(preLabs), preLabs.MaxBy(l => l.ResultedOn ?? l.OrderDate)?.ResultedOn ?? preLabs.MaxBy(l => l.OrderDate)?.OrderDate,
                null, preLabs.Count == 0 ? "No labs ordered" : preLabs.All(l => l.HasResult) ? "All resulted" : "Awaiting results"),
            Marker("vitals", "Pre-op vitals", preVitals.Count == 0 ? "missing" : "done", preVitals.LastOrDefault().At == default ? null : preVitals.Last().At,
                preVitals.LastOrDefault().v?.Nurse, preVitals.Count == 0 ? "No readings" : $"{preVitals.Count} reading(s)"),
            Marker("booking", "OR booking",
                r.ConfirmedOn is not null ? "done" : r.BookedOn is not null || r.RequestDate is not null ? "pending" : "missing",
                r.ConfirmedOn ?? r.BookedOn, r.ConfirmedByName ?? r.BookedByName,
                r.ConfirmedOn is not null ? "Confirmed" : "Not yet confirmed"),
            Marker("anaesthesia", "Anaesthesia",
                anesthesiaStart is not null && anesthesiaEnd is not null ? "done" : anesthesiaStart is not null ? "pending" : "missing",
                anesthesiaStart, null, anesthesiaStart is null ? "Not started" : "Anaesthesia times recorded"),
            Marker("surgery", "Surgery",
                surgeryStart is not null && surgeryEnd is not null ? "done" : surgeryStart is not null ? "pending" : "missing",
                surgeryStart, null, surgeryStart is null ? "Not started" : "Surgery times recorded"),
            Marker("postop-vitals", "Post-op vitals",
                surgeryEnd is null ? "missing" : postVitals.Count == 0 ? "pending" : "done",
                postVitals.Count == 0 ? null : postVitals.Last().At, postVitals.LastOrDefault().v?.Nurse,
                surgeryEnd is null ? "Surgery not finished" : postVitals.Count == 0 ? "No post-op vitals" : $"{postVitals.Count} reading(s)"),
            Marker("postop-labs", "Post-op labs",
                surgeryEnd is null ? "missing" : LabStatus(postLabs) == "missing" ? "pending" : LabStatus(postLabs),
                postLabs.MaxBy(l => l.ResultedOn ?? l.OrderDate)?.ResultedOn ?? postLabs.MaxBy(l => l.OrderDate)?.OrderDate, null,
                surgeryEnd is null ? "Surgery not finished" : postLabs.Count == 0 ? "No post-op labs ordered" : postLabs.All(l => l.HasResult) ? "All resulted" : "Awaiting results"),
        };

        // Waiting step: first not-done stage after the last done one; wait clock from last completed step.
        var lastDone = stages.LastOrDefault(s => s.Status == "done");
        var waiting = stages.FirstOrDefault(s => s.Status is "pending" or "missing" && stages.IndexOf(s) > (lastDone is null ? -1 : stages.IndexOf(lastDone)))
            ?? stages.FirstOrDefault(s => s.Status is "pending");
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
        "booking" => "not yet confirmed",
        "labs" => "pre-op labs not resulted",
        "postop-vitals" => "no post-op vitals",
        "postop-labs" => "no post-op labs",
        "anaesthesia" => "anaesthesia not finished",
        "surgery" => "surgery not finished",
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
