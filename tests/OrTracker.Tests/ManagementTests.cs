using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api;
using OrTracker.Api.His;
using OrTracker.Api.Management;

namespace OrTracker.Tests;

/// <summary>The Management page's totals: which reservations count, how each KPI is worked out, and how the filters combine.</summary>
public sealed class ManagementTests
{
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 10);

    private sealed class Fake : IManagementQueries
    {
        public List<ManagementRow> Rows { get; } = [];
        public List<SafetyRow> Safety { get; } = [];
        public List<ReadmissionRow> Readmissions { get; } = [];
        public List<BookedProcedureRow> Procedures { get; } = [];
        public List<SurgeryRequestRow> Requests { get; } = [];
        public int Reads;
        public Task<IReadOnlyList<SurgeryRequestRow>> RequestsAsync(DateTime from, DateTime toExclusive, IReadOnlyCollection<string> surgicalTypes, CancellationToken ct) => Task.FromResult<IReadOnlyList<SurgeryRequestRow>>(Requests);
        public Task<IReadOnlyList<CompanyRow>> CompaniesAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CompanyRow>>(ids.Where(i => i == 301).Select(i => new CompanyRow { CompanyId = i, Name = "Gulf Health" }).ToList());
        public Task<IReadOnlyList<BookedProcedureRow>> ProceduresAsync(DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<BookedProcedureRow>>(Procedures);
        public Task<IReadOnlyList<ReadmissionRow>> ReadmissionsAsync(DateTime from, DateTime toExclusive, int days, CancellationToken ct) => Task.FromResult<IReadOnlyList<ReadmissionRow>>(Readmissions);
        public Task<IReadOnlyList<SafetyRow>> SafetyAsync(DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<SafetyRow>>(Safety);
        public async Task<IReadOnlyList<ManagementRow>> ReservationsAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
        {
            Interlocked.Increment(ref Reads);
            await Task.Delay(30, ct);
            return Rows;
        }
        public Task<IReadOnlyList<DoctorSpecialtyRow>> SpecialtiesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DoctorSpecialtyRow>>(
            [new() { DoctorId = 1, SpecialtyId = 10, Specialty = "General surgery" }, new() { DoctorId = 2, SpecialtyId = 20, Specialty = "Orthopaedics" }]);
    }

    private static ManagementRow Row(int id, int day = 1, int theatre = 1, string? start = "08:00", string? end = "09:00", string? actualStart = "08:05",
        string? actualEnd = "09:15", int? surgeon = 1, bool emergency = false, int status = 2, int? reservationStatus = 1, int? reason = null, int? requestedDaysBefore = null, DateTime? cancelledOn = null) => new()
    {
        ReservationId = id, OperationDate = new DateTime(2026, 12, day), TheatreId = theatre, Theatre = $"Theatre {theatre}", TimeStart = start, TimeEnd = end,
        ActualStart = actualStart, ActualEnd = actualEnd, SurgeonId = surgeon, Emergency = emergency, Status = status, ReservationStatus = reservationStatus,
        ReasonType = reason is null ? null : 9, ReasonCode = reason, ReasonText = reason is null ? null : $"Reason {reason}",
        CancelledOn = cancelledOn, RequestDate = requestedDaysBefore is { } n ? new DateTime(2026, 12, day, 13, 0, 0).AddDays(-n) : null,
    };

    private static ManagementRow Cancelled(int id, int day = 1, int? reason = null, int theatre = 1) =>
        Row(id, day, theatre, actualStart: null, actualEnd: null, status: 4, reason: reason);

    /// <summary>Now, for the KPIs that follow patients up: long after the period unless a test says otherwise.</summary>
    private sealed class Clock(DateTime now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }

    private static ManagementService Service(Fake f, DashboardOptions? o = null, DateTime? now = null) =>
        new(f, Options.Create(o ?? new DashboardOptions()), Options.Create(new JourneyOptions()), new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new OrTracker.Api.Missed.MissedOptions()),
            new Clock(now ?? new DateTime(2027, 3, 1, 12, 0, 0)));

    private static Task<ManagementView> Build(Fake f, ManagementFilter? filter = null) => Service(f).BuildAsync(From, To, filter ?? new(), CancellationToken.None);

    private static Kpi K(IReadOnlyList<Kpi> kpis, string id) => kpis.Single(k => k.Id == id);

    [Fact]
    public async Task No_reservations_gives_no_value_not_zero_percent()
    {
        var v = await Build(new Fake());
        Assert.Equal(0, K(v.Kpis, "completed").Value);
        foreach (var id in new[] { "cancelled", "overrun", "wait", "emergency", "antibiotic", "same-day-cancelled", "stay", "readmission", "out-of-hours", "report-on-time", "infection", "blood-loss", "deaths", "against-advice", "reach-surgery", "pre-assessed", "contacted",
            "late-booking", "day-case", "summary-on-time", "anaesthesia-lead", "hours" }) Assert.Null(K(v.Kpis, id).Value);
        Assert.Equal(10, v.Trend.Count);
        Assert.Empty(v.Theatres);
    }

    [Fact]
    public async Task Times_wait_and_shares()
    {
        var f = new Fake();
        f.Rows.Add(Row(1, start: "23:00", end: "00:30", actualStart: "23:00", actualEnd: "01:00", requestedDaysBefore: 4)); // 90 booked, 120 actual
        f.Rows.Add(Row(2, start: "09:00", end: "10:00", actualStart: "09:00", actualEnd: "09:50", requestedDaysBefore: 9, emergency: true)); // -10
        f.Rows.Add(Row(3, start: null, actualStart: null, actualEnd: null, reservationStatus: 2)); // done by HIS's mark, no times
        f.Rows.Add(Cancelled(4));
        var v = await Build(f);
        Assert.Equal((3, 4), ((int)K(v.Kpis, "completed").Value!, K(v.Kpis, "completed").Cases));
        Assert.Equal((10.0, 2, 1), (K(v.Kpis, "overrun").Value!.Value, K(v.Kpis, "overrun").Cases, K(v.Kpis, "overrun").Missing));
        Assert.Equal((6.5, 1), (K(v.Kpis, "wait").Value!.Value, K(v.Kpis, "wait").Missing));
        Assert.Equal((1, 3), (K(v.Kpis, "emergency").Count, K(v.Kpis, "emergency").Cases));
        Assert.Equal((1, 4, 25.0), (K(v.Kpis, "cancelled").Count, K(v.Kpis, "cancelled").Cases, K(v.Kpis, "cancelled").Value!.Value));
    }

    [Fact]
    public async Task Antibiotic_is_on_time_from_the_window_up_to_the_incision()
    {
        var day = new DateTime(2026, 12, 1);
        var f = new Fake();
        void Add(int id, bool? given, DateTime? at, string? actualStart = "09:00", DateTime? formStart = null)
        {
            f.Rows.Add(Row(id, actualStart: actualStart, actualEnd: "10:00"));
            f.Safety.Add(new() { ReservationId = id, AntibioticGiven = given, AntibioticAt = at, SurgeryStart = formStart });
        }
        Add(1, true, day.AddHours(8));                                  // 60 minutes: still in the window
        Add(2, true, day.AddHours(9));                                  // at the incision
        Add(3, true, day.AddHours(7).AddMinutes(59));                   // too early
        Add(4, true, day.AddHours(9).AddMinutes(1));                    // after the incision
        Add(5, true, new DateTime(1900, 1, 1, 8, 30, 0));               // the time alone is on the OR date
        Add(6, true, day.AddHours(8.5), null, day.AddHours(9));         // incision from the pre-induction form
        Add(7, true, day);                                              // given, no time
        Add(8, true, day.AddHours(8.5), null);                          // no incision time
        Add(9, null, null);                                             // neither ticked
        Add(10, false, null);                                           // recorded as not given
        f.Rows.Add(Row(11));                                            // no form
        f.Rows.Add(Row(12, actualStart: null, actualEnd: null));        // not done
        f.Safety.Add(new() { ReservationId = 12, AntibioticGiven = true, AntibioticAt = day.AddHours(8) });
        var k = K((await Build(f)).Kpis, "antibiotic");
        Assert.Equal((4, 6, 4, 1), (k.Count, k.Cases, k.Missing, k.Excluded));
    }

    [Fact]
    public async Task Same_day_cancellation_stay_and_hours()
    {
        var day = new DateTime(2026, 12, 2);
        var f = new Fake();
        f.Rows.AddRange([
            Row(1, day: 2, actualStart: "08:00", actualEnd: "09:30"), Row(2, day: 2, actualStart: "10:00", actualEnd: "10:30"), Row(3, day: 2, actualStart: "11:00", actualEnd: null, reservationStatus: 2),
            Row(4, day: 2, actualStart: null, actualEnd: null, status: 4, reason: 1, cancelledOn: day.AddHours(7)),
            Row(5, day: 2, actualStart: null, actualEnd: null, status: 4, reason: 1, cancelledOn: day.AddMinutes(-1)),
            Cancelled(6, day: 2)]);
        f.Safety.Add(new() { ReservationId = 1, DischargeDate = day.AddDays(2) });
        f.Safety.Add(new() { ReservationId = 2, DischargeDate = day.AddHours(18) });
        var v = await Build(f);
        Assert.Equal((1, 6, 1), (K(v.Kpis, "same-day-cancelled").Count, K(v.Kpis, "same-day-cancelled").Cases, K(v.Kpis, "same-day-cancelled").Missing));
        Assert.Equal((1.0, 2, 1), (K(v.Kpis, "stay").Value!.Value, K(v.Kpis, "stay").Cases, K(v.Kpis, "stay").Missing));
        Assert.Equal((2.0, 1), (K(v.Kpis, "hours").Value!.Value, K(v.Kpis, "hours").Missing));
    }

    [Fact]
    public async Task Readmission_counts_a_stay_once()
    {
        var f = new Fake();
        var home = new DateTime(2026, 12, 5, 11, 0, 0);
        foreach (var (id, adm) in new[] { (1, 10), (2, 10), (3, 11), (4, 12) })
        {
            f.Rows.Add(Row(id, day: id == 2 ? 3 : 2));
            f.Safety.Add(new() { ReservationId = id, AdmissionNo = adm, DischargeDate = adm == 12 ? null : home });
        }
        f.Readmissions.Add(new() { AdmissionNo = 10, RequestDate = home.AddDays(3) });
        f.Readmissions.Add(new() { AdmissionNo = 10, RequestDate = home.AddDays(9) });
        f.Readmissions.Add(new() { AdmissionNo = 11, RequestDate = home.AddDays(-1) }); // planned before the discharge
        f.Rows[1] = Row(2, day: 3, surgeon: 2);
        var v = await Build(f);
        var k = K(v.Kpis, "readmission");
        Assert.Equal((1, 2, 1, 1), (k.Count, k.Cases, k.Excluded, k.Missing));
        // While the 30 days run, a stay with nothing after it is still open, and so is one with only a planned admission.
        var early = K((await Service(f, now: new DateTime(2027, 1, 4, 9, 0, 0)).BuildAsync(From, To, new(), CancellationToken.None)).Kpis, "readmission");
        Assert.Equal((1, 2, 1), (early.Count, early.Cases, early.Pending));
        // It counts for the last surgery of the stay.
        Assert.Equal(1, K(v.Specialties.Single(s => s.Id == 20).Kpis, "readmission").Count);
    }

    [Fact]
    public async Task Out_of_hours_is_by_the_start_and_the_weekend()
    {
        var f = new Fake();
        // 1 December 2026 is a Tuesday, the 4th a Friday.
        f.Rows.AddRange([Row(1, actualStart: "08:00", actualEnd: "09:00"), Row(2, actualStart: "15:59", actualEnd: "20:00"), Row(3, actualStart: "16:00", actualEnd: "17:00"), Row(4, actualStart: "07:59", actualEnd: "09:00"),
            Row(5, day: 4, actualStart: "10:00", actualEnd: "11:00"), Row(6, day: 4, actualStart: null, actualEnd: null, reservationStatus: 2), Row(7, actualStart: null, actualEnd: null, reservationStatus: 2)]);
        var v = await Build(f);
        var k = K(v.Kpis, "out-of-hours");
        Assert.Equal((4, 6, 1), (k.Count, k.Cases, k.Missing));
        Assert.Equal(("08:00 to 16:00", "Friday or Saturday"), (v.Settings.NormalHours, v.Settings.Weekend));
    }

    [Fact]
    public async Task Reports_infections_and_blood_loss()
    {
        var day = new DateTime(2026, 12, 9);
        ManagementRow R(int id) => new()
        {
            ReservationId = id, OperationDate = day, TheatreId = 1, ActualStart = "09:00", ActualEnd = "10:00", Status = 2, ReservationStatus = 2, HasRequest = true,
        };
        var f = new Fake();
        f.Rows.AddRange([R(1), R(2), R(3), R(4), R(5)]);
        f.Safety.Add(new() { ReservationId = 1, ReportedOn = day.AddHours(34), BloodLoss = "100 ml", Infected = false });
        f.Safety.Add(new() { ReservationId = 2, ReportedOn = day.AddHours(34.1), BloodLoss = "minimal", NursingBloodLoss = 300, Infected = true });
        var v = (await Service(f, now: day.AddHours(35)).BuildAsync(From, To, new(), CancellationToken.None)).Kpis;
        Assert.Equal((1, 5, 0), (K(v, "report-on-time").Count, K(v, "report-on-time").Cases, K(v, "report-on-time").Excluded));
        Assert.Equal((1, 2, 3), (K(v, "infection").Count, K(v, "infection").Cases, K(v, "infection").Missing));
        Assert.Equal((200.0, 2, 3), (K(v, "blood-loss").Value!.Value, K(v, "blood-loss").Cases, K(v, "blood-loss").Missing));

        var early = (await Service(f, now: day.AddHours(20)).BuildAsync(From, To, new(), CancellationToken.None)).Kpis;
        Assert.Equal((1, 2, 3), (K(early, "report-on-time").Count, K(early, "report-on-time").Cases, K(early, "report-on-time").Excluded));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("None", 0)]
    [InlineData("N/A", 0)]
    [InlineData("-", null)]
    [InlineData("150 ml", 150)]
    [InlineData("approx. 100 - 200cc", 150)]
    [InlineData("1.5 L", 1500)]
    [InlineData("1,200 mls", 1200)]
    [InlineData("250", 250)]
    [InlineData("minimal", null)]
    [InlineData("2 units", null)]
    public void Blood_loss_is_read_with_care(string? text, int? ml) => Assert.Equal(ml, SurgeryNotes.BloodLossMl(text));

    [Fact]
    public async Task The_mixes_count_surgeries_done_and_filter_each_other()
    {
        ManagementRow R(int id, int? company, int? type, string? asa, int surgeon, int status = 2) => new()
        {
            ReservationId = id, OperationDate = new DateTime(2026, 12, 2), TheatreId = 1, ActualEnd = status == 4 ? null : "10:00", ActualStart = "09:00", Status = status,
            HasRequest = company is not null, CompanyId = company, AnesthesiaType = type, Asa = asa, SurgeonId = surgeon, Surgeon = $"Dr {surgeon}",
        };
        var f = new Fake();
        f.Rows.AddRange([R(1, 301, 1, "2", 1), R(2, 0, 1, "1", 2), R(3, null, null, " ", 1), R(4, 301, 1, "2", 1, status: 4)]);
        f.Rows.AddRange(Enumerable.Range(10, 12).Select(i => R(i, 302, 2, "3", i)));
        f.Procedures.AddRange([new() { ReservationId = 1, ProcedureId = "A", Name = "Hernia", Surgical = true }, new() { ReservationId = 1, ProcedureId = "L", Name = "Blood test" },
            new() { ReservationId = 1, ProcedureId = "B", Name = "Mesh", Surgical = true }, new() { ReservationId = 2, ProcedureId = "L", Name = "Blood test" }]);
        MixItem[] Items(ManagementView v, string id) => v.Mixes.Single(m => m.Id == id).Items.ToArray();
        var v = await Build(f);
        Assert.Equal([("insured", 13), ("cash", 1), ("none", 1)], Items(v, "payer").Select(i => (i.Id, i.Count)));
        Assert.Equal(["ASA 3", "ASA 1", "ASA 2", "Not recorded"], Items(v, "asa").Select(i => i.Name));
        Assert.Equal(["Blood test", "Hernia", "Mesh", "Not recorded"], Items(v, "procedure").Select(i => i.Name).Order());
        Assert.Equal(10, Items(v, "surgeon").Length);

        var picked = await Build(f, new(Mix: new Dictionary<string, string> { ["payer"] = "insured", ["surgeon"] = "21" }));
        Assert.Equal(1, K(picked.Kpis, "completed").Value);
        Assert.Contains(Items(picked, "surgeon"), i => i.Id == "21");                 // the picked one stays though it is not among the ten
        Assert.Equal("insured", Assert.Single(Items(picked, "payer")).Id);
        Assert.Equal(1, K((await Build(f, new(Mix: new Dictionary<string, string> { ["procedure"] = "B" }))).Kpis, "completed").Value);
        Assert.Equal((1, 2), (K((await Build(f, new(Mix: new Dictionary<string, string> { ["asa"] = "2" }))).Kpis, "cancelled").Count, 2));
    }

    [Fact]
    public async Task Stays_count_once_for_deaths_day_cases_and_summaries()
    {
        var day = new DateTime(2026, 12, 2);
        var f = new Fake();
        void Add(int id, int admission, DateTime? home, DateTime? summary, bool died = false, bool left = false, DateTime? admitted = null)
        {
            f.Rows.Add(Row(id, day: 2));
            f.Safety.Add(new() { ReservationId = id, AdmissionNo = admission, AdmissionDate = admitted ?? day.AddHours(6), DischargeDate = home, SummaryOn = summary, Died = summary is null ? null : died, AgainstAdvice = summary is null ? null : left });
        }
        Add(1, 1, day.AddHours(18), day.AddHours(17), died: true);
        Add(2, 1, day.AddHours(18), day.AddHours(17), died: true);                     // the same stay
        Add(3, 2, day.AddDays(2), day.AddDays(4), left: true);                         // no time of day: the 24 hours run from midnight after
        Add(4, 3, day.AddDays(1).AddHours(12), day.AddDays(2).AddHours(12.1));         // late
        Add(5, 4, day.AddDays(1).AddHours(12), null);                                  // never written
        Add(6, 5, null, null);                                                         // still in hospital
        var v = (await Build(f)).Kpis;
        Assert.Equal((1, 3, 2), (K(v, "deaths").Count, K(v, "deaths").Cases, K(v, "deaths").Missing));
        Assert.Equal((1, 3), (K(v, "against-advice").Count, K(v, "against-advice").Cases));
        Assert.Equal((1, 4, 1), (K(v, "day-case").Count, K(v, "day-case").Cases, K(v, "day-case").Missing));
        Assert.Equal((2, 4, 1), (K(v, "summary-on-time").Count, K(v, "summary-on-time").Cases, K(v, "summary-on-time").Missing));
    }

    [Fact]
    public async Task What_happened_before_the_surgery()
    {
        var day = new DateTime(2026, 12, 9);
        ManagementRow R(int id, DateTime? booked, string? asleep, bool emergency = false, bool request = true) => new()
        {
            ReservationId = id, OperationDate = day, TheatreId = 1, ActualStart = "09:00", ActualEnd = "10:00", Status = 2, HasRequest = request, BookedOn = booked, AnaesthesiaStart = asleep, Emergency = emergency,
        };
        var f = new Fake();
        f.Rows.AddRange([R(1, day.AddDays(-1).AddHours(9), "08:40"), R(2, day.AddDays(-1).AddHours(9.1), null), R(3, null, "09:10"), R(4, day, "03:00", emergency: true), R(5, day.AddDays(-9), "08:20", request: false)]);
        f.Safety.Add(new() { ReservationId = 1, EvaluatedOn = day.AddHours(-1), ContactedOn = day.AddDays(-3) });
        f.Safety.Add(new() { ReservationId = 2, EvaluatedOn = day.AddHours(7), ContactedOn = day.AddDays(1), AnaesthesiaStart = day.AddHours(8.5) });
        f.Safety.Add(new() { ReservationId = 4, EvaluatedOn = day.AddHours(7) });
        var v = (await Build(f)).Kpis;
        Assert.Equal((1, 2, 2, 1), (K(v, "pre-assessed").Count, K(v, "pre-assessed").Cases, K(v, "pre-assessed").Missing, K(v, "pre-assessed").Excluded));
        Assert.Equal((1, 4, 1), (K(v, "contacted").Count, K(v, "contacted").Cases, K(v, "contacted").Missing));
        Assert.Equal((1, 3, 1, 1), (K(v, "late-booking").Count, K(v, "late-booking").Cases, K(v, "late-booking").Missing, K(v, "late-booking").Excluded)); // 24 hours exactly is not late
        Assert.Equal((30.0, 3, 2), (K(v, "anaesthesia-lead").Value!.Value, K(v, "anaesthesia-lead").Cases, K(v, "anaesthesia-lead").Missing));             // after the start, or over 4 hours before, is an error
    }

    [Fact]
    public async Task Requests_reach_surgery_within_the_days()
    {
        var asked = new DateTime(2026, 12, 2, 10, 0, 0);
        SurgeryRequestRow R(int no, int? days, int? status = 2, int doctor = 1, int day = 0) => new()
        {
            RequestNo = no, RequestDate = asked.AddDays(day), DoctorId = doctor, CompanyId = 301, OperationDate = days is { } d ? asked.Date.AddDays(day + d) : null, ReservationStatus = status,
        };
        var f = new Fake();
        f.Rows.AddRange([Row(1), Row(2, surgeon: 2)]);
        f.Requests.AddRange([R(1, 60), R(2, 61), R(3, null), R(4, 5, status: 1), R(4, 9), R(5, 3, doctor: 2, day: 1)]);
        var v = await Build(f);
        var k = K(v.Kpis, "reach-surgery");
        Assert.Equal((3, 5, 0), (k.Count, k.Cases, k.Pending));
        Assert.Equal(1, K(v.Specialties.Single(s => s.Id == 20).Kpis, "reach-surgery").Cases);
        Assert.Equal(4, K(v.Trend[1].Kpis, "reach-surgery").Cases); // by the day it was asked for
        Assert.Equal(5, K((await Build(f, new(Mix: new Dictionary<string, string> { ["insurer"] = "301" }))).Kpis, "reach-surgery").Cases);
        Assert.Null(K((await Build(f, new(Theatre: 1))).Kpis, "reach-surgery").Value);
        Assert.Null(K((await Build(f, new(Mix: new Dictionary<string, string> { ["asa"] = "2" }))).Kpis, "reach-surgery").Value);

        var early = K((await Service(f, now: new DateTime(2026, 12, 20)).BuildAsync(From, To, new(), CancellationToken.None)).Kpis, "reach-surgery");
        Assert.Equal((3, 5, 2), (early.Count, early.Cases, early.Pending));
    }

    [Fact]
    public async Task Hours_ages_genders_and_insurers()
    {
        ManagementRow R(int id, string? start, DateTime? born, byte? gender, int? company) => new()
        { ReservationId = id, OperationDate = new DateTime(2026, 12, 2), TheatreId = 1, ActualStart = start, ActualEnd = "20:00", Status = 2, HasRequest = true, DateOfBirth = born, Gender = gender, CompanyId = company };
        var f = new Fake();
        f.Rows.AddRange([R(1, "14:59", new DateTime(2008, 12, 3), 1, 301), R(2, "09:00", new DateTime(2008, 12, 2), 2, 999), R(3, "14:00", new DateTime(1961, 12, 2), 2, 0), R(4, null, null, null, 301)]);
        var v = await Build(f);
        IEnumerable<(string, int)> Items(string id) => v.Mixes.Single(m => m.Id == id).Items.Select(i => (i.Name, i.Count));
        Assert.Equal([("09:00", 1), ("14:00", 2), ("Not recorded", 1)], Items("hour"));
        Assert.Equal([("Under 18", 1), ("18 to 39", 1), ("65 and over", 1), ("Not recorded", 1)], Items("age"));
        Assert.Equal([("Female", 2), ("Male", 1), ("Not recorded", 1)], Items("gender"));
        Assert.Equal([("Gulf Health", 2), ("Company 999", 1)], Items("insurer"));
    }

    [Fact]
    public async Task A_graph_and_the_counts_agree()
    {
        var f = new Fake();
        f.Rows.AddRange([Row(1), Row(2, day: 2, theatre: 2, surgeon: 2), Row(3, day: 2, surgeon: null), Cancelled(4, day: 2, reason: 1), Cancelled(5, day: 3, reason: 1), Cancelled(6, day: 3)]);
        var all = await Build(f);
        foreach (var t in all.Theatres)
            Assert.Equal(K(t.Kpis, "completed").Value, K((await Build(f, new(Theatre: t.Id))).Kpis, "completed").Value);
        foreach (var s in all.Specialties)
            Assert.Equal(K(s.Kpis, "completed").Value, K((await Build(f, new(Specialty: s.Id))).Kpis, "completed").Value);
        foreach (var w in all.Weekdays)
            Assert.Equal(w.Kpis, (await Build(f, new(Weekday: w.Id))).Kpis);
        Assert.Equal(["Tuesday", "Wednesday", "Thursday"], all.Weekdays.Select(w => w.Name));
        foreach (var p in all.Trend)
            Assert.Equal(p.Kpis, (await Build(f, new(Step: DateOnly.Parse(p.From)))).Kpis);
        foreach (var r in all.Reasons)
            Assert.Equal(r.Count, K((await Build(f, new(Reason: r.Id))).Kpis, "cancelled").Count);
        Assert.Equal(["Reason 1", "No reason recorded"], all.Reasons.Select(r => r.Name));
        Assert.Contains(all.Specialties, s => s.Name == "Specialty not recorded");
        Assert.Equal(3, all.Trend.Sum(p => K(p.Kpis, "completed").Count));
    }

    [Fact]
    public async Task A_graph_keeps_its_own_bars_when_one_is_picked()
    {
        var f = new Fake();
        f.Rows.AddRange([Row(1), Row(2, theatre: 2, surgeon: 2)]);
        var v = await Build(f, new(Theatre: 2, Step: From));
        Assert.Equal(2, v.Theatres.Count);
        Assert.Equal("Orthopaedics", Assert.Single(v.Specialties).Name);
        Assert.Equal(10, v.Trend.Count);
    }

    [Fact]
    public async Task HIS_is_read_once_for_every_filter_and_user()
    {
        var f = new Fake();
        f.Rows.Add(Row(1));
        var s = Service(f);
        await Task.WhenAll(Enumerable.Range(1, 5).Select(i => s.BuildAsync(From, To, new(Theatre: i), CancellationToken.None)));
        Assert.Equal(1, f.Reads);
        await s.BuildAsync(From, To.AddDays(1), new(), CancellationToken.None);
        Assert.Equal(2, f.Reads);
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-31", "day", 31)]
    [InlineData("2026-12-01", "2027-01-01", "week", 5)]   // Tue 1 to Sat 5 Dec, three whole weeks, then Sun 27 Dec to Fri 1 Jan
    [InlineData("2026-01-15", "2026-12-27", "month", 12)]
    public void Steps_cover_the_period_with_no_gap(string from, string to, string size, int count)
    {
        var (f, t) = (DateOnly.Parse(from), DateOnly.Parse(to));
        var (s, steps) = ManagementService.Steps(f, t);
        Assert.Equal((size, count), (s, steps.Count));
        Assert.Equal((f, t), (steps[0].From, steps[^1].To));
        Assert.All(steps.Zip(steps.Skip(1)), p => Assert.Equal(p.First.To.AddDays(1), p.Second.From));
    }

    [Fact]
    public async Task A_step_outside_the_period_is_refused() =>
        await Assert.ThrowsAsync<AppError>(() => Build(new Fake(), new(Step: To.AddDays(3))));
}
