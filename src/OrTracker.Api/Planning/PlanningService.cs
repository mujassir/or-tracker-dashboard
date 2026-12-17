using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.Dashboard;
using OrTracker.Api.His;
using OrTracker.Api.Journey;

namespace OrTracker.Api.Planning;

public sealed record PlanningCheck(string Id, string Label, string Status, string? Detail);

public sealed record PlanningApproval(int ApprovalNo, string Kind, string Status, string? InsurerRef, DateTime? SubmittedOn, DateTime? DecidedOn,
    DateTime? ValidTo, double? Requested, double? Approved, IReadOnlyList<string> Refused, string? Remarks);

public sealed record PlanningCase(
    int AdmissionRequestNo, int? ReservationId, int AdmissionNo, int PatientId, string? PatientName, string Mrn, int? AgeYears, string? Sex,
    string? Procedures, DateTime RequestDate, string? RequestingDoctor, bool Emergency, string Payer, string? Insurer, PlanningApproval? Approval,
    string Stage, DateTime? Since, double? DaysInStage, DateTime? SurgeryDate, string? SurgeryTime, string? Theatre,
    IReadOnlyList<PlanningCheck> Checks, string NextAction, IReadOnlyList<string> Warnings);

public sealed record PlanningStage(string Id, string Label, string Hint, int Count);

public sealed record PlanningSettings(int LookbackDays, int InsurerWaitWarnDays, int NotReadyWarnDays);

public sealed record PlanningBoard(DoctorRef Doctor, DateTime GeneratedAt, PlanningSettings Settings, IReadOnlyList<PlanningStage> Stages,
    IReadOnlyList<PlanningCase> Cases);

/// <summary>
/// The surgery planning board: the doctor's open surgery requests, each in the column of the first thing holding it up —
/// the approval request to the insurer, the insurer's answer, the insurer's decision when it needs the doctor (rejected or partly
/// approved), the pre-op work-up (OT booking approval, OR reservation, pre-op labs, anaesthesia evaluation, consent), or ready.
/// Cash patients (no insurer on the request and no approval) go straight to the work-up.
/// </summary>
public sealed class PlanningService(IPlanningQueries q, IOptions<PlanningOptions> options)
{
    private readonly PlanningOptions _o = options.Value;

    public static readonly IReadOnlyList<(string Id, string Label, string Hint)> Stages =
    [
        ("request", "Request", "No approval request sent to the insurer yet"),
        ("insurer", "With insurer", "Approval request sent, waiting on the insurer"),
        ("decision", "Insurer decision", "Rejected or partly approved: needs the doctor"),
        ("workup", "Pre-op work-up", "Approved (or cash): booking, labs, anaesthesia, consent"),
        ("ready", "Ready", "Everything done and the OR confirmed"),
    ];

    public Task<PlanningBoard> BuildAsync(DoctorInfo doctor, CancellationToken ct) => BuildAsync(doctor, DateTime.Now, ct);

    public async Task<PlanningBoard> BuildAsync(DoctorInfo doctor, DateTime now, CancellationToken ct)
    {
        var rows = await q.CasesAsync(doctor.DoctorId, now.Date.AddDays(-_o.LookbackDays), now.Date.AddDays(-7), ct);
        var approvalNos = rows.Where(r => r.ApprovalNo is > 0).Select(r => r.ApprovalNo!.Value).Distinct().ToList();
        var procsT = q.ApprovalProceduresAsync(approvalNos, ct);
        var labsT = q.LabsAsync(rows.Select(r => r.AdmissionRequestNo).ToList(), ct);
        await Task.WhenAll(procsT, labsT);
        var procs = procsT.Result.GroupBy(p => p.ApprovalNo).ToDictionary(g => g.Key, g => g.ToList());
        var labs = labsT.Result.GroupBy(l => l.AdmissionRequestNo).ToDictionary(g => g.Key, g => g.ToList());

        var cases = rows.Select(r => Case(r, r.ApprovalNo is { } n ? procs.GetValueOrDefault(n) ?? [] : [],
                labs.GetValueOrDefault(r.AdmissionRequestNo) ?? [], now))
            .OrderBy(c => StageIndex(c.Stage)).ThenBy(c => c.SurgeryDate ?? DateTime.MaxValue).ThenBy(c => c.RequestDate)
            .ToList();
        return new PlanningBoard(new DoctorRef(doctor.DoctorId, doctor.DoctorName), now,
            new PlanningSettings(_o.LookbackDays, _o.InsurerWaitWarnDays, _o.NotReadyWarnDays),
            Stages.Select(s => new PlanningStage(s.Id, s.Label, s.Hint, cases.Count(c => c.Stage == s.Id))).ToList(), cases);
    }

    private static int StageIndex(string id) => Stages.Select((s, i) => (s.Id, i)).First(x => x.Id == id).i;

    private PlanningCase Case(PlanningCaseRow r, List<ApprovalProcedureRow> procs, List<PlanningLabRow> labs, DateTime now)
    {
        var insured = r.CompanyId is > 0 || r.ApprovalNo is > 0;
        var kind = r.ApprovalNo is > 0 ? InsuranceApproval.Classify(r.ApprovalStatus, r.ApprovalStatusLabel, _o) : (ApprovalKind?)null;
        var refused = procs.Where(p => p.Refused).Select(p => Tidy(p.ProcedureName) ?? p.ProcedureId ?? "Procedure").ToList();
        var approval = r.ApprovalNo is > 0
            ? new PlanningApproval(r.ApprovalNo.Value, KindId(kind!.Value), Tidy(r.ApprovalStatusLabel) ?? InsuranceApproval.Text(kind.Value),
                r.InsurerApprovalNo, r.SubmittedOn, r.DecidedOn, r.ValidTo, r.RequestedAmount, r.ApprovedAmount, refused,
                Tidy(r.ApprovalRemarks) ?? Tidy(procs.FirstOrDefault(p => p.Refused)?.Remarks))
            : null;

        var surgeryDate = r.OperationDate ?? r.PlannedSurgery;
        var checks = Checks(r, labs);
        string stage, next;
        DateTime? since;
        if (insured && (kind is null or ApprovalKind.Cancelled))
            (stage, since, next) = ("request", r.RequestDate, kind is ApprovalKind.Cancelled
                ? "The approval request was cancelled: send a new one to the insurer" : "Send the approval request to the insurer");
        else if (kind is ApprovalKind.Pending or ApprovalKind.InfoRequested)
            (stage, since, next) = ("insurer", r.SubmittedOn ?? r.ApprovalDate ?? r.RequestDate, kind is ApprovalKind.InfoRequested
                ? "Send the insurer the further information it asked for" : "Follow up the approval with the insurer");
        else if (kind is ApprovalKind.Rejected)
            (stage, since, next) = ("decision", r.DecidedOn ?? r.SubmittedOn, "Rejected by the insurer: appeal, resubmit, or plan the surgery without insurance");
        else if (kind is ApprovalKind.Partial)
            (stage, since, next) = ("decision", r.DecidedOn ?? r.SubmittedOn,
                refused.Count > 0 ? $"Partly approved: review the refused items ({string.Join(", ", refused)})" : "Partly approved: review what the insurer refused");
        else
        {
            var open = checks.FirstOrDefault(c => c.Status != "done");
            stage = open is null ? "ready" : "workup";
            since = open is null ? null : (kind is ApprovalKind.Approved ? r.DecidedOn ?? r.SubmittedOn : null) ?? r.BookingRequestDate ?? r.RequestDate;
            next = open is null ? "Ready for surgery" : NextFor(open);
        }

        var warnings = new List<string>();
        var today = now.Date;
        if (stage == "insurer" && since is { } sent && (today - sent.Date).TotalDays >= _o.InsurerWaitWarnDays)
            warnings.Add($"With the insurer {(int)(today - sent.Date).TotalDays} days");
        if (r.ValidTo is { } valid && surgeryDate is { } sd && valid.Date < sd.Date && kind is ApprovalKind.Approved or ApprovalKind.Partial)
            warnings.Add($"Approval valid until {valid:d MMM}, before the surgery date");
        if (surgeryDate is { } d && stage != "ready")
        {
            var days = (d.Date - today).TotalDays;
            if (days < 0) warnings.Add($"Surgery date {d:d MMM} has passed");
            else if (days <= _o.NotReadyWarnDays) warnings.Add(days == 0 ? "Surgery today, not ready" : days == 1 ? "Surgery tomorrow, not ready" : $"Surgery in {days} days, not ready");
        }

        var age = r.DateOfBirth is { } dob ? (int?)Math.Max(0, (int)((today - dob.Date).TotalDays / 365.25)) : null;
        var procedures = Lines(r.Procedures)
            ?? (procs.Count > 0 ? string.Join("; ", procs.Select(p => Tidy(p.ProcedureName) ?? p.ProcedureId).Where(x => x is not null)) : null);
        return new PlanningCase(
            r.AdmissionRequestNo, r.ReservationId, r.AdmissionNo, r.PatientId, Tidy(r.PatientName), r.PatientId.ToString(CultureInfo.InvariantCulture),
            age, r.Gender switch { 1 => "Male", 2 => "Female", _ => null }, procedures, r.RequestDate, Tidy(r.RequestingDoctor), r.Emergency,
            insured ? "insurance" : "cash", Tidy(r.Insurer), approval, stage, since,
            since is { } s ? Math.Round(Math.Max(0, (now - s).TotalDays), 1) : null,
            surgeryDate?.Date, r.OperationDate is not null ? Tidy(r.TimeStart) : null, Tidy(r.Theatre), checks, next, warnings);
    }

    private static string KindId(ApprovalKind k) => k switch
    {
        ApprovalKind.Approved => "approved", ApprovalKind.Partial => "partial", ApprovalKind.Rejected => "rejected",
        ApprovalKind.InfoRequested => "info", ApprovalKind.Cancelled => "cancelled", _ => "pending",
    };

    /// <summary>The pre-op work-up: what has to be done before the surgery can go ahead.</summary>
    private static List<PlanningCheck> Checks(PlanningCaseRow r, List<PlanningLabRow> labs)
    {
        var (booking, bookingText) = OrFlow.Booking(r.BookingNo, r.BookingRequestDate, r.BookingStatus, r.ConfirmedOn);
        var or = r.ReservationId is null ? ("missing", "No OR reservation")
            : r.ConfirmedOn is null ? ("pending", $"{Tidy(r.Theatre) ?? "OR"} {r.OperationDate:d MMM}, not yet confirmed")
            : ("done", $"{Tidy(r.Theatre) ?? "OR"} {r.OperationDate:d MMM} {Tidy(r.TimeStart)}".Trim());
        var resulted = labs.Count(l => l.HasResult);
        var lab = labs.Count == 0 ? ("missing", "No pre-op labs ordered")
            : resulted == labs.Count ? ("done", labs.Count == 1 ? "Resulted" : $"All {labs.Count} orders resulted")
            : ("pending", $"{labs.Count - resulted} of {labs.Count} order(s) awaiting results");
        var evalStatus = OrFlow.Evaluation(r.EvalResultCode, r.HasEvalForm);
        var consent = r.ConsentsSigned > 0 ? ("done", r.ConsentSignedOn is { } on ? $"Signed {on:d MMM}" : "Signed")
            : r.ConsentsUnsigned > 0 ? ("pending", "Not signed yet") : ("missing", "No consent");
        return
        [
            new("booking", "OT booking approved", booking, bookingText),
            new("or", "OR booked and confirmed", or.Item1, or.Item2),
            new("labs", "Pre-op labs", lab.Item1, lab.Item2),
            new("anaesthesia", "Anaesthesia evaluation", evalStatus,
                evalStatus == "done" ? Tidy(r.EvalResult) ?? $"Result code {r.EvalResultCode}" : evalStatus == "pending" ? "Result not recorded" : "Not evaluated"),
            new("consent", "Consent", consent.Item1, consent.Item2),
        ];
    }

    private static string NextFor(PlanningCheck c) => (c.Id, c.Status) switch
    {
        ("booking", "missing") => "Make the OT booking request",
        ("booking", _) => "Get the OT booking request approved",
        ("or", "missing") => "Book the OR",
        ("or", _) => "Confirm the OR reservation",
        ("labs", "missing") => "Order the pre-op labs",
        ("labs", _) => "Wait for the pre-op lab results",
        ("anaesthesia", "missing") => "Refer for anaesthesia evaluation",
        ("anaesthesia", _) => "Get the anaesthesia evaluation result",
        ("consent", "missing") => "Take the surgical consent",
        ("consent", _) => "Get the consent signed",
        _ => c.Label,
    };

    private static string? Tidy(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string? Lines(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join("; ", s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).Where(x => x is not null));
}
