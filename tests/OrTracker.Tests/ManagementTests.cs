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
        public List<PatientSurgeryRow> Surgeries { get; } = [];
        public List<ReadmissionRow> Readmissions { get; } = [];
        public int Reads;
        public Task<IReadOnlyList<PatientSurgeryRow>> SurgeriesAsync(DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<PatientSurgeryRow>>(Surgeries);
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
            new Clock(now ?? new DateTime(2027, 3, 1, 12, 0, 0)));

    private static Task<ManagementView> Build(Fake f, ManagementFilter? filter = null) => Service(f).BuildAsync(From, To, filter ?? new(), CancellationToken.None);

    private static Kpi K(IReadOnlyList<Kpi> kpis, string id) => kpis.Single(k => k.Id == id);

    [Fact]
    public async Task No_reservations_gives_no_value_not_zero_percent()
    {
        var v = await Build(new Fake());
        Assert.Equal(0, K(v.Kpis, "completed").Value);
        foreach (var id in new[] { "cancelled", "overrun", "wait", "emergency", "antibiotic", "same-day-cancelled", "stay", "theatre-use", "rescheduled", "return-to-theatre", "readmission", "hours" }) Assert.Null(K(v.Kpis, id).Value);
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
    public async Task Theatre_use_is_against_8_hours_a_day_and_40_a_week()
    {
        var f = new Fake();
        // Theatre 1, Sunday 6 to Friday 11 December and Sunday 13: six days of one week are 40 hours open, not 48, then 8 more.
        foreach (var d in new[] { 6, 7, 8, 9, 10, 11, 13 }) f.Rows.Add(Row(d, day: d, actualStart: "08:00", actualEnd: "12:00"));
        f.Rows.Add(Row(20, day: 6, actualStart: "13:00", actualEnd: "15:00", surgeon: 2));  // the same theatre and day: open once
        f.Rows.Add(Cancelled(21, day: 7, theatre: 2));                                      // open and not used
        var s = Service(f);
        var to = new DateOnly(2026, 12, 20);
        var v = await s.BuildAsync(From, to, new(), CancellationToken.None);
        Assert.Equal((30, 56, 53.6), (K(v.Kpis, "theatre-use").Count, K(v.Kpis, "theatre-use").Cases, K(v.Kpis, "theatre-use").Value!.Value));
        Assert.Equal([48, 8], v.Theatres.OrderBy(t => t.Id).Select(t => K(t.Kpis, "theatre-use").Cases));
        // A specialty is measured against all the hours open, so the specialties add up to the whole.
        Assert.All(v.Specialties, x => Assert.Equal(56, K(x.Kpis, "theatre-use").Cases));
        Assert.Equal(30, v.Specialties.Sum(x => K(x.Kpis, "theatre-use").Count));
        Assert.Equal((2, 56), (K((await s.BuildAsync(From, to, new(Specialty: 20), CancellationToken.None)).Kpis, "theatre-use").Count, 56));

        // Today is not over and is left out.
        var today = await Service(f, now: new DateTime(2026, 12, 13, 12, 0, 0)).BuildAsync(From, to, new(), CancellationToken.None);
        Assert.Equal((26, 48), (K(today.Kpis, "theatre-use").Count, K(today.Kpis, "theatre-use").Cases));
    }

    [Fact]
    public async Task Return_to_theatre_leaves_out_what_was_planned_before()
    {
        var f = new Fake();
        var first = new DateTime(2026, 12, 2);
        void First(int id) => f.Rows.Add(Row(id, day: 2, actualStart: "08:00", actualEnd: "09:00"));
        void Op(int id, int patient, DateTime date, DateTime booked, int request = 1, DateTime? asked = null, int? main = null, string start = "08:00", string end = "09:00") =>
            f.Surgeries.Add(new() { ReservationId = id, PatientType = 1, PatientId = patient, OperationDate = date, ActualStart = start, ActualEnd = end, BookedOn = booked, RequestNo = request, RequestDate = asked ?? first.AddDays(-5), MainReservationId = main });
        for (var i = 1; i <= 8; i++) { First(i); Op(i, i, first, first.AddDays(-3)); }
        Op(101, 1, first.AddDays(30), first.AddDays(28));                                    // the last day; the same request, booked after: a return
        Op(102, 2, first.AddDays(31), first.AddDays(28));                                    // too late
        Op(103, 3, first.AddDays(5), first.AddDays(-1));                                     // booked before the first
        Op(104, 4, first.AddDays(5), first.AddDays(3), request: 2, asked: first.AddDays(-1)); // asked for before the first
        Op(105, 5, first, first, start: "14:00", end: "15:00");                              // back the same day
        Op(106, 6, first, first, main: 6, start: "09:00", end: "10:00");                     // one surgery in two reservations
        Op(107, 7, first, first, start: "08:30", end: "10:00");                              // at the same time: not a return
        var k = K((await Build(f)).Kpis, "return-to-theatre");
        Assert.Equal((2, 8, 2, 0, 0), (k.Count, k.Cases, k.Excluded, k.Pending, k.Missing));

        // While the 30 days run, a surgery with nothing after it is still open.
        var early = K((await Service(f, now: new DateTime(2027, 1, 1, 9, 0, 0)).BuildAsync(From, To, new(), CancellationToken.None)).Kpis, "return-to-theatre");
        Assert.Equal((2, 8, 6), (early.Count, early.Cases, early.Pending));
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
        // It counts for the last surgery of the stay.
        Assert.Equal(1, K(v.Specialties.Single(s => s.Id == 20).Kpis, "readmission").Count);
    }

    [Fact]
    public async Task Rescheduled_is_of_all_reservations()
    {
        var f = new Fake();
        f.Rows.AddRange([Row(1), Row(2), Cancelled(3), new() { ReservationId = 4, TheatreId = 1, OperationDate = new DateTime(2026, 12, 4), Status = 2, RescheduledOn = new DateTime(2026, 12, 1) }]);
        var k = K((await Build(f)).Kpis, "rescheduled");
        Assert.Equal((1, 4, 25.0), (k.Count, k.Cases, k.Value!.Value));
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
