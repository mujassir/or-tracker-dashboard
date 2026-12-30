using OrTracker.Api.His;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Er;

/// <summary>
/// One step from the ER door to the bed. Status: done, now (what the patient waits for), pending (still to come), missing (passed, but
/// HIS holds no time of it) or none (not asked for on this visit). Minutes: how long the step took, or has taken so far when "now".
/// </summary>
public sealed record ErStep(string Id, string Label, string Status, DateTime? At, string? Who, string? Detail, int? Minutes, int? TargetMinutes, string? Tone);

/// <summary>What the patient waits for now, since when, and how that compares with its target. Tone: ok, amber, red, or null with no target.</summary>
public sealed record ErWait(string Id, string Label, DateTime Since, int Minutes, int? TargetMinutes, string? Tone);

/// <summary>
/// Reads one ER visit: its times made safe, what the patient waits for, and the steps. The journey ends when the patient leaves the ER:
/// at arrival on the ward, on moving to the OR, or at home. No times are guessed: what HIS lacks is said to be missing.
/// </summary>
public sealed class ErFlow
{
    /// <summary>Referral statuses that give a doctor the visit, as fn_IsValidDoctorByAssessmentNo has them.</summary>
    internal static readonly int[] ReferralGivesAccess = [1, 2, 46];

    private readonly ErOptions _o;
    private readonly DateTime _now;

    public ErVisitRow Row { get; }
    public ErTestsRow? Tests { get; }
    public IReadOnlyList<ErConsultRow> Consults { get; }

    public bool Open { get; }
    public DateTime ArrivedOn { get; }
    public DateTime? TriageOn { get; }
    /// <summary>1 to 5, or null when HIS has none or something else.</summary>
    public int? Level { get; }
    /// <summary>The first contact with a doctor: the first episode or the doctor's wristband sign-in.</summary>
    public DateTime? SeenOn { get; }
    public DateTime? RequestOn { get; }
    public DateTime? BedOn { get; }
    public ApprovalKind? Approval { get; }
    public DateTime? ApprovedOn { get; }
    /// <summary>When the patient left the ER, and by what HIS record: "ward", "or" or "closed" (the visit was closed).</summary>
    public DateTime? LeftOn { get; }
    public string? LeftBy { get; }
    /// <summary>in-er, ward, or, admitted (closed, and HIS does not say where to), discharged, unseen (closed with no doctor contact in HIS).</summary>
    public string Outcome { get; }
    public bool Admitted => RequestOn is not null || Row.AdmissionNo is not null;

    public ErFlow(ErVisitRow row, IReadOnlyList<ErConsultRow> consults, ErTestsRow? tests, ErOptions options, PlanningOptions planning, DateTime now)
    {
        (Row, Consults, Tests, _o, _now) = (row, consults, tests, options, now);
        ArrivedOn = Arrival(row.CreatedOn, row.ArrivalTime);
        TriageOn = After(row.TriageOn);
        Level = row.TriageLevel is >= 1 and <= 5 ? row.TriageLevel : null;
        SeenOn = Earliest(After(row.EpisodeOn), After(row.SignInOn));
        RequestOn = After(row.RequestOn);
        BedOn = row.AdmissionNo is not null ? After(row.AdmittedOn) : null;
        if (row.HasApproval)
        {
            Approval = InsuranceApproval.Classify(row.ApprovalStatus, row.ApprovalLabel, planning);
            if (Approval is ApprovalKind.Approved or ApprovalKind.Partial) ApprovedOn = After(row.ApprovalOn);
        }

        var ward = row.WardDate is { } d ? After(HisTime.At(d, row.WardTime)) : null;
        // Entered as arrived in the OR, else what shows it: in the theatre room, or the surgery started.
        var or = Earliest(After(row.OrArrivedOn), Earliest(After(row.OrRoomInOn), row.OperationDate is { } day ? After(HisTime.At(day, row.OrStart)) : null));
        var closed = row.Status != options.ActiveStatus;
        if (closed && row.EndedOn is { } end && or > end.AddHours(options.OrAfterHours)) or = null;
        // Whichever came first is where the patient went from the ER: a patient on the ward may have surgery later. A handover right before the OR is the one to the OR.
        if (or is not null && (ward is null || or <= ward.Value.AddMinutes(options.OrHandoverMinutes))) (LeftOn, LeftBy) = (Earliest(or, ward), "or");
        else if (ward is not null) (LeftOn, LeftBy) = (ward, "ward");
        else if (closed) (LeftOn, LeftBy) = (After(row.EndedOn), "closed");
        Open = !closed && LeftBy is null;
        Outcome = Open ? "in-er" : LeftBy is "or" or "ward" ? LeftBy : Admitted ? "admitted" : SeenOn is null && row.Disposition is null ? "unseen" : "discharged";
    }

    /// <summary>The surgery tied to the visit: what is to be done, where and when it is planned. Null without one.</summary>
    public string? Surgery()
    {
        if (Row.ReservationId is null) return null;
        var names = (Row.Procedures ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.IndexOf(" - ", StringComparison.Ordinal) is var i and >= 0 ? l[(i + 3)..].Trim() : l).Where(l => l.Length > 0);
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var planned = Row.OperationDate is not { } d ? null : HisTime.At(d, Row.OperationTime) is { } t ? $"planned {t.ToString("d MMM HH:mm", ci)}" : $"planned {d.ToString("d MMM", ci)}";
        var parts = new[] { string.Join(", ", names), Row.Theatre, planned }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        return parts.Count > 0 ? string.Join(" · ", parts) : "no details in HIS";
    }

    /// <summary>Reads a visit; one that cannot be read is named in the error, so the log says which record in HIS to look at. It is never just left out.</summary>
    public static ErFlow Read(ErVisitRow row, IReadOnlyList<ErConsultRow> consults, ErTestsRow? tests, ErOptions options, PlanningOptions planning, DateTime now) =>
        Named(row.AssessmentNo, () => { var f = new ErFlow(row, consults, tests, options, planning, now); f.Wait(); return f; });

    internal static T Named<T>(int assessmentNo, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) { throw new InvalidOperationException($"ER visit {assessmentNo} (INP_ERAssessment.AssessmentNo) could not be worked out from its HIS data.", e); }
    }

    /// <summary>
    /// The arrival: HIS keeps it as a time alone, so it goes on the day the visit was entered, or the day before when that would be after
    /// the entry (23:55, entered at 00:05). More than 12 hours apart, or no time: the entry itself.
    /// </summary>
    public static DateTime Arrival(DateTime createdOn, string? time)
    {
        if (HisTime.At(createdOn, time) is not { } at) return createdOn;
        if (at > createdOn.AddMinutes(1)) at = at.AddDays(-1);
        return createdOn - at <= TimeSpan.FromHours(12) ? at : createdOn;
    }

    /// <summary>A time before the arrival cannot be this visit's, and one of 00:00 exactly was never entered.</summary>
    private DateTime? After(DateTime? at) => HisTime.Clock(at) is { } t && t >= ArrivedOn.AddMinutes(-1) ? t < ArrivedOn ? ArrivedOn : t : null;

    private static DateTime? Earliest(DateTime? a, DateTime? b) => a is null ? b : b is null || a < b ? a : b;

    /// <summary>The time now, without a zone like HIS's own times, so a page never shows the two on different clocks.</summary>
    public static DateTime Clock() => DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);

    public static int Minutes(DateTime from, DateTime to) => Math.Max(0, (int)(to - from).TotalMinutes);
    public static int? Minutes(DateTime? from, DateTime? to) => from is { } f && to is { } t && t >= f ? Minutes(f, t) : null;

    private string? Tone(int minutes, int? target) =>
        target is not { } t ? null : minutes > t ? "red" : minutes * 100 >= t * _o.AmberPercent ? "amber" : "ok";

    /// <summary>The doctor's own patients, by HIS's rule: the visit's doctor or consultant, one it was assigned or referred to.</summary>
    public bool IsOf(int doctorId, IEnumerable<int> assigned) =>
        Row.DoctorId == doctorId || Row.ConsultantId == doctorId || assigned.Contains(doctorId)
        || Consults.Any(c => c.DoctorId == doctorId && ReferralGivesAccess.Contains(c.Status));

    private List<ErConsultRow> PendingConsults => Consults.Where(c => c.Status == 1 && c.AnsweredOn is null).ToList();
    private int TestsWaiting => Tests is { } t ? t.Labs - t.LabsDone + t.Studies - t.StudiesDone : 0;

    /// <summary>What an open visit waits for: the first of the steps not yet done, and once a bed is asked for, only the way to it.</summary>
    public ErWait? Wait()
    {
        if (!Open) return null;
        ErWait W(string id, string label, DateTime since, int? target)
        {
            var m = Minutes(since, _now);
            return new(id, label, since, m, target, Tone(m, target));
        }
        if (Admitted)
        {
            var label = Row.AdmissionNo is not null ? Row.ReservationId is not null ? "Move to OR or ward" : "Move to ward"
                : Approval is null or ApprovalKind.Approved or ApprovalKind.Partial ? "Bed" : "Insurance approval";
            return W("boarding", label, RequestOn ?? BedOn ?? ArrivedOn, _o.BoardingMinutes);
        }
        if (SeenOn is null)
            return TriageOn is null && Level is null ? W("triage", "Triage", ArrivedOn, _o.TriageMinutes) : W("doctor", "Doctor", ArrivedOn, _o.DoctorTarget(Level));
        if (PendingConsults is { Count: > 0 } asked)
            return W("consult", "Consult", asked.Min(c => c.AskedOn), _o.ConsultMinutes);
        if (TestsWaiting > 0) return W("tests", "Results", Tests!.OrderedOn ?? SeenOn.Value, _o.ResultsMinutes);
        var since = new[] { SeenOn, Tests?.LastResultOn, Consults.Max(c => c.AnsweredOn) }.Max()!.Value;
        return W("decision", "Decision", since, null);
    }

    public IReadOnlyList<ErStep> Steps()
    {
        var wait = Wait();
        var steps = new List<ErStep>
        {
            new("arrival", "Arrival", "done", ArrivedOn, null, Row.Complaint, null, null, null),
            Step("triage", "Triage", TriageOn, Row.TriageBy, Level is { } l ? $"Level {l}" : null, ArrivedOn, _o.TriageMinutes, SeenOn is not null || !Open || Level is not null),
            Step("doctor", "Doctor", SeenOn, Row.Doctor, null, ArrivedOn, _o.DoctorTarget(Level), Admitted || !Open),
        };

        // Tests and consults are asked for or not: "none" when not.
        var parts = new List<string>();
        if (Tests is { Labs: > 0 }) parts.Add($"{Tests.LabsDone} of {Tests.Labs} lab tests");
        if (Tests is { Studies: > 0 }) parts.Add($"{Tests.StudiesDone} of {Tests.Studies} radiology studies");
        steps.Add(parts.Count == 0
            ? new("tests", "Investigations", "none", null, null, "None ordered in the ER", null, null, null)
            : Optional("tests", "Investigations", TestsWaiting == 0, Tests!.OrderedOn, Tests.LastResultOn, null, string.Join(", ", parts) + " resulted", _o.ResultsMinutes));
        steps.Add(Consults.Count == 0
            ? new("consult", "Consult", "none", null, null, "None asked for", null, null, null)
            : Optional("consult", "Consult", PendingConsults.Count == 0, Consults.Min(c => c.AskedOn), Consults.Max(c => c.AnsweredOn),
                string.Join(", ", Consults.Select(c => c.Doctor ?? c.Clinic).Where(n => n is not null).Distinct()),
                $"{Consults.Count - PendingConsults.Count} of {Consults.Count} answered", _o.ConsultMinutes));

        if (!Admitted)
        {
            steps.Add(Open
                ? new("decision", "Decision", wait?.Id == "decision" ? "now" : "pending", null, null, null, wait?.Id == "decision" ? wait.Minutes : null, null, null)
                : new("decision", "Decision", Row.Disposition is null ? "missing" : "done", LeftOn, null, Row.AgainstAdvice ? "Left against medical advice" : Row.Disposition, null, null, null));
            steps.Add(new("left", "Left ER", Open ? "pending" : LeftOn is null ? "missing" : "done", LeftOn, null, Outcome == "unseen" ? "No doctor contact in HIS" : null, Minutes(ArrivedOn, LeftOn), null, null));
            return steps;
        }

        steps.Add(Step("decision", "Decision to admit", RequestOn, Row.AdmittingDoctor, Row.Clinic, SeenOn, null, true));
        if (Row.CompanyId is null) steps.Add(new("approval", "Insurance approval", "none", null, null, "No insurer on the request", null, null, null));
        else
        {
            var text = Approval is { } k ? Row.ApprovalLabel ?? InsuranceApproval.Text(k) : "No approval request in HIS";
            var ok = Approval is ApprovalKind.Approved or ApprovalKind.Partial;
            steps.Add(ok
                ? new("approval", "Insurance approval", "done", ApprovedOn, Row.Company, text, Minutes(RequestOn, ApprovedOn), null, null)
                // With a bed given, the insurer's answer no longer holds the patient in the ER.
                : new("approval", "Insurance approval", !Open || Row.AdmissionNo is not null ? "missing" : "now", null, Row.Company, text,
                    Open && RequestOn is { } r ? Minutes(r, _now) : null, null, null));
        }
        var place = string.Join(", ", new[] { Row.Room is { } room ? $"Room {room}" : null, Row.Bed is { } bed ? $"bed {bed}" : null }.Where(x => x is not null));
        steps.Add(Row.AdmissionNo is not null
            ? new("bed", "Bed assigned", BedOn is null ? "missing" : "done", BedOn, null, place.Length > 0 ? place : null, Minutes(RequestOn, BedOn), null, null)
            : new("bed", "Bed assigned", !Open ? "missing" : wait?.Label == "Bed" ? "now" : "pending", null, null, null, wait?.Label == "Bed" ? wait.Minutes : null, null, null));

        // A patient with a surgery booked is on the way to the OR until HIS says they went to the ward.
        var toOr = Outcome == "or" || Open && Row.ReservationId is not null;
        var name = toOr ? "OR ADT" : Outcome == "ward" ? "Arrived on ward" : "Left ER";
        var boarded = Minutes(RequestOn, LeftOn);
        steps.Add(Open
            ? new("left", name, Row.AdmissionNo is not null ? "now" : "pending", null, toOr ? Row.Surgeon : null, toOr ? Surgery() : null, wait!.Minutes, _o.BoardingMinutes, wait.Tone)
            : new("left", name, LeftOn is null ? "missing" : "done", LeftOn, Outcome == "ward" ? Row.WardNurse : Outcome == "or" ? Row.Surgeon : null,
                LeftBy == "closed" ? "The ER visit was closed; no arrival on a ward or in the OR in HIS" + (Surgery() is { } s ? $" · OR ADT: {s}" : "")
                    : toOr ? Surgery() ?? Row.Clinic : string.Join(" · ", new[] { Row.Clinic, Surgery() is { } later ? $"OR ADT: {later}" : null }.Where(x => x is not null)), boarded, _o.BoardingMinutes,
                boarded is { } b ? Tone(b, _o.BoardingMinutes) : null));
        return steps;

        ErStep Step(string id, string label, DateTime? at, string? who, string? detail, DateTime? from, int? target, bool passed)
        {
            if (at is not null)
            {
                var m = Minutes(from, at);
                return new(id, label, "done", at, who, detail, m, target, m is { } x ? Tone(x, target) : null);
            }
            if (wait?.Id == id) return new(id, label, "now", null, null, detail, wait.Minutes, target, wait.Tone);
            return new(id, label, passed ? "missing" : "pending", null, null, detail, null, target, null);
        }

        ErStep Optional(string id, string label, bool done, DateTime? from, DateTime? at, string? who, string detail, int target)
        {
            var end = done ? at : Open && !Admitted ? _now : (DateTime?)null;
            var m = Minutes(from, end);
            // Left unanswered when the patient went on: not waited for any more.
            return new(id, label, done ? at is null ? "missing" : "done" : end is null ? "missing" : "now", done ? at : null, who, detail, m, target, m is { } x ? Tone(x, target) : null);
        }
    }
}
