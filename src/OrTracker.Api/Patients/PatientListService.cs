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
    /// <paramref name="number"/> searches in HIS for an MRN, admission request number or admission number, on any date (the period does not apply; the tab does). Tabs, theatre and emergency filter the list query's rows and the page
    /// is cut before the heavy reads, which run for the page only; the stage filter needs every row's stage strip, so with it the page is cut
    /// after. A page past the end gives the first page.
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

        var theatres = rows.Select(r => Tidy(r.Theatre)).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).Cast<string>().ToList();

        // Tabs, theatre and emergency work on the list query's plain columns, so only the page's rows need the heavy reads.
        static DateTime? End(PatientListRow r) => HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End;
        IEnumerable<PatientListRow> filtered = tab.ToLowerInvariant() switch
        {
            "today" => rows.Where(r => r.OperationDate.Date == now.Date),
            "upcoming" => rows.Where(r => r.OperationDate.Date >= now.Date && End(r) is null),
            "in-hospital" => rows.Where(r => End(r) is not null && (r.DischargeDate is null || r.DischargeDate > now)),
            "discharged" => rows.Where(r => r.DischargeDate is { } d && d >= now.Date.AddDays(-30) && d <= now),
            _ when anyDate => rows,
            _ => rows.Where(r => r.OperationDate.Date >= from.ToDateTime(TimeOnly.MinValue) && r.OperationDate.Date <= to.ToDateTime(TimeOnly.MinValue)),
        };
        if (!string.IsNullOrWhiteSpace(theatre))
            filtered = filtered.Where(r => string.Equals(Tidy(r.Theatre), theatre, StringComparison.OrdinalIgnoreCase));
        if (emergencyOnly == true)
            filtered = filtered.Where(r => r.Emergency || r.Priority is 1);

        List<PatientRow> shown;
        if (string.IsNullOrWhiteSpace(stage))
        {
            var pool = filtered
                .OrderBy(r => r.OperationDate.Date)
                .ThenBy(r => HisTime.At(r.OperationDate, r.ActualStart) ?? HisTime.At(r.OperationDate, r.TimeStart) ?? DateTime.MaxValue)
                .ThenBy(r => r.ReservationId)
                .ToList();
            if ((page - 1) * pageSize >= pool.Count) page = 1;
            shown = await BuildRowsAsync(pool.Skip((page - 1) * pageSize).Take(pageSize).ToList(), now, ct);
            return Dto(pool.Count);
        }

        // The stage filter needs every row's stage strip: the heavy reads for all of them.
        var sorted = (await BuildRowsAsync(filtered.ToList(), now, ct))
            .Where(p => p.CurrentStage?.Equals(stage, StringComparison.OrdinalIgnoreCase) == true
                || p.Stages.Any(s => s.Id.Equals(stage, StringComparison.OrdinalIgnoreCase) && s.Status is "pending" or "missing"))
            .OrderBy(p => p.OrDate ?? DateTime.MaxValue)
            .ThenBy(p => p.OrTime ?? DateTime.MaxValue)
            .ThenByDescending(p => p.WaitHours ?? 0)
            .ToList();
        if ((page - 1) * pageSize >= sorted.Count) page = 1;
        shown = sorted.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Dto(sorted.Count);

        PatientListDto Dto(int total) => new(
            new DoctorRef(doctor.DoctorId, doctor.DoctorName),
            from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), tab, now,
            new PatientListSettings(_o.WaitThresholdHours), theatres, shown, total, page, pageSize);
    }

    /// <summary>The heavy reads (names, procedures, evaluation, labs, the journey header's details) for these rows, then their stage strips.</summary>
    private async Task<List<PatientRow>> BuildRowsAsync(List<PatientListRow> rows, DateTime now, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.ReservationId).ToList();
        var detailsT = q.DetailsAsync(ids, ct);
        var labsT = q.LabsAsync(ids, ct);
        await Task.WhenAll(detailsT, labsT);
        var details = detailsT.Result.ToDictionary(x => x.ReservationId);
        var labsByRes = labsT.Result.GroupBy(l => l.ReservationId).ToDictionary(g => g.Key, g => g.ToList());

        return rows.Select(r =>
        {
            var d = details.GetValueOrDefault(r.ReservationId);
            var full = d is null ? r : r with
            {
                PatientName = d.PatientName, Gender = d.Gender, DateOfBirth = d.DateOfBirth, Procedures = d.Procedures,
                RequestingDoctor = d.RequestingDoctor, BookedByName = d.BookedByName, ConfirmedByName = d.ConfirmedByName,
                BookingDoctor = d.BookingDoctor, EvalResultCode = d.EvalResultCode, EvalResult = d.EvalResult, EvalOn = d.EvalOn,
                HasEvalForm = d.HasEvalForm, OpReportOn = d.OpReportOn,
            };
            var row = BuildRow(full, labsByRes.GetValueOrDefault(r.ReservationId) ?? [], now);
            var (start, end) = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd);
            return row with
            {
                Details = new PatientDetails(Tidy(d?.Diagnosis), d?.RoomId is { } room ? $"Room {room}" : null, d?.BedId is { } bed ? $"Bed {bed}" : null,
                    Tidy(r.Surgeon), Tidy(d?.Anaesthetist), Tidy(d?.Asa), Tidy(d?.Allergies), start, end),
            };
        }).ToList();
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
