using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api;
using OrTracker.Api.Er;
using OrTracker.Api.His;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>The ER module: how a visit's times are read, what the patient waits for, whose patient it is, and the KPIs.</summary>
public sealed class ErTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0);
    private static readonly ErOptions Options_ = new();

    private static ErVisitRow Row(int no = 1, DateTime? created = null, string? arrival = null, int status = 2, DateTime? ended = null, DateTime? triage = null, int? level = null,
        DateTime? seen = null, DateTime? signIn = null, DateTime? request = null, int? admission = null, DateTime? admitted = null, DateTime? wardDate = null, string? wardTime = null,
        DateTime? or = null, int? company = null, int? approval = null, string? disposition = null, int patient = 500, int doctor = 1, int? consultant = null, int? clinic = 101) => new()
    {
        AssessmentNo = no, PatientType = 1, PatientId = patient, Status = status, CreatedOn = created ?? Now.AddHours(-3), ArrivalTime = arrival, EndedOn = ended, TriageOn = triage, TriageLevel = level,
        EpisodeOn = seen, SignInOn = signIn, RequestOn = request, RequestNo = request is null ? null : 9, AdmissionNo = admission, AdmittedOn = admitted, WardDate = wardDate, WardTime = wardTime,
        OrArrivedOn = or, ReservationId = or is null ? null : 77, SurgeonId = or is null ? null : 8, CompanyId = company, HasApproval = approval is not null, ApprovalStatus = approval, Disposition = disposition, DoctorId = doctor, ConsultantId = consultant, ClinicId = clinic, Clinic = "Surgery",
    };

    private static ErFlow Flow(ErVisitRow r, ErConsultRow[]? consults = null, ErTestsRow? tests = null) => new(r, consults ?? [], tests, Options_, new PlanningOptions(), Now);
    private static string Status(ErFlow f, string step) => f.Steps().Single(s => s.Id == step).Status;

    [Theory]
    [InlineData("08:30", 10, 8, 30)]   // the same day
    [InlineData("23:50", 9, 23, 50)]   // entered after midnight: the day before
    [InlineData("14:00", 10, 9, 0)]    // 19 hours before the entry: not believable, the entry itself
    [InlineData("", 10, 9, 0)]
    [InlineData("25:99", 10, 9, 0)]
    public void The_arrival_is_the_text_time_on_the_right_day(string text, int day, int hour, int minute)
    {
        var created = day == 9 ? new DateTime(2026, 12, 10, 0, 10, 0) : new DateTime(2026, 12, 10, 9, 0, 0);
        Assert.Equal(new DateTime(2026, 12, day, hour, minute, 0), ErFlow.Arrival(created, text));
    }

    [Fact]
    public void The_wait_follows_the_patient_through_the_ER()
    {
        var at = Now.AddHours(-3);
        Assert.Equal("triage", Flow(Row()).Wait()!.Id);
        var doctor = Flow(Row(triage: at.AddMinutes(5), level: 3)).Wait()!;
        Assert.Equal(("doctor", 180, 30, "red"), (doctor.Id, doctor.Minutes, doctor.TargetMinutes!.Value, doctor.Tone));
        var seen = Row(triage: at.AddMinutes(5), level: 3, seen: at.AddMinutes(20));
        Assert.Equal("decision", Flow(seen).Wait()!.Id);
        Assert.Equal("tests", Flow(seen, tests: new() { Labs = 3, LabsDone = 1, OrderedOn = at.AddMinutes(30) }).Wait()!.Id);
        var consult = Flow(seen, [new() { Status = 1, AskedOn = Now.AddMinutes(-50), DoctorId = 4 }], new() { Labs = 3, OrderedOn = at.AddMinutes(30) }).Wait()!;
        Assert.Equal(("consult", 50, "amber"), (consult.Id, consult.Minutes, consult.Tone));
    }

    [Theory]
    [InlineData(null, null, null, "Bed")]                  // no insurer to wait for
    [InlineData(301, 67, null, "Insurance approval")]
    [InlineData(301, 9, null, "Bed")]
    [InlineData(301, 67, 950, "Move to ward")]             // a bed given: the insurer no longer holds the patient
    public void A_boarding_patient_waits_for_the_next_thing_missing(int? company, int? approval, int? admission, string label)
    {
        var w = Flow(Row(level: 2, seen: Now.AddHours(-2), request: Now.AddHours(-1), company: company, approval: approval, admission: admission, admitted: admission is null ? null : Now.AddMinutes(-5))).Wait()!;
        Assert.Equal(("boarding", label, 60, "ok"), (w.Id, w.Label, w.Minutes, w.Tone));
    }

    [Fact]
    public void The_last_step_is_named_by_where_the_patient_went()
    {
        var admitted = Now.AddHours(-1);
        string Last(ErVisitRow r) => Flow(r).Steps()[^1].Label;
        Assert.Equal("Left ER", Last(Row(request: admitted, admission: 5, admitted: admitted)));
        Assert.Equal("Arrived on ward", Last(Row(request: admitted, admission: 5, admitted: admitted, wardDate: Now.Date, wardTime: "11:30")));
        Assert.Equal("OR ADT", Last(Row(request: admitted, admission: 5, admitted: admitted, or: Now.AddMinutes(-20))));
        // Still in the ER with a surgery booked: on the way to the OR, with what HIS says of the surgery.
        var booked = Flow(new ErVisitRow { AssessmentNo = 1, Status = 2, CreatedOn = Now.AddHours(-3), RequestOn = admitted, AdmissionNo = 5, AdmittedOn = admitted, ReservationId = 77, Surgeon = "Dr. S",
            Theatre = "OR 2", OperationDate = Now.Date, OperationTime = "14:30", Procedures = "0301 - Appendectomy\n0302 - Wash-out" }).Steps()[^1];
        Assert.Equal(("OR ADT", "now", "Dr. S", "Appendectomy, Wash-out · OR 2 · planned 10 Dec 14:30"), (booked.Label, booked.Status, booked.Who, booked.Detail));
        Assert.Equal("Left ER", Last(Row(status: 6, ended: Now, seen: admitted)));
        // Surgery well after the ward (more than OrHandoverMinutes): the ER journey ended on the ward.
        var ward = Flow(Row(request: admitted, admission: 5, admitted: admitted, wardDate: Now.Date, wardTime: "10:30", or: Now.AddMinutes(-10)));
        Assert.Equal(("ward", new DateTime(2026, 12, 10, 10, 30, 0)), (ward.Outcome, ward.LeftOn));
        Assert.False(ward.Open); // HIS may still have the visit open: the patient has left all the same
        // Closed with neither time: the closing time, and said so.
        var closed = Flow(Row(status: 6, ended: Now.AddMinutes(-5), request: admitted, admission: 5));
        Assert.Equal(("admitted", "Left ER"), (closed.Outcome, closed.Steps()[^1].Label));
        Assert.Contains("no arrival on a ward", closed.Steps()[^1].Detail);
    }

    [Fact]
    public void What_HIS_lacks_is_missing_and_never_made_up()
    {
        var f = Flow(Row(status: 6, ended: Now.AddHours(-1), seen: Now.AddHours(-2), disposition: "Discharged home"));
        Assert.Equal("missing", Status(f, "triage"));
        Assert.Equal("none", Status(f, "tests"));
        Assert.Equal("discharged", f.Outcome);
        Assert.Equal("unseen", Flow(Row(status: 6, ended: Now)).Outcome);
        // A time from before the arrival belongs to another visit.
        Assert.Null(Flow(Row(seen: Now.AddDays(-2))).SeenOn);
        Assert.Null(Flow(Row(level: 7)).Level);
    }

    [Fact]
    public void An_approved_request_has_its_step_done_and_a_waiting_one_is_now()
    {
        ErFlow A(int status) => Flow(Row(seen: Now.AddHours(-2), request: Now.AddHours(-1), company: 301, approval: status));
        Assert.Equal(("done", "now"), (Status(A(9), "approval"), Status(A(9), "bed")));
        Assert.Equal(("now", "pending"), (Status(A(67), "approval"), Status(A(67), "bed")));
    }

    [Fact]
    public void A_visit_that_cannot_be_read_is_named()
    {
        var e = Assert.Throws<InvalidOperationException>(() => ErFlow.Read(Row(no: 4711, seen: Now), null!, null, Options_, new PlanningOptions(), Now));
        Assert.Contains("4711", e.Message);
        Assert.NotNull(e.InnerException);
    }

    [Fact]
    public void A_doctor_has_the_visits_HIS_gives_them()
    {
        var f = Flow(Row(doctor: 1, consultant: 2), [new() { DoctorId = 4, Status = 1 }, new() { DoctorId = 5, Status = 3 }]);
        Assert.True(f.IsOf(1, []) && f.IsOf(2, []) && f.IsOf(3, [3]) && f.IsOf(4, []));
        Assert.False(f.IsOf(5, []) || f.IsOf(6, [])); // a refused referral, and a stranger
    }

    private sealed class Fake : IErQueries
    {
        public List<ErVisitRow> Visits { get; } = [];
        public List<ErConsultRow> Consults { get; } = [];
        public List<ErReturnRow> Later { get; } = [];
        public List<int> Blocked { get; } = [];
        public Task<IReadOnlyList<ErVisitRow>> VisitsAsync(ErScope s, bool names, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ErVisitRow>>(Visits.Where(v => (s.AssessmentNo is null || v.AssessmentNo == s.AssessmentNo) && (s.AssessmentNos is null || s.AssessmentNos.Contains(v.AssessmentNo))).ToList());
        public Task<IReadOnlyList<ErConsultRow>> ConsultsAsync(ErScope s, CancellationToken ct) => Task.FromResult<IReadOnlyList<ErConsultRow>>(Consults);
        public Task<IReadOnlyList<ErTestsRow>> TestsAsync(ErScope s, CancellationToken ct) => Task.FromResult<IReadOnlyList<ErTestsRow>>([]);
        public Task<IReadOnlyList<ErAssignRow>> AssignedAsync(ErScope s, CancellationToken ct) => Task.FromResult<IReadOnlyList<ErAssignRow>>([]);
        public Task<IReadOnlyList<ErReturnRow>> ArrivalsAsync(DateTime from, DateTime to, CancellationToken ct) => Task.FromResult<IReadOnlyList<ErReturnRow>>(Later);
        public Task<IReadOnlyList<ErDoctorNameRow>> DoctorNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ErDoctorNameRow>>(ids.Select(i => new ErDoctorNameRow { DoctorId = i, Name = $"Dr. {i}" }).ToList());
        public Task<IReadOnlyList<int>> BlockedPatientsAsync(int doctorId, CancellationToken ct) => Task.FromResult<IReadOnlyList<int>>(Blocked);
    }

    private static ErService Service(Fake f) => new(f, Options.Create(Options_), Options.Create(new PlanningOptions()), new MemoryCache(new MemoryCacheOptions()));

    [Fact]
    public async Task A_doctor_sees_their_patients_and_only_a_count_of_the_unseen()
    {
        var now = DateTime.Now;
        var f = new Fake { Visits = { Row(1, now.AddHours(-1), level: 3, patient: 1, doctor: 1), Row(2, now.AddMinutes(-20), level: 5, patient: 2, doctor: 2), Row(3, now.AddHours(-1), seen: now.AddMinutes(-50), patient: 3, doctor: 1) }, Blocked = { 3 } };
        var mine = await Service(f).BoardAsync(1, false, default);
        Assert.Equal([1], mine.Patients.Select(p => p.AssessmentNo));
        Assert.Equal((2, 1), (mine.Unseen.Count, mine.Unseen.OverTarget));
        Assert.Equal(3, (await Service(f).BoardAsync(null, true, default)).Patients.Count);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppError>(() => Service(f).JourneyAsync(2, 1, false, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppError>(() => Service(f).JourneyAsync(3, 1, false, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppError>(() => Service(f).JourneyAsync(99, null, true, default))).Status);
    }

    [Fact]
    public async Task A_doctors_period_has_their_finished_patients_too()
    {
        var day = DateTime.Today.AddDays(-3).AddHours(9);
        var f = new Fake { Visits =
        {
            Row(1, day, status: 6, ended: day.AddHours(2), seen: day.AddMinutes(20), disposition: "Home", level: 3, patient: 1),
            Row(2, day.AddHours(1), status: 6, ended: day.AddHours(3), level: 5, patient: 2),                                       // left unseen
            Row(3, day.AddHours(2), seen: day.AddHours(3), request: day.AddHours(4), admission: 4, admitted: day.AddHours(5), or: day.AddHours(6), patient: 3),
            Row(4, DateTime.Now.AddMinutes(-1), patient: 4),                                                                          // in the ER now
            Row(5, day, doctor: 2, patient: 5),                                                                                       // another doctor's
            Row(6, day, patient: 6),                                                                                                  // blocked
            Row(7, day.AddDays(-9), patient: 7),                                                                                      // before the period
        }, Blocked = { 6 } };
        var today = DateOnly.FromDateTime(DateTime.Now);
        Task<ErPeriodPatients> Ask(string step, int? level = null, int page = 1) => Service(f).PatientsAsync(1, today.AddDays(-6), today, step, level, page, false, default);
        var all = await Ask("arrived", page: 99); // past the last page: the last page
        Assert.Equal([4, 3, 2, 1], all.Patients.Select(p => p.AssessmentNo));
        Assert.Equal(new ErPeriodCounts(4, 1, 2, 1, 0, 1, 1, 1, 1), all.Counts);
        Assert.Equal((1, 4), (all.Page, all.Total));
        Assert.Equal([3], (await Ask("or")).Patients.Select(p => p.AssessmentNo));
        Assert.Equal([2], (await Ask("unseen")).Patients.Select(p => p.AssessmentNo));
        Assert.Equal(1, (await Ask("arrived", level: 3)).Counts.Arrived);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppError>(() => Ask("x"))).Status);
    }

    [Fact]
    public async Task The_departments_period_has_every_doctors_patients()
    {
        var day = DateTime.Today.AddDays(-3).AddHours(9);
        var f = new Fake();
        for (var i = 1; i <= 30; i++) f.Visits.Add(Row(i, day.AddMinutes(i), status: 6, ended: day.AddHours(3), seen: day.AddHours(1), disposition: "Home", patient: i, doctor: i <= 28 ? 1 : 2));
        f.Visits.Add(Row(31, day.AddDays(-9), patient: 31)); // before the period
        var today = DateOnly.FromDateTime(DateTime.Now);
        var service = Service(f);
        Task<ErPeriodPatients> Ask(int? doctor = null, int page = 1, string step = "arrived") => service.DepartmentPatientsAsync(today.AddDays(-6), today, step, null, doctor, page, true, default);
        var first = await Ask();
        Assert.Equal((30, 30, 25), (first.Counts.Arrived, first.Total, first.Patients.Count));
        Assert.Equal(Enumerable.Range(6, 25).Reverse(), first.Patients.Select(p => p.AssessmentNo)); // latest arrival first
        Assert.Equal([5, 4, 3, 2, 1], (await Ask(page: 2)).Patients.Select(p => p.AssessmentNo));
        var one = await Ask(doctor: 2);
        Assert.Equal([30, 29], one.Patients.Select(p => p.AssessmentNo));
        Assert.Equal([1, 2], one.Doctors!.Select(x => x.DoctorId).Order()); // the others can still be picked
        Assert.Empty((await Ask(step: "admitted")).Patients);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppError>(() => Ask(step: "x"))).Status);
    }

    [Fact]
    public void The_OR_arrival_is_found_however_HIS_records_it()
    {
        ErVisitRow Tied(DateTime? arrived = null, DateTime? roomIn = null, string? start = null, DateTime? ward = null, DateTime? ended = null) => new()
        {
            AssessmentNo = 1, PatientType = 1, PatientId = 5, DoctorId = 1, Status = 6, CreatedOn = Now.AddHours(-6), EndedOn = ended ?? Now.AddHours(-2), RequestNo = 9, RequestOn = Now.AddHours(-4), AdmissionNo = 4,
            ReservationId = 77, SurgeonId = 8, OperationDate = Now.Date, OrArrivedOn = arrived, OrRoomInOn = roomIn, OrStart = start, WardDate = ward?.Date, WardTime = ward?.ToString("HH:mm"),
        };
        var at = Now.AddHours(-2);
        Assert.Equal(("or", at), (Flow(Tied(arrived: at)).Outcome, Flow(Tied(arrived: at)).LeftOn));
        Assert.Equal(("or", at), (Flow(Tied(roomIn: at)).Outcome, Flow(Tied(roomIn: at)).LeftOn));
        Assert.Equal("or", Flow(Tied(start: at.ToString("HH:mm"))).Outcome);
        // A handover received on the way to the OR, and one on a ward hours before it.
        Assert.Equal(("or", at.AddMinutes(-5)), (Flow(Tied(arrived: at, ward: at.AddMinutes(-5))).Outcome, Flow(Tied(arrived: at, ward: at.AddMinutes(-5))).LeftOn));
        Assert.Equal("ward", Flow(Tied(arrived: at, ward: at.AddMinutes(-90))).Outcome);
        Assert.Contains("OR ADT", Flow(Tied(arrived: at, ward: at.AddMinutes(-90))).Steps()[^1].Detail);
        // Nobody entered an arrival, and a surgery long after the visit: not from the ER to the OR.
        Assert.Equal("admitted", Flow(Tied()).Outcome);
        Assert.Equal("admitted", Flow(Tied(arrived: at, ended: at.AddHours(-30)) ).Outcome);
    }

    [Fact]
    public async Task The_OR_journey_is_linked_for_admins_and_the_surgeon_only()
    {
        var now = DateTime.Now;
        var f = new Fake { Visits = { Row(1, now.AddHours(-3), seen: now.AddHours(-2), request: now.AddHours(-1), admission: 4, or: now.AddMinutes(-10), doctor: 1, consultant: 8) } };
        Assert.Equal(new OrJourneyLink(77, 8, null), (await Service(f).JourneyAsync(1, null, true, default)).Patient.OrJourney);
        Assert.Equal(new OrJourneyLink(77, 8, null), (await Service(f).JourneyAsync(1, 8, true, default)).Patient.OrJourney);
        Assert.Null((await Service(f).JourneyAsync(1, 1, true, default)).Patient.OrJourney);
        Assert.Null((await Service(f).JourneyAsync(1, 8, false, default)).Patient.OrJourney); // no OR pages
    }

    [Fact]
    public async Task The_doctor_summary_counts_each_visit_once_and_adds_up()
    {
        var now = DateTime.Now;
        var f = new Fake { Visits =
        {
            Row(1, now.AddHours(-1), doctor: 1, consultant: 2), Row(2, now.AddHours(-5), status: 6, ended: now.AddHours(-1), seen: now.AddHours(-4), doctor: 1),
            Row(3, now.AddHours(-2), doctor: 2), Row(4, now.AddHours(-100), doctor: 2), // never closed in HIS
        } };
        var s = new ErKpiService(f, Options.Create(Options_), Options.Create(new PlanningOptions()), new MemoryCache(new MemoryCacheOptions()));
        var today = DateOnly.FromDateTime(now);
        var d = await s.DoctorsAsync(today.AddDays(-7), today, default);
        Assert.Equal([(1, "Dr. 1", 1, 2), (2, "Dr. 2", 1, 2)], d.Doctors.OrderBy(x => x.DoctorId).Select(x => (x.DoctorId, x.Doctor!, x.InEr, x.Kpis[0].Count)));
        Assert.Equal((2, 4), (d.All.InEr, d.All.Kpis[0].Count));
    }

    [Fact]
    public async Task The_KPIs_count_what_they_say()
    {
        var day = new DateTime(2026, 12, 1, 9, 0, 0);
        ErVisitRow Home(int no, int seenAfter, int stay, int level = 3) => Row(no, day, status: 6, ended: day.AddMinutes(stay), triage: day.AddMinutes(5), level: level, seen: day.AddMinutes(seenAfter), disposition: "Discharged home", patient: no);
        var f = new Fake
        {
            Visits =
            {
                Home(1, 20, 100), Home(2, 40, 200), Home(3, 30, 300, 4),
                Row(4, day, status: 6, ended: day.AddMinutes(90), level: 5, patient: 4),
                Row(5, day, status: 6, ended: day.AddMinutes(500), level: 2, seen: day.AddMinutes(10), request: day.AddMinutes(100), admission: 7, admitted: day.AddMinutes(200),
                    wardDate: day.Date, wardTime: "15:40", company: 301, approval: 9, patient: 5),
            },
            Later = { new() { AssessmentNo = 1, PatientType = 1, PatientId = 1, CreatedOn = day }, new() { AssessmentNo = 60, PatientType = 1, PatientId = 1, CreatedOn = day.AddHours(30) },
                      new() { AssessmentNo = 61, PatientType = 1, PatientId = 2, CreatedOn = day.AddHours(90) } },
            Consults = { new() { AssessmentNo = 5, ClinicId = 101, Clinic = "Surgery", AskedOn = day.AddMinutes(20), AnsweredOn = day.AddMinutes(65), Status = 2 } },
        };
        var s = new ErKpiService(f, Options.Create(Options_), Options.Create(new PlanningOptions()), new MemoryCache(new MemoryCacheOptions()));
        var v = await s.BuildAsync(new(2026, 12, 1), new(2026, 12, 1), new(), default);
        double? K(string id) => v.Kpis.Single(k => k.Id == id).Value;
        Assert.Equal(5, K("arrivals"));
        Assert.Equal(20, K("admitted"));
        Assert.Equal(25, K("doctor-time"));       // 10, 20, 30, 40
        Assert.Equal(75, K("seen-in-target"));    // level 3 seen after 40 minutes is late
        Assert.Equal(300, K("boarding"));         // 10:40 to 15:40
        Assert.Equal(200, K("stay-home"));
        Assert.Equal(20, K("unseen"));
        Assert.Equal(25, K("returns"));           // of four who went home, one was back within 72 hours
        Assert.Equal(45, K("consult-time"));
        Assert.Equal("Surgery", Assert.Single(v.Clinics).Name);

        var level3 = await s.BuildAsync(new(2026, 12, 1), new(2026, 12, 1), new(Level: 3), default);
        Assert.Equal(2, level3.Kpis[0].Count);
        Assert.Equal(4, level3.Levels.Count);     // the level graph leaves its own filter out
    }
}
