using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.Dashboard;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using StageMarker = OrTracker.Api.Patients.StageMarker;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Missed;

/// <summary>Settings of the missed opportunities page (section "MissedOpportunities").</summary>
public sealed class MissedOptions
{
    /// <summary>A request is a missed opportunity once it is this many days old with no surgery and nothing ahead.</summary>
    public int StaleDays { get; set; } = 14;

    /// <summary>How far back the page looks by default (days of requests).</summary>
    public int LookbackDays { get; set; } = 30;

    /// <summary>INP_AdmissionRequest.TypeOfAdmission values of a surgical request (a request with an OR booking or reservation also counts).</summary>
    public string[] SurgicalAdmissionTypes { get; set; } = ["Surgical"];

    /// <summary>
    /// Labels of INP_ORPatientCommunication.ORCommunicationType. HIS names them on its screen, not in a table: confirm them with the HIS team.
    /// </summary>
    public Dictionary<int, string> ContactTypes { get; set; } = new() { [1] = "Phone call", [2] = "SMS", [3] = "Email", [4] = "In person" };
}

public sealed record MissedContact(DateTime At, string Type, string? Coordinator, bool Responded, string? Feedback, string? Notes);

/// <summary>The contact with the patient in short: none, no response (contacted, never answered), or responded.</summary>
public sealed record MissedContactSummary(string Status, int Count, DateTime? Last, string? LastType, string? LastBy, string? Feedback);

public sealed record MissedCase(
    int AdmissionRequestNo, DateTime RequestDate, int DaysSince, int PatientId, string Mrn, string? PatientName, int? AgeYears, string? Sex,
    string? Mobile, string? Diagnosis, string? Procedures, string? RequestingDoctor, bool Emergency, string Payer, string? Insurer, string? Approval,
    string Stage, string Detail, DateTime? StoppedOn, int? ReservationId, int AdmissionNo, MissedContactSummary Contact,
    IReadOnlyList<MissedContact> Contacts)
{
    /// <summary>The request's journey graph, as the dashboard draws it: the OR flow's steps, the one it stopped at in red.</summary>
    public IReadOnlyList<StageMarker> Journey { get; init; } = [];
}

public sealed record MissedStage(string Id, string Label, string Hint, int Count);

public sealed record MissedSettings(int StaleDays, int LookbackDays);

public sealed record MissedOpportunities(DoctorRef Doctor, DateTime GeneratedAt, string From, string To, MissedSettings Settings,
    IReadOnlyList<MissedStage> Stages, IReadOnlyDictionary<string, int> Contacted, IReadOnlyList<MissedCase> Cases);

/// <summary>One doctor's missed opportunities in counts: in all, by where they stopped (stage id → count), and by contact with the patient.</summary>
public sealed record MissedDoctorCounts(int DoctorId, string DoctorName, string? Specialty, int Total, IReadOnlyDictionary<string, int> Stages,
    int NotContacted, int NoResponse, int Responded, int Emergency);

/// <summary>
/// Missed opportunities of every doctor, as each doctor's own page counts them. Requests: how many distinct requests in all (a request
/// with several doctors counts once here, once for each of them in the list). Stages count distinct requests too.
/// </summary>
public sealed record MissedByDoctor(DateTime GeneratedAt, string From, string To, MissedSettings Settings, int Requests,
    IReadOnlyList<MissedStage> Stages, IReadOnlyDictionary<string, int> Contacted, IReadOnlyList<MissedDoctorCounts> Doctors, bool Capped);

/// <summary>
/// Missed opportunities: surgery the doctor asked for that never happened, each placed where it stopped (the furthest point it reached),
/// with the OR coordinator's contacts with the patient.
/// </summary>
public sealed class MissedService(IMissedQueries q, IOptions<MissedOptions> options, IOptions<PlanningOptions> planning, IMemoryCache? cache = null)
{
    private readonly MissedOptions _o = options.Value;
    private readonly PlanningOptions _p = planning.Value;

    /// <summary>Where a request stopped, in the order of the surgery pathway.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Hint)> Stages =
    [
        ("no-booking", "No OT booking", "Surgery requested, but no OT booking was made"),
        ("no-approval", "No approval request", "Insured and booked, but no approval was asked of the insurer"),
        ("insurer", "Insurer pending", "Approval asked, the insurer never answered (or asked for more information)"),
        ("rejected", "Insurer rejected", "The insurer refused, and no surgery since"),
        ("not-booked", "Never booked in the OR", "Approved (or cash), but no OR reservation was made"),
        ("or-cancelled", "OR booking cancelled", "The OR reservation was cancelled and not rebooked"),
        ("date-passed", "Surgery date passed", "Reserved in the OR, the date passed without surgery"),
        ("request-cancelled", "Request cancelled", "The surgery request itself was cancelled"),
    ];

    /// <summary>How long one doctor's list is kept on the server: the page, the dashboard's alert and the background preload ask for it.</summary>
    public static readonly TimeSpan DoctorKeptFor = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The doctor's list, kept for <see cref="DoctorKeptFor"/> per period and day; asked for again while being built (the page, the
    /// dashboard's alert and the background preload at once), it waits for that build instead of reading HIS again.
    /// </summary>
    public Task<MissedOpportunities> BuildAsync(DoctorInfo doctor, int? lookbackDays, CancellationToken ct)
    {
        if (cache is null) return BuildAsync(doctor, lookbackDays, DateTime.Now, ct);
        var key = $"missed|{doctor.DoctorId}|{lookbackDays ?? _o.LookbackDays}|{DateTime.Today:yyyy-MM-dd}";
        return Kept(key, DoctorKeptFor, () => BuildAsync(doctor, lookbackDays, DateTime.Now, CancellationToken.None), ct);
    }

    private static readonly object Gate = new();

    /// <summary>
    /// A build shared by key and kept for <paramref name="keptFor"/>: requests asking at the same time wait for one build (under a lock,
    /// as the cache's own get-or-create can start two). Built without the request's token: a user leaving the page must not cancel a
    /// build others wait on. A failed build is not kept: the next view tries again.
    /// </summary>
    private Task<T> Kept<T>(string key, TimeSpan keptFor, Func<Task<T>> build, CancellationToken ct)
    {
        var store = cache ?? throw new InvalidOperationException("No cache to keep the build in.");
        Lazy<Task<T>> lazy;
        lock (Gate)
        {
            if (!store.TryGetValue(key, out lazy!) || lazy is null)
            {
                lazy = new Lazy<Task<T>>(build);
                store.Set(key, lazy, keptFor);
            }
        }
        var task = lazy.Value;
        _ = task.ContinueWith(_ =>
        {
            lock (Gate) { if (store.TryGetValue(key, out Lazy<Task<T>>? kept) && ReferenceEquals(kept, lazy)) store.Remove(key); }
        }, TaskContinuationOptions.OnlyOnFaulted);
        return task.WaitAsync(ct);
    }

    public async Task<MissedOpportunities> BuildAsync(DoctorInfo doctor, int? lookbackDays, DateTime now, CancellationToken ct)
    {
        var today = now.Date;
        var days = lookbackDays ?? _o.LookbackDays;
        var (from, toExclusive, stale) = Window(days, today);
        var rows = toExclusive > from
            ? await q.CasesAsync(doctor.DoctorId, from, toExclusive, today, _o.SurgicalAdmissionTypes, ct)
            : [];
        var contacts = (await q.ContactsAsync(rows.Select(r => r.AdmissionRequestNo).ToList(), ct))
            .GroupBy(c => c.AdmissionRequestNo).ToDictionary(g => g.Key, g => g.OrderBy(c => c.At).ThenBy(c => c.LineItemNo).ToList());
        var cases = rows.Select(r => Case(r, contacts.GetValueOrDefault(r.AdmissionRequestNo) ?? [], today))
            .OrderBy(c => StageIndex(c.Stage)).ThenBy(c => ContactOrder(c.Contact.Status)).ThenByDescending(c => c.RequestDate)
            .ToList();
        var contacted = new Dictionary<string, int>
        {
            ["none"] = cases.Count(c => c.Contact.Status == "none"),
            ["no-response"] = cases.Count(c => c.Contact.Status == "no-response"),
            ["responded"] = cases.Count(c => c.Contact.Status == "responded"),
        };
        return new MissedOpportunities(new DoctorRef(doctor.DoctorId, doctor.DoctorName), now,
            from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), toExclusive.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            new MissedSettings(stale, days),
            Stages.Select(s => new MissedStage(s.Id, s.Label, s.Hint, cases.Count(c => c.Stage == s.Id))).ToList(), contacted, cases);
    }

    /// <summary>How long the summary is kept on the server for everyone (it reads every doctor's requests, and changes slowly).</summary>
    public static readonly TimeSpan SummaryKeptFor = TimeSpan.FromMinutes(10);

    /// <summary>The summary, kept for <see cref="SummaryKeptFor"/> per period and day; asked for again while being built, it waits for that build.</summary>
    public Task<MissedByDoctor> ByDoctorAsync(int? lookbackDays, CancellationToken ct)
    {
        if (cache is null) return ByDoctorAsync(lookbackDays, DateTime.Now, ct);
        var key = $"missed-doctors|{lookbackDays ?? _o.LookbackDays}|{DateTime.Today:yyyy-MM-dd}";
        return Kept(key, SummaryKeptFor, () => ByDoctorAsync(lookbackDays, DateTime.Now, CancellationToken.None), ct);
    }

    /// <summary>
    /// Every doctor's missed opportunities in counts. A request counts for each doctor with a part in it (the doctor rule of the doctor's
    /// own page: requesting, admitting, booking, surgeon, reservation and admission doctors), less a doctor blocked from the patient, so a
    /// doctor's numbers here are the numbers on their page. Only doctors the Doctors page lists (active, not a HIS dummy doctor).
    /// </summary>
    public async Task<MissedByDoctor> ByDoctorAsync(int? lookbackDays, DateTime now, CancellationToken ct)
    {
        var today = now.Date;
        var days = lookbackDays ?? _o.LookbackDays;
        var (from, toExclusive, stale) = Window(days, today);
        // One query for the whole period: it reads each HIS table once for all requests, so its cost hardly grows with the period, and
        // splitting the period (into weeks) only repeated that cost, slices competing with each other on HIS.
        var read = toExclusive > from ? await q.CasesAsync(null, from, toExclusive, today, _o.SurgicalAdmissionTypes, ct) : [];
        var capped = read.Count >= MissedQueries.AllDoctorsLimit;
        var rows = read.DistinctBy(r => r.AdmissionRequestNo)
            .OrderByDescending(r => r.RequestDate).ThenByDescending(r => r.AdmissionRequestNo).ToList();
        var contactsT = q.ContactsAsync(rows.Select(r => r.AdmissionRequestNo).ToList(), ct);
        var blockedT = q.BlockedAsync(ct);
        var ids = rows.SelectMany(DoctorsOf).Distinct().ToList();
        var doctorsT = ids.Count > 0 ? q.DoctorsAsync(ids, ct) : Task.FromResult<IReadOnlyList<MissedDoctorRow>>([]);
        await Task.WhenAll(contactsT, blockedT, doctorsT);

        var status = contactsT.Result.GroupBy(c => c.AdmissionRequestNo)
            .ToDictionary(g => g.Key, g => g.Any(c => c.Responded) ? "responded" : "no-response");
        var blocked = blockedT.Result.Select(b => (b.DoctorId, b.PatientType, b.PatientId)).ToHashSet();
        var doctors = doctorsT.Result.ToDictionary(d => d.DoctorId);
        var placed = rows.Select(r => (Row: r, Stage: Place(r).Stage, Contact: status.GetValueOrDefault(r.AdmissionRequestNo) ?? "none")).ToList();

        var perDoctor = placed
            .SelectMany(c => DoctorsOf(c.Row).Distinct()
                .Where(id => doctors.ContainsKey(id) && !blocked.Contains((id, c.Row.PatientType, c.Row.PatientId)))
                .Select(id => (Id: id, Case: c)))
            .GroupBy(x => x.Id)
            .Select(g =>
            {
                var d = doctors[g.Key];
                var list = g.Select(x => x.Case).ToList();
                return new MissedDoctorCounts(d.DoctorId, Tidy(d.DoctorName) ?? $"Doctor {d.DoctorId}", Tidy(d.Specialty), list.Count,
                    Stages.ToDictionary(s => s.Id, s => list.Count(c => c.Stage == s.Id)),
                    list.Count(c => c.Contact == "none"), list.Count(c => c.Contact == "no-response"), list.Count(c => c.Contact == "responded"),
                    list.Count(c => c.Row.Emergency));
            })
            .OrderByDescending(d => d.Total).ThenBy(d => d.DoctorName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        // The totals count the requests of the doctors listed, each once.
        var counted = placed.Where(c => DoctorsOf(c.Row).Any(id => doctors.ContainsKey(id) && !blocked.Contains((id, c.Row.PatientType, c.Row.PatientId))))
            .ToList();
        return new MissedByDoctor(now, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            toExclusive.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), new MissedSettings(stale, days), counted.Count,
            Stages.Select(s => new MissedStage(s.Id, s.Label, s.Hint, counted.Count(c => c.Stage == s.Id))).ToList(),
            new Dictionary<string, int>
            {
                ["none"] = counted.Count(c => c.Contact == "none"),
                ["no-response"] = counted.Count(c => c.Contact == "no-response"),
                ["responded"] = counted.Count(c => c.Contact == "responded"),
            },
            perDoctor, capped);
    }

    /// <summary>The 1W period: the last 7 days.</summary>
    public const int WeekDays = 7;

    /// <summary>
    /// The requests a period reads: requested in the last <paramref name="days"/> days and at least StaleDays ago. The week (1W) is
    /// the last 7 days, today included, with no age rule (stale 0): a week holds no request that old.
    /// </summary>
    public (DateTime From, DateTime ToExclusive, int Stale) Window(int days, DateTime today) =>
        days <= WeekDays
            ? (today.AddDays(-days + 1), today.AddDays(1), 0)
            : (today.AddDays(-days), today.AddDays(-_o.StaleDays + 1), _o.StaleDays); // requested StaleDays ago or earlier

    /// <summary>The doctors with a part in the request: the doctor rule of the missed opportunities page.</summary>
    private static IEnumerable<int> DoctorsOf(MissedRow r) =>
        new[] { r.RequestDoctorId, r.RequestAdmittingId, r.BookingDoctorId, r.SurgeonId, r.ReservationDoctorId, r.AdmittingDoctorId, r.PerformingDoctorId }
            .Where(id => id is > 0).Select(id => id!.Value);

    private static int StageIndex(string id) => Stages.Select((s, i) => (s.Id, i)).First(x => x.Id == id).i;

    /// <summary>Within a stage: nobody contacted first (the clearest miss), then no response, then responded.</summary>
    private static int ContactOrder(string status) => status switch { "none" => 0, "no-response" => 1, _ => 2 };

    /// <summary>Where the request stopped: the furthest point it reached on the pathway.</summary>
    public (string Stage, string Detail, DateTime? StoppedOn) Place(MissedRow r)
    {
        var insured = r.CompanyId is > 0 || r.ApprovalNo is > 0;
        var kind = r.ApprovalNo is > 0 ? InsuranceApproval.Classify(r.ApprovalStatus, r.ApprovalStatusLabel, _p) : (ApprovalKind?)null;
        var surgeryDate = r.OperationDate ?? r.PlannedSurgery;
        if (r.RequestStatus == 4)
            return ("request-cancelled", "The surgery request was cancelled in HIS", r.RequestDate);
        if (r.ReservationId is not null)
        {
            var when = r.OperationDate is { } d ? $" for {d:d MMM yyyy}" : "";
            return r.ReservationStatus is 4 or 5
                ? ("or-cancelled", $"OR reservation{when} cancelled, not rebooked", r.OperationDate)
                : ("date-passed", $"Reserved in the OR{when}, not operated", r.OperationDate);
        }
        if (r.BookingNo is null || r.BookingStatus == 4)
            return ("no-booking", r.BookingNo is null ? "No OT booking request" : "The OT booking request was cancelled", r.BookingRequestDate ?? r.RequestDate);
        var planned = surgeryDate is { } p ? $" (planned for {p:d MMM yyyy})" : "";
        if (insured)
        {
            switch (kind)
            {
                case null or ApprovalKind.Cancelled:
                    return ("no-approval", (kind is null ? "No approval request sent to " : "The approval request was cancelled: none sent since to ")
                        + (Tidy(r.Insurer) ?? "the insurer"), r.BookingRequestDate);
                case ApprovalKind.Pending or ApprovalKind.InfoRequested:
                    return ("insurer", kind is ApprovalKind.InfoRequested ? "The insurer asked for more information" : "Sent to the insurer, no answer",
                        r.SubmittedOn);
                case ApprovalKind.Rejected:
                    return ("rejected", "Rejected" + (Tidy(r.ApprovalRemarks) is { } why ? $": {why}" : ""), r.DecidedOn ?? r.SubmittedOn);
            }
            return ("not-booked", (kind is ApprovalKind.Partial ? "Partly approved" : "Approved") + $", never reserved in the OR{planned}",
                r.DecidedOn ?? r.BookingRequestDate);
        }
        return ("not-booked", $"Cash patient, OT booking made, never reserved in the OR{planned}", r.BookingRequestDate);
    }

    /// <summary>The OR flow step each stopping point belongs to: the step shown in red on the journey graph.</summary>
    private static readonly IReadOnlyDictionary<string, string> StoppedStep = new Dictionary<string, string>
    {
        ["no-booking"] = "admission-request", ["request-cancelled"] = "admission-request",
        ["no-approval"] = "coordinator", ["insurer"] = "coordinator", ["rejected"] = "coordinator",
        ["not-booked"] = "admission-booking", ["or-cancelled"] = "admission-booking",
        ["date-passed"] = "or",
    };

    /// <summary>
    /// The request's journey graph, by the OR flow's rules (<see cref="OrFlow"/>) as far as the request got: the request, the insurer and
    /// the anaesthesia appointment, the evaluation, the admission and the OR reservation. Never operated, the steps of surgery itself are
    /// missing. The step where the request stopped carries the stop as its warning (red).
    /// </summary>
    public IReadOnlyList<StageMarker> Journey(MissedRow r)
    {
        var (stage, detail, stoppedOn) = Place(r);
        var stopAt = StoppedStep[stage];
        StageMarker M(string id, (string Status, string Text) s, DateTime? when, string? who = null) =>
            new(id, OrFlow.Label(id), id == stopAt && s.Status == OrFlow.Done ? OrFlow.Pending : s.Status, when ?? (id == stopAt ? stoppedOn : null),
                Tidy(who), s.Text) { Warning = id == stopAt ? detail : null };

        var cancelledRes = r.ReservationStatus is 4 or 5;
        var liveRes = r.ReservationId is not null && !cancelledRes;
        var insured = r.CompanyId is > 0 || r.ApprovalNo is > 0;
        var kind = r.ApprovalNo is > 0 ? InsuranceApproval.Classify(r.ApprovalStatus, r.ApprovalStatusLabel, _p) : (ApprovalKind?)null;
        var request = r.RequestStatus == 4 ? (OrFlow.Pending, "Surgery request cancelled")
            : OrFlow.Request(r.RequestDate, r.BookingNo, r.BookingRequestDate, r.BookingStatus, liveRes);
        var approval = OrFlow.Approval(insured, kind, Tidy(r.ApprovalStatusLabel));
        var appointment = OrFlow.Appointment(r.AppointmentDate, r.AppointmentTime, r.EvalResultCode is > 0);
        var coordinator = OrFlow.Combine(approval.Status, appointment.Status);
        var coordinatorText = coordinator == OrFlow.Done ? "Approval and anaesthesia appointment in place"
            : string.Join("; ", new[] { approval, appointment }.Where(x => x.Status != OrFlow.Done).Select(x => x.Text));
        var unfit = OrFlow.IsUnfit(r.EvalResultCode, r.EvalResult);
        var evaluation = OrFlow.Evaluation(r.EvalResultCode, r.EvalOn is not null, unfit);
        var admission = r.AdmissionDate is { } adm ? (OrFlow.Done, $"Admitted {adm:d MMM}") : (OrFlow.Missing, "Not admitted");
        var booking = cancelledRes ? (OrFlow.Missing, "OR reservation cancelled")
            : OrFlow.BookingConfirmation(r.ReservationId is not null, r.ConfirmedOn, r.BookingStatus);
        var notOperated = (OrFlow.Missing, "Not operated");

        return
        [
            M("admission-request", request, r.RequestDate, r.RequestingDoctor),
            M("coordinator", (coordinator, coordinatorText), r.DecidedOn ?? r.SubmittedOn),
            M("anaesthesia-eval", (evaluation, evaluation == OrFlow.Done ? Tidy(r.EvalResult) ?? $"Result code {r.EvalResultCode}"
                : unfit ? $"Unfit: {r.EvalResult}" : evaluation == OrFlow.Pending ? "Result not recorded" : "Not evaluated"), r.EvalOn),
            M("admission-booking", OrFlow.AdmissionBooking(admission, booking), r.ConfirmedOn ?? r.AdmissionDate ?? r.OperationDate),
            M("or-reception", notOperated, null),
            M("holding", notOperated, null),
            M("or", notOperated, null),
            M("ward-handover", notOperated, null),
        ];
    }

    private MissedCase Case(MissedRow r, List<ContactRow> contacts, DateTime today)
    {
        var (stage, detail, stoppedOn) = Place(r);
        var list = contacts.Select(c => new MissedContact(c.At, ContactType(c.Type), Tidy(c.Coordinator), c.Responded, Tidy(c.Feedback), Tidy(c.Notes)))
            .ToList();
        var last = list.LastOrDefault();
        var answer = list.LastOrDefault(c => c.Responded);
        var summary = new MissedContactSummary(list.Count == 0 ? "none" : answer is null ? "no-response" : "responded", list.Count, last?.At,
            last?.Type, last?.Coordinator, answer?.Feedback);
        var insured = r.CompanyId is > 0 || r.ApprovalNo is > 0;
        var approval = r.ApprovalNo is > 0
            ? Tidy(r.ApprovalStatusLabel) ?? InsuranceApproval.Text(InsuranceApproval.Classify(r.ApprovalStatus, r.ApprovalStatusLabel, _p))
            : null;
        var age = r.DateOfBirth is { } dob ? (int?)Math.Max(0, (int)((today - dob.Date).TotalDays / 365.25)) : null;
        return new MissedCase(r.AdmissionRequestNo, r.RequestDate, (int)(today - r.RequestDate.Date).TotalDays, r.PatientId,
            r.PatientId.ToString(CultureInfo.InvariantCulture), Tidy(r.PatientName), age, r.Gender switch { 1 => "Male", 2 => "Female", _ => null },
            Tidy(r.Mobile), Tidy(r.Diagnosis), Lines(r.Procedures), Tidy(r.RequestingDoctor), r.Emergency, insured ? "insurance" : "cash",
            Tidy(r.Insurer), approval, stage, detail, stoppedOn, r.ReservationId, r.AdmissionNo, summary, list) { Journey = Journey(r) };
    }

    private string ContactType(int type) => _o.ContactTypes.TryGetValue(type, out var label) ? label : $"Contact type {type}";

    private static string? Tidy(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string? Lines(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join("; ", s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).Where(x => x is not null));
}
