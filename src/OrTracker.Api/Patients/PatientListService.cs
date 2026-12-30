using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Patients;

/// <summary>
/// Builds the doctor's patient list with a stage strip and time since the last step (issue #3).
/// </summary>
public sealed class PatientListService(IPatientListQueries q, IOptions<PatientListOptions> options, IOptions<JourneyOptions> journey,
    IOptions<PlanningOptions> planning, IMemoryCache cache)
{
    /// <summary>
    /// Every row of one list, built light (strips, no display details), with the list query's rows to build a page in full, and its
    /// theatres; kept for <see cref="PatientListOptions.CacheSeconds"/>.
    /// </summary>
    private sealed record BuiltList(List<PatientRow> Rows, Dictionary<int, PatientListRow> Source, List<string> Theatres)
    {
        /// <summary>The rows that are live reservations: everything but the cancelled ones, which only the Planned tile's cancelled part shows.</summary>
        public List<PatientRow> Live { get; } = Rows.Where(p => !p.Cancelled).ToList();
    }

    /// <summary>The Planned tile's part for the period's cancelled surgeries (left out of every other count, as on the Doctors page).</summary>
    public const string CancelledPart = "planned:cancelled";

    private readonly PatientListOptions _o = options.Value;
    private readonly JourneyOptions _journey = journey.Value;
    private readonly PlanningOptions _plan = planning.Value;

    public Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, int? number, int page, int pageSize, CancellationToken ct, bool openFirst = false, string? phase = null,
        string? milestone = null, string? claim = null, string? part = null, bool quick = false, bool countsOnly = false) =>
        BuildAsync(doctor, from, to, tab, stage, theatre, emergencyOnly, number, page, pageSize, DateTime.Now, ct, openFirst, phase, milestone,
            claim, part, quick, countsOnly);

    /// <summary>The order of a list built in full (journeys still in progress first) and of one cut before the heavy reads (surgery date).</summary>
    public const string OpenFirstOrder = "open-first", DateOrder = "date";

    /// <summary>
    /// <paramref name="number"/> searches in HIS for an MRN, admission request number or admission number, on any date (the period does not apply; the tab does). Tabs, theatre and emergency filter the list query's rows and the page
    /// is cut before the heavy reads, which run for the page only; the stage filter needs every row's stage strip, so with it the page is cut
    /// after. A page past the end gives the first page.
    /// <paramref name="openFirst"/> (the dashboard): journeys still in progress (a step of the OR flow not done) before completed ones,
    /// each in surgery order; like the stage filter it needs every row's stage strip, so the page is cut after.
    /// <paramref name="phase"/> keeps the patients of one <see cref="Phase"/> (upcoming, overdue, ongoing, completed); it needs the strips too.
    /// <paramref name="milestone"/> keeps the patients a dashboard tile counts (<see cref="Reached"/>), so a tile and its list agree.
    /// <paramref name="claim"/> keeps the patients of one <see cref="ClaimState"/> (a part of the Claims tile).
    /// <paramref name="part"/> ("tile:part", e.g. operated:in-theatre) keeps the patients of one part of any tile (<see cref="PartOf"/>).
    /// <paramref name="quick"/> (the dashboard's first list): open-first only when every row is already built; until then the page in
    /// surgery order (<see cref="DateOrder"/>), which reads only the page's rows in full, so the list does not wait for the tiles.
    /// <paramref name="countsOnly"/>: the list query's counts alone (surgeries planned, cancelled), no heavy reads and no rows.
    /// </summary>
    public async Task<PatientListDto> BuildAsync(DoctorInfo doctor, DateOnly from, DateOnly to, string tab, string? stage, string? theatre,
        bool? emergencyOnly, int? number, int page, int pageSize, DateTime now, CancellationToken ct, bool openFirst = false, string? phase = null,
        string? milestone = null, string? claim = null, string? part = null, bool quick = false, bool countsOnly = false)
    {
        // The stage filter, the phase filter and open-first need every row's strip: the heavy reads for all of them. The built rows are
        // kept a short while, so the dashboard's tile clicks and pages read HIS once (the key leaves out the filters applied after).
        var heavy = !string.IsNullOrWhiteSpace(stage) || !string.IsNullOrWhiteSpace(phase) || !string.IsNullOrWhiteSpace(milestone)
            || !string.IsNullOrWhiteSpace(claim) || !string.IsNullOrWhiteSpace(part) || openFirst;
        var key = $"patients:{doctor.DoctorId}:{tab.ToLowerInvariant()}:{from:yyyyMMdd}:{to:yyyyMMdd}:{theatre?.Trim().ToLowerInvariant()}:{emergencyOnly}:{number}:{now:yyyyMMdd}";
        // Quick: open-first needs every row built; until that is ready (the tiles' request builds it), the page in surgery order.
        var onlyOpenFirst = openFirst && string.IsNullOrWhiteSpace(stage) && string.IsNullOrWhiteSpace(phase) && string.IsNullOrWhiteSpace(milestone)
            && string.IsNullOrWhiteSpace(claim) && string.IsNullOrWhiteSpace(part);
        var kept = Kept<BuiltList>(key);
        if (countsOnly || (quick && onlyOpenFirst && kept is null)) heavy = false;
        if (heavy && kept is not null) return await FromBuilt(kept);

        // Tabs may need a wider HIS window than the date filter the UI shows.
        var (queryFrom, queryTo) = TabWindow(tab, from, to, now);
        var anyDate = number is not null && tab.Equals("all", StringComparison.OrdinalIgnoreCase);
        if (anyDate) (queryFrom, queryTo) = (new DateOnly(2000, 1, 1), DateOnly.FromDateTime(now).AddYears(2));
        // The list query, shared by the dashboard's requests (counts, tiles, list) asking at the same time and for a while after.
        var rows = await Shared($"patient-rows:{doctor.DoctorId}:{queryFrom:yyyyMMdd}:{queryTo:yyyyMMdd}:{number}:{now:yyyyMMdd}",
            () => q.ListAsync(doctor.DoctorId, queryFrom.ToDateTime(TimeOnly.MinValue), queryTo.AddDays(1).ToDateTime(TimeOnly.MinValue), number,
                CancellationToken.None), ct);

        var theatres = rows.Where(r => !r.Cancelled).Select(r => Tidy(r.Theatre)).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).Cast<string>().ToList();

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

        if (countsOnly)
        {
            var inPeriod = filtered.ToList();
            return Dto([], inPeriod.Count(r => !r.Cancelled), theatres) with { Cancelled = inPeriod.Count(r => r.Cancelled) };
        }

        if (!heavy)
        {
            var pool = filtered
                .Where(r => !r.Cancelled)
                .OrderBy(r => r.OperationDate.Date)
                .ThenBy(r => HisTime.At(r.OperationDate, r.ActualStart) ?? HisTime.At(r.OperationDate, r.TimeStart) ?? DateTime.MaxValue)
                .ThenBy(r => r.ReservationId)
                .ToList();
            if ((page - 1) * pageSize >= pool.Count) page = 1;
            var onPage = await BuildRowsAsync(pool.Skip((page - 1) * pageSize).Take(pageSize).ToList(), now, ct);
            return Dto(onPage, pool.Count, theatres) with { Order = DateOrder };
        }

        // Every row light: what the tiles, filters and order need, without the per-row display lookups (names, procedures). Built once
        // for every request asking at the same time (the tiles, the background preload, a tile click), and kept a while.
        var source = filtered.ToList();
        return await FromBuilt(await Shared(key, async () =>
            new BuiltList(await BuildRowsAsync(source, now, CancellationToken.None, light: true), source.ToDictionary(r => r.ReservationId), theatres), ct));

        // Filters, order and the page on the built rows; the page's rows built again in full (names, procedures, header details).
        // A page size of 0 gives the tiles only (the dashboard shows them before the list).
        async Task<PatientListDto> FromBuilt(BuiltList list)
        {
            var milestones = openFirst ? Milestones(list.Live, now, list.Rows.Count - list.Live.Count) : null;
            var cancelledPart = string.Equals(part?.Trim(), CancelledPart, StringComparison.OrdinalIgnoreCase);
            var sorted = (cancelledPart ? list.Rows.Where(p => p.Cancelled) : list.Live)
                .Where(p => cancelledPart || string.IsNullOrWhiteSpace(part) || InPart(p, part.Trim(), now))
                .Where(p => string.IsNullOrWhiteSpace(phase) || Phase(p, now).Equals(phase.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(p => string.IsNullOrWhiteSpace(milestone) || Reached(p, milestone.Trim()))
                .Where(p => string.IsNullOrWhiteSpace(claim) || p.Claim.Equals(claim.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(p => string.IsNullOrWhiteSpace(stage)
                    || p.CurrentStage?.Equals(stage, StringComparison.OrdinalIgnoreCase) == true
                    || p.Stages.Any(s => s.Id.Equals(stage, StringComparison.OrdinalIgnoreCase) && s.Status is "pending" or "missing"))
                .OrderBy(p => openFirst && IsComplete(p))
                .ThenBy(p => p.OrDate ?? DateTime.MaxValue)
                .ThenBy(p => p.OrTime ?? DateTime.MaxValue)
                .ThenByDescending(p => p.WaitHours ?? 0)
                .ToList();
            if (pageSize == 0 || (page - 1) * pageSize >= sorted.Count) page = 1;
            var onPage = sorted.Skip((page - 1) * pageSize).Take(pageSize).Select(p => list.Source[p.ReservationId]).ToList();
            var full = (await BuildRowsAsync(onPage, now, ct)).ToDictionary(p => p.ReservationId);
            return Dto(onPage.Select(r => full[r.ReservationId]).ToList(), sorted.Count, list.Theatres, milestones) with { Order = OpenFirstOrder };
        }

        PatientListDto Dto(List<PatientRow> shown, int total, List<string> theatres, IReadOnlyList<JourneyMilestone>? summary = null) => new(
            new DoctorRef(doctor.DoctorId, doctor.DoctorName),
            from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), tab, now,
            new PatientListSettings(_o.WaitThresholdHours), theatres, shown, total, page, pageSize) { Milestones = summary };
    }

    /// <summary>
    /// Where the patient's surgery stands: completed (back on the ward), ongoing (surgery started, the journey not finished),
    /// overdue (not started, the surgery date has passed) or upcoming (not started, today or later). Started: the intra-procedure step
    /// has anything recorded.
    /// </summary>
    public static string Phase(PatientRow p, DateTime now)
    {
        if (IsComplete(p)) return "completed";
        var started = p.Stages.Any(s => s.Id == "or" && s.Status != OrFlow.Missing);
        if (started) return "ongoing";
        return p.OrDate is { } d && d.Date < now.Date ? "overdue" : "upcoming";
    }

    /// <summary>
    /// A journey is complete once the patient is back on the ward (the last step of the OR flow is done), even when HIS has a gap at an
    /// earlier step: the gap stays on the strip, but the patient no longer waits anywhere.
    /// </summary>
    public static bool IsComplete(PatientRow p) => p.Stages.Any(s => s.Id == "ward-handover" && s.Status == OrFlow.Done);

    private static readonly object Gate = new();

    /// <summary>
    /// A HIS read shared by key: every request asking while it runs waits for the same read, and its answer is kept for
    /// <see cref="PatientListOptions.CacheSeconds"/> after it is done. A failed read is not kept. The read runs on to the end when a
    /// request leaves, for the others waiting on it.
    /// </summary>
    private Task<T> Shared<T>(string key, Func<Task<T>> read, CancellationToken ct)
    {
        if (_o.CacheSeconds <= 0) return read().WaitAsync(ct);
        Lazy<Task<T>> lazy;
        var created = false;
        lock (Gate)
        {
            // A failed read may still be here for a moment, until the continuation below has run: it is not handed out.
            if (!cache.TryGetValue(key, out lazy!) || lazy is null || (lazy.IsValueCreated && lazy.Value is { IsCompleted: true, IsCompletedSuccessfully: false }))
            {
                lazy = new Lazy<Task<T>>(read);
                // While it runs it stays (however long HIS takes); once done, for CacheSeconds from then.
                cache.Set(key, lazy);
                created = true;
            }
        }
        var task = lazy.Value;
        if (created)
            _ = task.ContinueWith(t =>
            {
                lock (Gate)
                {
                    if (!cache.TryGetValue(key, out Lazy<Task<T>>? now) || !ReferenceEquals(now, lazy)) return;
                    if (t.IsCompletedSuccessfully) cache.Set(key, lazy, TimeSpan.FromSeconds(_o.CacheSeconds));
                    else cache.Remove(key);
                }
            }, TaskScheduler.Default);
        return task.WaitAsync(ct);
    }

    /// <summary>The answer of the shared read of this key when it is done and kept; null while it runs or when there is none.</summary>
    private T? Kept<T>(string key) where T : class =>
        cache.TryGetValue(key, out Lazy<Task<T>>? lazy) && lazy is { IsValueCreated: true } && lazy.Value.IsCompletedSuccessfully
            ? lazy.Value.Result : null;

    /// <summary>
    /// The heavy reads (names, procedures, evaluation, labs, the journey header's details) for these rows, then their stage strips.
    /// Light: without the display details, for rows that are counted and ordered but not shown. The details are read a few reservations
    /// at a time (<see cref="PatientListOptions.DetailsBatchSize"/>), some at once: their cost grows with each reservation on a real HIS,
    /// so one read of every patient can run past the command timeout where small ones do not.
    /// </summary>
    private async Task<List<PatientRow>> BuildRowsAsync(List<PatientListRow> rows, DateTime now, CancellationToken ct, bool light = false)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.ReservationId).ToList();
        var batches = ids.Chunk(Math.Max(1, _o.DetailsBatchSize)).ToList();
        var read = new IReadOnlyList<PatientDetailRow>[batches.Count];
        var labsT = q.LabsAsync(ids, ct);
        var detailsT = Parallel.ForEachAsync(Enumerable.Range(0, batches.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _o.DetailsBatchesAtOnce), CancellationToken = ct },
            async (i, c) => read[i] = await q.DetailsAsync(batches[i], c, light));
        await Task.WhenAll(detailsT, labsT);
        var details = read.SelectMany(x => x).ToDictionary(x => x.ReservationId);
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
            var row = BuildRow(full, d, labsByRes.GetValueOrDefault(r.ReservationId) ?? [], now);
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

    private PatientRow BuildRow(PatientListRow r, PatientDetailRow? d, List<PatientLabFactRow> labs, DateTime now)
    {
        d ??= new PatientDetailRow { ReservationId = r.ReservationId };
        var surgeryStart = HisTime.At(r.OperationDate, r.ActualStart);
        var surgeryEnd = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End;
        var anaesthesia = HisTime.Span(r.OperationDate, r.AnesthesiaStart, r.AnesthesiaEnd);
        var planned = HisTime.At(r.OperationDate, r.TimeStart);
        var preLabs = labs.Where(l => surgeryStart is null || (l.OrderDate ?? l.ResultedOn) is not { } at || at < surgeryStart).ToList();

        StageMarker M(string id, (string Status, string Text) s, DateTime? when, string? who = null, string? warning = null) =>
            new(id, OrFlow.Label(id), s.Status, when, Tidy(who), s.Text) { Warning = warning };

        // The SME OR flow, in OrFlow.Steps order, with the rules the journey uses.
        var kind = d.ApprovalStatus is null && d.ApprovalLabel is null && d.ApprovalOn is null ? (ApprovalKind?)null
            : InsuranceApproval.Classify(d.ApprovalStatus, d.ApprovalLabel, _plan);
        var approval = OrFlow.Approval(d.CompanyId is > 0 || kind is not null, kind, d.ApprovalLabel);
        var investigations = OrFlow.Investigations(preLabs.Count, preLabs.Count(l => l.HasResult), d.RadStudies, d.RadReported);
        var appointment = OrFlow.Appointment(d.AppointmentDate, d.AppointmentTime, r.EvalResultCode is > 0);
        var coordinator = OrFlow.Combine(approval.Status, investigations.Status, appointment.Status);
        var coordinatorText = coordinator == OrFlow.Done ? "Approval, investigations and appointment in place"
            : string.Join("; ", new[] { approval, investigations, appointment }.Where(x => x.Status != OrFlow.Done).Select(x => x.Text));
        var unfit = OrFlow.IsUnfit(r.EvalResultCode, r.EvalResult);
        var evalStatus = OrFlow.Evaluation(r.EvalResultCode, r.HasEvalForm, unfit);
        var intraOp = OrFlow.IntraOp(d.RoomIn, anaesthesia.Start, surgeryStart, surgeryEnd, anaesthesia.End, d.RoomOut);
        var operationRoom = OrFlow.OperationRoom(intraOp, OrFlow.Recovery(d.RecoveryScore, _journey.AldreteDischargeMin, d.HasRecovery));
        var surgeryDone = surgeryEnd is not null || d.RoomOut is not null;
        var booking = OrFlow.BookingConfirmation(true, r.ConfirmedOn, r.BookingStatus);
        var admission = OrFlow.Admission(r.AdmissionDate, d.GeneralConsent);

        var stages = new List<StageMarker>
        {
            // Every row is a live OR reservation (the list leaves out cancelled and postponed ones): the procedure is scheduled.
            M("admission-request", OrFlow.Request(r.RequestDate, r.BookingNo, r.BookingRequestDate, r.BookingStatus, reserved: true), r.RequestDate, r.RequestingDoctor),
            M("coordinator", (coordinator, coordinatorText),
                new[] { d.ApprovalOn, d.AppointmentBookedOn, preLabs.Max(l => l.ResultedOn), d.RadOn }.Max(), null,
                kind is ApprovalKind.Rejected ? "Rejected by the insurer" : null),
            M("anaesthesia-eval", (evalStatus, evalStatus == OrFlow.Done ? r.EvalResult ?? $"Result code {r.EvalResultCode}"
                : unfit ? $"Unfit: {r.EvalResult}" : evalStatus == OrFlow.Pending ? "Result not recorded" : "Not evaluated"),
                r.EvalOn, null, unfit ? $"Unfit for surgery: {r.EvalResult}" : null),
            M("admission-booking", OrFlow.AdmissionBooking(admission,
                    booking.Status == OrFlow.Done ? (booking.Status, $"{Tidy(r.Theatre) ?? "OR"} {r.OperationDate:d MMM} {r.TimeStart}".Trim()) : booking),
                new[] { r.AdmissionDate, r.ConfirmedOn ?? r.BookedOn ?? planned ?? r.OperationDate }.Max(),
                Tidy(r.Surgeon) ?? r.ConfirmedByName ?? r.BookedByName),
            M("or-reception", OrFlow.Reception(r.ArrivedOn, d.HandedOverOn, d.ReceivedOn), r.ArrivedOn ?? d.ReceivedOn ?? d.HandedOverOn),
            M("holding", OrFlow.Holding(d.SurgeonConfirmedOn is not null, d.AnaesthetistConfirmedOn is not null, d.HasPreInduction),
                new[] { d.SurgeonConfirmedOn, d.AnaesthetistConfirmedOn }.Max() ?? d.PreInductionOn),
            M("or", operationRoom,
                intraOp.Status == OrFlow.Done ? d.RecoveryOn ?? d.RoomOut ?? surgeryEnd : surgeryStart ?? anaesthesia.Start ?? d.RoomIn, r.Surgeon),
            M("ward-handover", OrFlow.WardHandover(d.TransferredTo, d.HasWardNurse ? "ward nurse" : null, r.OpReportOn is not null, surgeryDone),
                d.RecoveryOn ?? r.OpReportOn),
        };

        // Waiting step: a step held up by a warning (unfit, rejected) wins; else the first pending step (started, held up) after the
        // last done one, else the first missing one after it. A step left pending before a later step was done does not hold the
        // patient (the flow moved on). Wait clock: from the latest step done before it (not a time in the future).
        var lastDoneAny = stages.LastOrDefault(s => s.Status == "done");
        var after = stages.Skip(lastDoneAny is null ? 0 : stages.IndexOf(lastDoneAny) + 1).ToList();
        var waiting = stages.FirstOrDefault(s => s.Status == "pending" && s.Warning is not null)
            ?? after.FirstOrDefault(s => s.Status == "pending")
            ?? after.FirstOrDefault(s => s.Status == "missing");
        var before = waiting is null ? stages : stages.Take(stages.IndexOf(waiting)).ToList();
        var lastDone = before.Where(s => s.Status == "done" && s.When is { } at && at <= now).MaxBy(s => s.When)
            ?? before.LastOrDefault(s => s.Status == "done");
        var waitFrom = lastDone?.When;
        double? waitHours = waitFrom is { } w ? Math.Max(0, (now - w).TotalHours) : null;
        var onWard = stages.Single(s => s.Id == "ward-handover");
        var waitText = waiting is null && onWard.Status == OrFlow.Done
            ? onWard.When is { } back && back <= now ? $"Back on ward {Humanize((now - back).TotalHours)} ago" : "Back on ward"
            : BuildWaitText(lastDone, waiting, waitHours);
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
            r.Emergency || r.Priority is 1, stages, waiting?.Id, waitText, waitHours, warn, current)
        { Claim = ClaimState(d.CompanyId is > 0 || kind is not null, kind), Cancelled = r.Cancelled,
            Parts = new Dictionary<string, string>
            {
                [OrFlow.AdmissionPart] = admission.Status, [OrFlow.BookingPart] = booking.Status, [OrFlow.TheatrePart] = intraOp.Status,
            },
        };
    }

    /// <summary>
    /// The dashboard's journey funnel over these patients, in journey order: eight milestones of the OR flow (the dashboard shows eight
    /// tiles at most). Reached: the step is done (Claim approved: the insurer's part of the coordinator step). Waiting: the patient's waiting step is this one. Held: the step carries a warning.
    /// </summary>
    /// <paramref name="cancelled"/>: the period's cancelled surgeries, a part of the Planned tile that its number leaves out.
    public static IReadOnlyList<JourneyMilestone> Milestones(IReadOnlyList<PatientRow> rows, DateTime now, int cancelled = 0)
    {
        // A tile that counts one part of a merged step (Operated: the theatre) leaves out the patients whose part is done: a patient in
        // recovery is operated, not waiting there.
        static bool PartOpen(string id, PatientRow p) => !MilestoneSteps.TryGetValue(id, out var ms) || ms.Part is null || StatusOf(p, id) != OrFlow.Done;
        int Waiting(string id, string step) => rows.Count(p => p.WaitingStep == step && PartOpen(id, p));
        // Held up: a warning on a step not done (unfit, claim rejected). A done step with a warning (checklist No) does not hold anyone.
        int Held(string step, string? id = null) => rows.Count(p => p.Stages.Any(s => s.Id == step && s.Warning is not null && s.Status != OrFlow.Done)
            && (id is null || PartOpen(id, p)));
        var n = rows.Count;
        JourneyMilestone Step(string id, string label, string step, string hint) =>
            new(id, label, step, rows.Count(p => Reached(p, id)), Waiting(id, step), Held(step, id), n, hint)
            {
                Phases = StepParts[id].Select(sp => new JourneyPhase(sp.Id, sp.Label, rows.Count(p => PartOf(p, id, now) == sp.Id), sp.Hint)).ToList(),
            };
        return
        [
            new("planned", "Planned", null, n, 0, 0, n, "Surgeries planned in the period (not cancelled)")
            {
                Phases =
                [
                    new("upcoming", "upcoming", rows.Count(p => Phase(p, now) == "upcoming"), "Surgery today or later, not started yet"),
                    new("overdue", "overdue", rows.Count(p => Phase(p, now) == "overdue"), "The surgery date has passed and the surgery has not started"),
                    new("ongoing", "ongoing", rows.Count(p => Phase(p, now) == "ongoing"), "In surgery, or operated with the journey not finished (recovery, ward handover)"),
                    new("completed", "completed", rows.Count(p => Phase(p, now) == "completed"), "Back on the ward: the OR journey is over"),
                    new("cancelled", "cancelled", cancelled, "Surgeries of the period that were cancelled: not counted in Planned"),
                ],
            },
            Step("requested", "OT requested", "admission-request", "Admission request with the procedure scheduled (OT booking request)"),
            new("claim", "Claims", null, n, 0, Held("coordinator"), n, "The insurance claims of the period's patients")
            {
                Phases =
                [
                    new("cash", "cash", rows.Count(p => p.Claim == "cash"), "No insurer: cash patients need no claim"),
                    new("requested", "requested", rows.Count(p => p.Claim == "requested"), "Sent to the insurer, not yet approved (waiting, more information asked, or rejected)"),
                    new("approved", "approved", rows.Count(p => p.Claim == "approved"), "Approved by the insurer, fully or in part"),
                    new("not-requested", "not requested", rows.Count(p => p.Claim == "not-requested"), "Insured, but no approval sent to the insurer (or it was cancelled)"),
                ],
            },
            Step("anaesthesia", "Fit for anaesthesia", "anaesthesia-eval", "Anaesthesia evaluation found the patient fit"),
            Step("admitted", "Admitted", "admission-booking", "Admitted as inpatient, general consent signed"),
            Step("ot-reserved", "OT reserved", "admission-booking", "The OR reservation is confirmed"),
            Step("operated", "Operated", "or", "Out of theatre (room time out, or the end of surgery)"),
            Step("on-ward", "Back on ward", "ward-handover", "Handed over to the ward with the procedure notes"),
        ];
    }

    /// <summary>
    /// Where a patient's claim stands: cash (no insurer, no approval), approved (fully or in part), requested (sent to the insurer: waiting,
    /// more information asked or rejected) or not-requested (insured, none sent, or cancelled).
    /// </summary>
    public static string ClaimState(bool insured, ApprovalKind? kind) => kind switch
    {
        null => insured ? "not-requested" : "cash",
        ApprovalKind.Approved or ApprovalKind.Partial => "approved",
        ApprovalKind.Cancelled => "not-requested",
        _ => "requested",
    };

    /// <summary>
    /// The parts of each step tile, by where the patient stands on the step: done, held (not done, with a warning: unfit), pending
    /// (started, not done) or missing (nothing in HIS yet). A tile leaves out a part its step cannot have (only the evaluation holds).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Id, string Label, string Hint)>> StepParts =
        new Dictionary<string, IReadOnlyList<(string Id, string Label, string Hint)>>(StringComparer.OrdinalIgnoreCase)
        {
            ["requested"] = [("done", "scheduled", "Procedure scheduled: OT booking request or OR reservation"),
                ("pending", "not scheduled", "Admission requested, procedure not yet scheduled"), ("missing", "no request", "No admission request in HIS")],
            ["anaesthesia"] = [("done", "fit", "Evaluated fit for anaesthesia"), ("held", "unfit", "Evaluated unfit for surgery"),
                ("pending", "result awaited", "Evaluation started, result not recorded"), ("missing", "not evaluated", "No anaesthesia evaluation in HIS")],
            ["admitted"] = [("done", "admitted", "Admitted with the general consent"), ("pending", "consent pending", "Admitted, general consent not signed"),
                ("missing", "not admitted", "Not admitted yet")],
            ["ot-reserved"] = [("done", "confirmed", "OR reservation confirmed"), ("pending", "awaiting confirmation", "Reserved, not yet confirmed"),
                ("missing", "not reserved", "No OR reservation confirmed or requested")],
            ["operated"] = [("done", "operated", "Out of theatre"), ("pending", "in theatre", "In the OR now: started, not out"),
                ("missing", "not yet", "Surgery not started")],
            ["on-ward"] = [("done", "on ward", "Handed over to the ward"), ("pending", "handover pending", "Operated, handover to the ward not complete"),
                ("missing", "not yet", "Not yet at the ward handover")],
        };

    /// <summary>The part of a tile the patient is in: Planned by phase, Claims by claim state, a step tile by the step's status.</summary>
    public static string PartOf(PatientRow p, string tile, DateTime now)
    {
        switch (tile.ToLowerInvariant())
        {
            case "planned": return Phase(p, now);
            case "claim": return p.Claim;
        }
        if (!MilestoneSteps.TryGetValue(tile, out var ms)) return "";
        if (ms.Part is not null) return StatusOf(p, tile); // a part of a merged step: its own status (no warnings)
        var s = p.Stages.FirstOrDefault(x => x.Id == ms.Step);
        if (s is null) return "missing";
        if (s.Status == OrFlow.Done) return "done";
        if (s.Warning is not null && StepParts.TryGetValue(tile, out var parts) && parts.Any(x => x.Id == "held")) return "held";
        return s.Status == OrFlow.Pending ? "pending" : "missing";
    }

    /// <summary>Whether the patient is in a tile's part, written "tile:part".</summary>
    public static bool InPart(PatientRow p, string tileAndPart, DateTime now)
    {
        var i = tileAndPart.IndexOf(':');
        return i > 0 && PartOf(p, tileAndPart[..i], now).Equals(tileAndPart[(i + 1)..], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The OR flow step of each dashboard milestone; Claim approved is the insurer's part of the coordinator step.</summary>
    /// Admitted, OT reserved and Operated count one part of a merged step (OrFlow.AdmissionPart, BookingPart, TheatrePart).
    public static readonly IReadOnlyDictionary<string, (string Step, string? Part)> MilestoneSteps =
        new Dictionary<string, (string Step, string? Part)>(StringComparer.OrdinalIgnoreCase)
        {
            ["requested"] = ("admission-request", null), ["claim"] = ("coordinator", null), ["anaesthesia"] = ("anaesthesia-eval", null),
            ["admitted"] = ("admission-booking", OrFlow.AdmissionPart), ["ot-reserved"] = ("admission-booking", OrFlow.BookingPart),
            ["operated"] = ("or", OrFlow.TheatrePart), ["on-ward"] = ("ward-handover", null),
        };

    /// <summary>
    /// Where the patient stands on a milestone tile's step, or on its part of a merged step (the part's status; the step's when the row
    /// carries no parts).
    /// </summary>
    public static string StatusOf(PatientRow p, string tile)
    {
        if (!MilestoneSteps.TryGetValue(tile, out var ms)) return OrFlow.Missing;
        if (ms.Part is not null && p.Parts?.TryGetValue(ms.Part, out var part) == true) return part;
        return p.Stages.FirstOrDefault(s => s.Id == ms.Step)?.Status ?? OrFlow.Missing;
    }

    /// <summary>Whether the patient is counted by a milestone tile: Planned counts everyone, Claim approved the claim, the rest their step done.</summary>
    public static bool Reached(PatientRow p, string milestone) => milestone.ToLowerInvariant() switch
    {
        "planned" => true,
        "claim" => true, // the Claims tile counts everyone; its parts split them
        var id => MilestoneSteps.ContainsKey(id) && StatusOf(p, id) == OrFlow.Done,
    };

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
        "admission-request" => "procedure not yet scheduled",
        "coordinator" => (waiting.Detail ?? "coordinator follow-up pending").ToLowerInvariant(),
        "anaesthesia-eval" => waiting.Warning is not null ? "patient found unfit for surgery" : "anaesthesia evaluation result awaited",
        "admission-booking" => (waiting.Detail ?? "admission or OR confirmation pending").ToLowerInvariant(),
        "or-reception" => "not yet received in OR",
        "holding" => "final confirmation awaited",
        "or" => (waiting.Detail ?? "in the operation room").ToLowerInvariant(),
        "ward-handover" => (waiting.Detail ?? "handover pending").ToLowerInvariant(),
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
