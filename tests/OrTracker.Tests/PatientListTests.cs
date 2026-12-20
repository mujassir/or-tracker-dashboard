using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Patients;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>Patient list stage strip and wait text on faked HIS rows (issue #3).</summary>
public sealed class PatientListServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);
    private static readonly DoctorInfo Doctor = new() { DoctorId = 1001, DoctorName = "Dr. Sara Malik", IsActive = true };

    private sealed class Fake : IPatientListQueries
    {
        public List<PatientListRow> Rows { get; } = [];
        public List<PatientLabFactRow> Labs { get; } = [];

        /// <summary>How many times the list was read from "HIS".</summary>
        public int ListReads => _listReads;
        private int _listReads;
        /// <summary>The list read takes this long (to ask for it twice at once).</summary>
        public TimeSpan ListDelay { get; set; }
        /// <summary>The next list read fails, as a HIS timeout would.</summary>
        public bool FailNextList { get; set; }
        public async Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct)
        {
            Interlocked.Increment(ref _listReads);
            if (ListDelay > TimeSpan.Zero) await Task.Delay(ListDelay, ct);
            if (FailNextList) { FailNextList = false; throw new InvalidOperationException("HIS took too long."); }
            return Rows.Where(r => number is null || r.PatientId == number || r.AdmissionRequestNo == number || (r.AdmissionNo > 0 && r.AdmissionNo == number)).ToList();
        }
        public List<PatientDetailRow> Details { get; } = [];
        /// <summary>The reservations each details read asked for, and whether it was light.</summary>
        public List<(int Count, bool Light)> DetailReads { get; } = [];
        public Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct, bool light = false)
        {
            lock (DetailReads) DetailReads.Add((reservationIds.Count, light));
            return Task.FromResult<IReadOnlyList<PatientDetailRow>>(Details.Where(x => reservationIds.Contains(x.ReservationId)).ToList());
        }
        public Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientLabFactRow>>(Labs.Where(l => reservationIds.Contains(l.ReservationId)).ToList());
    }

    private static PatientListService Service(Fake f) =>
        new(f, Options.Create(new PatientListOptions()), Options.Create(new JourneyOptions()), Options.Create(new PlanningOptions()),
            new MemoryCache(new MemoryCacheOptions()));

    private static Task<PatientListDto> Build(Fake f, string tab = "all") =>
        Service(f).BuildAsync(
            Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), tab, null, null, null, null, 1, 10, Now, CancellationToken.None);

    [Fact]
    public async Task Stage_strip_follows_the_sme_or_flow_and_waits_on_the_coordinator()
    {
        var op = Now.Date.AddDays(1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 1, AdmissionRequestNo = 10, AdmissionNo = 20, PatientType = 1, PatientId = 1,
            PatientName = "Fatima  Sample", OperationDate = op, TimeStart = "10:00", Theatre = "OR 1", Procedures = "030101 - Lap chole",
            RequestDate = op.AddDays(-5), RequestingDoctor = "Dr. Sara Malik", BookedOn = op.AddDays(-4), Priority = 2,
            BookingNo = 50001, BookingRequestDate = op.AddDays(-4), BookingStatus = 79, Surgeon = "Dr. Sara Malik",
        });
        f.Labs.Add(new PatientLabFactRow { ReservationId = 1, OrderNo = 1, OrderDate = op.AddDays(-1), HasResult = false });
        var list = await Build(f, "upcoming");
        var p = Assert.Single(list.Patients);
        Assert.Equal(OrFlow.Steps.Select(s => s.Id), p.Stages.Select(s => s.Id));
        Assert.Equal("done", Stage(p, "admission-request").Status);   // procedure scheduled
        Assert.Equal("pending", Stage(p, "coordinator").Status);       // labs awaiting results, no anaesthesia appointment
        Assert.Equal("pending", Stage(p, "admission-booking").Status); // not admitted, OR not yet confirmed
        Assert.Contains("not yet confirmed", Stage(p, "admission-booking").Detail);
        Assert.Equal("missing", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("missing", Stage(p, "or").Status);
        Assert.Equal("coordinator", p.WaitingStep); // the first step held up, not the next one due
        Assert.Contains("1 lab order(s) awaiting results", p.WaitText);
        Assert.Equal("Fatima Sample", p.PatientName);
    }

    [Fact]
    public async Task After_surgery_waits_in_the_operation_room_until_recovery_is_done_then_on_the_ward_handover()
    {
        var op = Now.Date.AddDays(-1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 2, AdmissionRequestNo = 11, AdmissionNo = 21, PatientType = 1, PatientId = 2,
            PatientName = "Ali Example", OperationDate = op, TimeStart = "08:00",
            ActualStart = "08:10", ActualEnd = "10:00", AnesthesiaStart = "07:55", AnesthesiaEnd = "10:15",
            RequestDate = op.AddDays(-4), BookedOn = op.AddDays(-3), ConfirmedOn = op.AddDays(-3), Theatre = "OR 2",
            BookingStatus = 42, AdmissionDate = op.AddDays(-1), ArrivedOn = op.AddHours(7), EvalResultCode = 1, EvalResult = "Fit", HasEvalForm = true,
        });
        var list = await Build(f, "in-hospital");
        var p = Assert.Single(list.Patients);
        Assert.Equal("done", Stage(p, "or").Status); // out of theatre, no recovery record: the patient moves on
        Assert.Contains("recovery not recorded", Stage(p, "or").Detail);
        Assert.Equal("done", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("pending", Stage(p, "ward-handover").Status);
        Assert.Equal("ward-handover", p.WaitingStep);
        Assert.True(p.WaitHours > 0);

        f.Details.Add(new PatientDetailRow { ReservationId = 2, HasRecovery = true, RecoveryScore = 8, RecoveryOn = op.AddHours(10.5) });
        p = Assert.Single((await Build(f, "in-hospital")).Patients);
        Assert.Equal("pending", Stage(p, "or").Status);
        Assert.Equal("or", p.WaitingStep);
        Assert.Contains("aldrete 8, below 9", p.WaitText);
        Assert.Equal(1, PatientListService.Milestones([p], Now).Single(m => m.Id == "operated").Reached); // in recovery: operated
    }

    private static StageMarker Stage(PatientRow p, string id) => p.Stages.Single(s => s.Id == id);

    [Fact]
    public async Task Pages_after_the_filters_and_searches_by_mrn_or_admission_request()
    {
        var f = new Fake();
        for (var i = 0; i < 12; i++)
            f.Rows.Add(new PatientListRow { ReservationId = 100 + i, AdmissionRequestNo = 500 + i, PatientId = 300 + i, AdmissionNo = 700 + i, PatientType = 1, OperationDate = new DateTime(2026, 11, 10).AddDays(i) });
        var svc = Service(f);
        Task<PatientListDto> Run(int? number, int page) =>
            svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), "all", null, null, null, number, page, 10, Now, CancellationToken.None);

        var second = await Run(null, 2);
        Assert.Equal((12, 2, 2), (second.Total, second.Page, second.Patients.Count));
        Assert.Equal(110, second.Patients[0].ReservationId);
        Assert.Equal(1, (await Run(null, 9)).Page);                       // past the end: the first page
        Assert.Equal(103, Assert.Single((await Run(303, 1)).Patients).ReservationId);   // MRN
        Assert.Equal(105, Assert.Single((await Run(505, 1)).Patients).ReservationId);   // admission request number
        Assert.Equal(107, Assert.Single((await Run(707, 1)).Patients).ReservationId);   // admission number
        f.Rows.Add(new PatientListRow { ReservationId = 900, AdmissionRequestNo = 900, PatientId = 900, PatientType = 1, OperationDate = new DateTime(2025, 3, 1) });
        Assert.Equal(900, Assert.Single((await Run(900, 1)).Patients).ReservationId);   // a search is not limited to the period
    }

    [Fact]
    public async Task Rows_on_the_page_carry_the_journey_header_details()
    {
        var op = Now.Date.AddDays(-1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 1, PatientId = 1, AdmissionNo = 5, PatientType = 1, OperationDate = op,
            ActualStart = "09:00", ActualEnd = "10:30", Surgeon = "Dr. Sara  Malik" });
        f.Details.Add(new PatientDetailRow { ReservationId = 1, Diagnosis = "Gallstones", RoomId = "W2-201", BedId = "B1",
            Anaesthetist = "Dr. Maya Aziz", Asa = "2", Allergies = "Penicillin" });
        var list = await Service(f).BuildAsync(
            Doctor, DateOnly.FromDateTime(op), DateOnly.FromDateTime(op), "all", null, null, null, null, 1, 10, Now, CancellationToken.None);

        var d = Assert.Single(list.Patients).Details!;
        Assert.Equal(new PatientDetails("Gallstones", "Room W2-201", "Bed B1", "Dr. Sara Malik", "Dr. Maya Aziz", "2", "Penicillin",
            op.AddHours(9), op.AddHours(10.5)), d);
    }

    [Fact]
    public async Task An_unfit_patient_is_flagged_on_the_strip()
    {
        var op = Now.Date.AddDays(2);
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 3, AdmissionRequestNo = 12, PatientId = 3, PatientType = 1, OperationDate = op,
            RequestDate = op.AddDays(-6), BookingNo = 1, BookingRequestDate = op.AddDays(-5), BookingStatus = 42, ConfirmedOn = op.AddDays(-4) });
        f.Details.Add(new PatientDetailRow { ReservationId = 3, EvalResultCode = 3, EvalResult = "Not fit, deferred", EvalOn = op.AddDays(-3), HasEvalForm = true,
            AppointmentDate = op.AddDays(-3) });
        var p = Assert.Single((await Build(f, "upcoming")).Patients);
        var eval = Stage(p, "anaesthesia-eval");
        Assert.Equal("pending", eval.Status);
        Assert.Equal("Unfit for surgery: Not fit, deferred", eval.Warning);
    }

    [Fact]
    public void A_journey_is_complete_once_the_patient_is_back_on_the_ward()
    {
        static StageMarker M(string id, string status) => new(id, id, status, null, null, null);
        static PatientRow Row(params StageMarker[] stages) => new(1, 1, 0, 1, null, null, null, null, null, null, null, null, null, false,
            stages, null, null, null, false, null);
        Assert.True(PatientListService.IsComplete(Row(M("coordinator", "done"), M("ward-handover", "done"))));
        // A gap in HIS at an earlier step does not keep the journey open.
        Assert.True(PatientListService.IsComplete(Row(M("coordinator", "pending"), M("holding", "pending"), M("ward-handover", "done"))));
        Assert.False(PatientListService.IsComplete(Row(M("coordinator", "done"), M("ward-handover", "pending"))));
        Assert.False(PatientListService.IsComplete(Row(M("coordinator", "done"), M("ward-handover", "missing"))));
        Assert.False(PatientListService.IsComplete(Row()));
    }

    [Fact]
    public async Task A_direct_reservation_counts_as_requested_and_back_on_ward_says_so()
    {
        var op = Now.Date.AddDays(-2);
        var f = new Fake();
        // No OT booking request: the OR reserved directly. Operated, recovered and handed over to the ward; no approval in HIS.
        f.Rows.Add(new PatientListRow { ReservationId = 9, AdmissionRequestNo = 19, AdmissionNo = 29, PatientType = 1, PatientId = 9,
            OperationDate = op, TimeStart = "08:00", ActualStart = "08:05", ActualEnd = "09:00", RequestDate = op.AddDays(-5),
            ConfirmedOn = op.AddDays(-3), AdmissionDate = op.AddDays(-1) });
        f.Details.Add(new PatientDetailRow { ReservationId = 9, TransferredTo = "Ward", HasRecovery = true, RecoveryScore = 10,
            RecoveryOn = op.AddHours(11), OpReportOn = op.AddHours(10), CompanyId = 301 });
        var list = await Service(f).BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), "all", null, null, null, null,
            1, 10, Now, CancellationToken.None, openFirst: true);
        var p = Assert.Single(list.Patients);
        Assert.Equal("done", Stage(p, "admission-request").Status);
        Assert.NotEqual("done", Stage(p, "coordinator").Status); // the approval gap stays on the strip
        Assert.Equal("done", Stage(p, "ward-handover").Status);
        Assert.Equal("Back on ward 2 days ago", p.WaitText);
        Assert.Equal("completed", PatientListService.Phase(p, Now));
        var m = list.Milestones!.ToDictionary(x => x.Id);
        Assert.Equal(1, m["requested"].Reached);
        Assert.Equal(1, m["planned"].Phases!.Single(x => x.Id == "completed").Count);
    }

    [Fact]
    public async Task Open_first_pages_after_building_every_strip()
    {
        var f = new Fake();
        for (var i = 1; i <= 3; i++)
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(-i), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-10) });
        var list = await Service(f).BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), "all", null, null, null, null,
            1, 2, Now, CancellationToken.None, openFirst: true);
        Assert.Equal(3, list.Total);
        Assert.Equal([3, 2], list.Patients.Select(p => p.ReservationId)); // all in progress: surgery order
    }

    [Fact]
    public void Milestones_count_reached_waiting_and_held_in_journey_order()
    {
        static StageMarker M(string id, string status, string? warning = null) => new(id, id, status, null, null, null) { Warning = warning };
        static PatientRow Row(string? waiting, string claim, params StageMarker[] stages) => new(1, 1, 0, 1, null, null, null, null, null, null, null, null, null, false,
            stages, waiting, null, null, false, null) { Claim = claim };
        var rows = new[]
        {
            // Operated, claim approved, waiting on the ward handover.
            Row("ward-handover", "approved", M("admission-request", "done"), M("coordinator", "done"), M("anaesthesia-eval", "done"), M("admission-booking", "done"),
                M("or", "done"), M("ward-handover", "pending")),
            // Claim rejected: held at the coordinator.
            Row("coordinator", "requested", M("admission-request", "done"), M("coordinator", "pending", "Rejected by the insurer"), M("anaesthesia-eval", "missing")),
            // Unfit: held at the anaesthesia evaluation, claim approved.
            Row("anaesthesia-eval", "cash", M("admission-request", "done"), M("coordinator", "done"), M("anaesthesia-eval", "pending", "Unfit for surgery: no")),
        };
        var m = PatientListService.Milestones(rows.Append(
            // Operated with its times out of order: a warning on a done step holds nobody up.
            Row(null, "cash", M("admission-request", "done"), M("or", "done", "Anaesthesia start is before room time in"))).ToArray(), Now);
        Assert.Equal(0, m.Single(x => x.Id == "operated").Held);
        Assert.Equal(["planned", "requested", "claim", "anaesthesia", "admitted", "ot-reserved", "operated", "on-ward"], m.Select(x => x.Id));
        Assert.True(m.Count <= 8);
        Assert.All(m, x => Assert.Equal(4, x.Total));
        var claims = m.Single(x => x.Id == "claim");
        Assert.Equal("Claims", claims.Label);
        Assert.Equal((4, 0, 1), (claims.Reached, claims.Waiting, claims.Held)); // everyone; the rejected claim holds one up
        Assert.Equal(["cash 2", "requested 1", "approved 1", "not-requested 0"], claims.Phases!.Select(p => $"{p.Id} {p.Count}"));
        var fit = m.Single(x => x.Id == "anaesthesia");
        Assert.Equal((1, 1, 1), (fit.Reached, fit.Waiting, fit.Held));
        Assert.Equal((2, 0), (m.Single(x => x.Id == "operated").Reached, m.Single(x => x.Id == "operated").Waiting));
        Assert.Equal((0, 1), (m.Single(x => x.Id == "on-ward").Reached, m.Single(x => x.Id == "on-ward").Waiting));
        Assert.Equal(4, m.Single(x => x.Id == "planned").Reached);
    }

    [Fact]
    public async Task Open_first_carries_the_milestones_of_every_patient_not_just_the_page()
    {
        var f = new Fake();
        for (var i = 1; i <= 3; i++)
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(-i), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-10) });
        var list = await Service(f).BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), "all", null, null, null, null,
            1, 2, Now, CancellationToken.None, openFirst: true);
        Assert.Equal(3, list.Milestones!.Single(x => x.Id == "planned").Reached);
        Assert.Null((await Build(f)).Milestones); // the Patients page does not ask for them
    }

    [Fact]
    public void Phase_says_where_the_surgery_stands()
    {
        static StageMarker M(string id, string status) => new(id, id, status, null, null, null);
        static PatientRow Row(DateTime? orDate, params StageMarker[] stages) => new(1, 1, 0, 1, null, null, null, null, null, null, orDate, null, null, false,
            stages, null, null, null, false, null);
        var today = Now.Date;
        Assert.Equal("completed", PatientListService.Phase(Row(today.AddDays(-3), M("or", "done"), M("ward-handover", "done")), Now));
        Assert.Equal("ongoing", PatientListService.Phase(Row(today.AddDays(-3), M("or", "done"), M("ward-handover", "pending")), Now));
        Assert.Equal("ongoing", PatientListService.Phase(Row(today, M("or", "pending"), M("ward-handover", "missing")), Now)); // in surgery
        Assert.Equal("overdue", PatientListService.Phase(Row(today.AddDays(-1), M("or", "missing")), Now));
        Assert.Equal("upcoming", PatientListService.Phase(Row(today, M("or", "missing")), Now));          // later today
        Assert.Equal("upcoming", PatientListService.Phase(Row(today.AddDays(5), M("or", "missing")), Now));
    }

    [Fact]
    public async Task Planned_splits_into_phases_and_the_list_filters_by_one()
    {
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 1, AdmissionRequestNo = 11, PatientType = 1, PatientId = 1, OperationDate = Now.Date.AddDays(-2), TimeStart = "09:00" });
        f.Rows.Add(new PatientListRow { ReservationId = 2, AdmissionRequestNo = 12, PatientType = 1, PatientId = 2, OperationDate = Now.Date.AddDays(3), TimeStart = "09:00" });
        f.Rows.Add(new PatientListRow { ReservationId = 3, AdmissionRequestNo = 13, PatientType = 1, PatientId = 3, OperationDate = Now.Date.AddDays(-1),
            TimeStart = "09:00", ActualStart = "09:10", ActualEnd = "10:30" });
        var from = new DateOnly(2026, 11, 7);
        var to = new DateOnly(2026, 12, 20);
        var all = await Service(f).BuildAsync(Doctor, from, to, "all", null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true);
        var phases = all.Milestones!.Single(m => m.Id == "planned").Phases!.ToDictionary(p => p.Id, p => p.Count);
        Assert.Equal(1, phases["upcoming"]);
        Assert.Equal(1, phases["overdue"]);
        Assert.Equal(1, phases["ongoing"]);
        Assert.Equal(0, phases["completed"]);
        var overdue = await Service(f).BuildAsync(Doctor, from, to, "all", null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true, phase: "overdue");
        Assert.Equal([1], overdue.Patients.Select(p => p.ReservationId));
        Assert.Equal(3, overdue.Milestones!.Single(m => m.Id == "planned").Reached); // the tiles still count everyone
    }

    [Fact]
    public async Task Cancelled_surgeries_are_a_part_of_Planned_outside_its_number_and_out_of_every_other_list()
    {
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 1, AdmissionRequestNo = 11, PatientType = 1, PatientId = 1, OperationDate = Now.Date.AddDays(2), TimeStart = "09:00" });
        f.Rows.Add(new PatientListRow { ReservationId = 2, AdmissionRequestNo = 12, PatientType = 1, PatientId = 2, OperationDate = Now.Date.AddDays(3), TimeStart = "09:00", Cancelled = true });
        var from = new DateOnly(2026, 11, 7);
        var to = new DateOnly(2026, 12, 20);
        var all = await Service(f).BuildAsync(Doctor, from, to, "all", null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true);
        var planned = all.Milestones!.Single(m => m.Id == "planned");
        Assert.Equal(1, planned.Reached);
        Assert.Equal(1, planned.Phases!.Single(p => p.Id == "cancelled").Count);
        Assert.Equal([1], all.Patients.Select(p => p.ReservationId));
        Assert.All(all.Milestones!.Where(m => m.Id != "planned"), m => Assert.Equal(1, m.Total));

        var cancelled = await Service(f).BuildAsync(Doctor, from, to, "all", null, null, null, null, 1, 10, Now, CancellationToken.None,
            openFirst: true, part: "planned:cancelled");
        Assert.Equal([2], cancelled.Patients.Select(p => p.ReservationId));
        Assert.True(cancelled.Patients[0].Cancelled);

        var patientsPage = await Service(f).BuildAsync(Doctor, from, to, "all", null, null, null, null, 1, 10, Now, CancellationToken.None);
        Assert.Equal([1], patientsPage.Patients.Select(p => p.ReservationId)); // the Patients page leaves them out
    }

    [Fact]
    public async Task Tile_clicks_and_pages_reuse_the_built_list_for_a_while()
    {
        var f = new Fake();
        for (var i = 1; i <= 3; i++)
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(-i), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-10) });
        var svc = Service(f);
        var from = new DateOnly(2026, 11, 7);
        var to = new DateOnly(2026, 12, 6);
        Task<PatientListDto> Ask(string? stage = null, string? phase = null, int page = 1) =>
            svc.BuildAsync(Doctor, from, to, "all", stage, null, null, null, page, 2, Now, CancellationToken.None, openFirst: true, phase: phase);
        var first = await Ask();
        await Ask(stage: "ward-handover");
        await Ask(phase: "overdue");
        var second = await Ask(page: 2);
        Assert.Equal(1, f.ListReads); // HIS read once; the rest from the kept list
        Assert.Equal(first.Total, second.Total);
        Assert.Equal([1], second.Patients.Select(p => p.ReservationId));
        // Another period is another list.
        await svc.BuildAsync(Doctor, from.AddDays(1), to, "all", null, null, null, null, 1, 2, Now, CancellationToken.None, openFirst: true);
        Assert.Equal(2, f.ListReads);
    }

    [Fact]
    public async Task A_tile_click_lists_exactly_the_patients_the_tile_counts()
    {
        var op = Now.Date.AddDays(-2);
        var f = new Fake();
        // Operated and back on the ward.
        f.Rows.Add(new PatientListRow { ReservationId = 1, AdmissionRequestNo = 11, AdmissionNo = 21, PatientType = 1, PatientId = 1,
            OperationDate = op, TimeStart = "08:00", ActualStart = "08:05", ActualEnd = "09:00", RequestDate = op.AddDays(-5),
            ConfirmedOn = op.AddDays(-3), AdmissionDate = op.AddDays(-1) });
        f.Details.Add(new PatientDetailRow { ReservationId = 1, TransferredTo = "Ward", HasRecovery = true, RecoveryScore = 10,
            RecoveryOn = op.AddHours(11), OpReportOn = op.AddHours(10) });
        // Operated, not yet on the ward.
        f.Rows.Add(new PatientListRow { ReservationId = 2, AdmissionRequestNo = 12, AdmissionNo = 22, PatientType = 1, PatientId = 2,
            OperationDate = op, TimeStart = "10:00", ActualStart = "10:05", ActualEnd = "11:00", RequestDate = op.AddDays(-5),
            ConfirmedOn = op.AddDays(-3), AdmissionDate = op.AddDays(-1) });
        // Coming, not admitted.
        f.Rows.Add(new PatientListRow { ReservationId = 3, AdmissionRequestNo = 13, PatientType = 1, PatientId = 3,
            OperationDate = Now.Date.AddDays(3), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-4) });
        var svc = Service(f);
        Task<PatientListDto> Ask(string? milestone) => svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 20), "all",
            null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true, milestone: milestone);
        var all = await Ask(null);
        foreach (var m in all.Milestones!)
        {
            var listed = await Ask(m.Id);
            Assert.True(m.Reached == listed.Total, $"{m.Label}: tile {m.Reached}, list {listed.Total}");
        }
        Assert.Equal([1, 2], (await Ask("operated")).Patients.Select(p => p.ReservationId).Order());
        Assert.Equal([1], (await Ask("on-ward")).Patients.Select(p => p.ReservationId));
    }

    [Fact]
    public void Claim_state_splits_cash_requested_approved_and_not_requested()
    {
        Assert.Equal("cash", PatientListService.ClaimState(insured: false, null));
        Assert.Equal("not-requested", PatientListService.ClaimState(insured: true, null));
        Assert.Equal("not-requested", PatientListService.ClaimState(true, ApprovalKind.Cancelled));
        Assert.Equal("approved", PatientListService.ClaimState(true, ApprovalKind.Approved));
        Assert.Equal("approved", PatientListService.ClaimState(true, ApprovalKind.Partial));
        Assert.Equal("requested", PatientListService.ClaimState(true, ApprovalKind.Pending));
        Assert.Equal("requested", PatientListService.ClaimState(true, ApprovalKind.InfoRequested));
        Assert.Equal("requested", PatientListService.ClaimState(true, ApprovalKind.Rejected));
    }

    [Fact]
    public async Task A_claims_part_lists_just_those_patients()
    {
        var f = new Fake();
        for (var i = 1; i <= 3; i++)
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(i), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-5) });
        f.Details.Add(new PatientDetailRow { ReservationId = 2, CompanyId = 301 });                       // insured, nothing sent
        f.Details.Add(new PatientDetailRow { ReservationId = 3, CompanyId = 301, ApprovalStatus = 9, ApprovalLabel = "Approved" });
        Task<PatientListDto> Ask(string? claim) => Service(f).BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 20), "all",
            null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true, claim: claim);
        var parts = (await Ask(null)).Milestones!.Single(m => m.Id == "claim").Phases!.ToDictionary(p => p.Id, p => p.Count);
        Assert.Equal((1, 0, 1, 1), (parts["cash"], parts["requested"], parts["approved"], parts["not-requested"]));
        Assert.Equal([1], (await Ask("cash")).Patients.Select(p => p.ReservationId));
        Assert.Equal([2], (await Ask("not-requested")).Patients.Select(p => p.ReservationId));
        Assert.Equal([3], (await Ask("approved")).Patients.Select(p => p.ReservationId));
    }

    [Fact]
    public async Task Every_tile_has_parts_that_add_up_and_list_their_patients()
    {
        var op = Now.Date.AddDays(-2);
        var f = new Fake();
        // Operated and back on the ward.
        f.Rows.Add(new PatientListRow { ReservationId = 1, AdmissionRequestNo = 11, AdmissionNo = 21, PatientType = 1, PatientId = 1,
            OperationDate = op, TimeStart = "08:00", ActualStart = "08:05", ActualEnd = "09:00", RequestDate = op.AddDays(-5),
            ConfirmedOn = op.AddDays(-3), AdmissionDate = op.AddDays(-1), EvalResultCode = 1, EvalResult = "Fit", HasEvalForm = true });
        f.Details.Add(new PatientDetailRow { ReservationId = 1, TransferredTo = "Ward", HasRecovery = true, RecoveryScore = 10,
            RecoveryOn = op.AddHours(11), OpReportOn = op.AddHours(10) });
        // In theatre now.
        f.Rows.Add(new PatientListRow { ReservationId = 2, AdmissionRequestNo = 12, AdmissionNo = 22, PatientType = 1, PatientId = 2,
            OperationDate = Now.Date, TimeStart = "11:00", ActualStart = "11:10", RequestDate = op.AddDays(-5), ConfirmedOn = op,
            AdmissionDate = op });
        // Coming, unfit, not admitted.
        f.Rows.Add(new PatientListRow { ReservationId = 3, AdmissionRequestNo = 13, PatientType = 1, PatientId = 3,
            OperationDate = Now.Date.AddDays(3), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-4),
            EvalResultCode = 3, EvalResult = "Not fit, deferred", HasEvalForm = true });
        var svc = Service(f);
        Task<PatientListDto> Ask(string? part) => svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 20), "all",
            null, null, null, null, 1, 10, Now, CancellationToken.None, openFirst: true, part: part);
        var all = await Ask(null);
        Assert.All(all.Milestones!, m => Assert.NotNull(m.Phases)); // every tile has parts
        foreach (var m in all.Milestones!)
        {
            Assert.True(m.Total == m.Phases!.Sum(p => p.Count), $"{m.Label}: parts add to {m.Phases!.Sum(p => p.Count)}, not {m.Total}");
            foreach (var ph in m.Phases!)
                Assert.True(ph.Count == (await Ask($"{m.Id}:{ph.Id}")).Total, $"{m.Label} / {ph.Label}: part {ph.Count}, list differs");
        }
        var operated = all.Milestones!.Single(m => m.Id == "operated").Phases!.ToDictionary(p => p.Id, p => p.Count);
        Assert.Equal((1, 1, 1), (operated["done"], operated["pending"], operated["missing"]));
        Assert.Equal(1, all.Milestones!.Single(m => m.Id == "anaesthesia").Phases!.Single(p => p.Id == "held").Count); // unfit
        Assert.Equal([2], (await Ask("operated:pending")).Patients.Select(p => p.ReservationId));
    }

    [Fact]
    public async Task The_dashboard_builds_every_row_light_and_only_the_page_in_full()
    {
        var f = new Fake();
        for (var i = 1; i <= 5; i++)
        {
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(i), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-5) });
            f.Details.Add(new PatientDetailRow { ReservationId = i, PatientName = $"Patient {i}" });
        }
        var svc = Service(f);
        Task<PatientListDto> Ask(int pageSize) => svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 20), "all",
            null, null, null, null, 1, pageSize, Now, CancellationToken.None, openFirst: true);

        var tiles = await Ask(0); // the tiles first: every row light, no page
        Assert.Empty(tiles.Patients);
        Assert.Equal(5, tiles.Total);
        Assert.Equal(5, tiles.Milestones!.Single(m => m.Id == "planned").Reached);
        Assert.Equal([(5, true)], f.DetailReads);

        var list = await Ask(2); // then the list: the kept light rows, the page's 2 in full
        Assert.Equal([(5, true), (2, false)], f.DetailReads);
        Assert.Equal(["Patient 1", "Patient 2"], list.Patients.Select(p => p.PatientName));
    }

    private static Fake Patients(int n)
    {
        var f = new Fake();
        for (var i = 1; i <= n; i++)
        {
            f.Rows.Add(new PatientListRow { ReservationId = i, AdmissionRequestNo = 10 + i, PatientType = 1, PatientId = i,
                OperationDate = Now.Date.AddDays(i % 5), TimeStart = "09:00", RequestDate = Now.Date.AddDays(-5) });
            f.Details.Add(new PatientDetailRow { ReservationId = i, PatientName = $"Patient {i}" });
        }
        return f;
    }

    private static Task<PatientListDto> Dashboard(PatientListService svc, int pageSize, bool quick = false, bool counts = false) =>
        svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 20), "all", null, null, null, null, 1, pageSize, Now,
            CancellationToken.None, openFirst: !counts, quick: quick, countsOnly: counts);

    [Fact]
    public async Task Every_patients_details_are_read_in_one_read_or_in_batches_when_set()
    {
        var f = Patients(12);
        var tiles = await Dashboard(Service(f), 0);
        Assert.Equal(12, tiles.Milestones!.Single(m => m.Id == "planned").Reached);
        Assert.Equal([(12, true)], f.DetailReads); // one read: it joins each HIS table once, whatever the number of patients

        var g = Patients(12);
        var small = new PatientListService(g, Options.Create(new PatientListOptions { DetailsBatchSize = 5 }), Options.Create(new JourneyOptions()),
            Options.Create(new PlanningOptions()), new MemoryCache(new MemoryCacheOptions()));
        await Dashboard(small, 0);
        Assert.Equal([5, 5, 2], g.DetailReads.Select(r => r.Count).Order().Reverse()); // batches, if a hospital sets them
    }

    [Fact]
    public async Task The_quick_list_comes_in_surgery_order_until_the_tiles_are_built_then_open_first()
    {
        var f = Patients(7);
        var svc = Service(f);
        var first = await Dashboard(svc, 2, quick: true);
        Assert.Equal(PatientListService.DateOrder, first.Order);
        Assert.Equal(7, first.Total);
        Assert.Equal([(2, false)], f.DetailReads); // the page's rows only: it does not wait for every patient's steps
        Assert.Null(first.Milestones);

        await Dashboard(svc, 0); // the tiles build every row
        var after = await Dashboard(svc, 2, quick: true);
        Assert.Equal(PatientListService.OpenFirstOrder, after.Order);
        Assert.NotNull(after.Milestones);
        Assert.Equal(1, f.ListReads); // the list query read once for all three
    }

    [Fact]
    public async Task The_counts_need_the_list_query_only()
    {
        var f = Patients(4);
        f.Rows.Add(new PatientListRow { ReservationId = 9, AdmissionRequestNo = 19, PatientType = 1, PatientId = 9, OperationDate = Now.Date,
            TimeStart = "09:00", RequestDate = Now.Date.AddDays(-5), Cancelled = true });
        var counts = await Dashboard(Service(f), 0, counts: true);
        Assert.Equal((4, 1), (counts.Total, counts.Cancelled));
        Assert.Empty(counts.Patients);
        Assert.Empty(f.DetailReads);
    }

    [Fact]
    public async Task Requests_asking_at_once_share_one_read_of_the_list_and_of_every_row()
    {
        var f = Patients(3);
        f.ListDelay = TimeSpan.FromMilliseconds(100);
        var svc = Service(f);
        await Task.WhenAll(Dashboard(svc, 0, counts: true), Dashboard(svc, 0), Dashboard(svc, 0), Dashboard(svc, 2));
        Assert.Equal(1, f.ListReads);
        Assert.Equal(1, f.DetailReads.Count(r => r.Light)); // every row built once, for the tiles and the list together
    }

    [Fact]
    public async Task A_failed_read_is_not_kept()
    {
        var f = Patients(2);
        f.FailNextList = true;
        var svc = Service(f);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dashboard(svc, 0));
        var tiles = await Dashboard(svc, 0); // read again, not the failure
        Assert.Equal(2, tiles.Total);
        Assert.Equal(2, f.ListReads);
    }
}
