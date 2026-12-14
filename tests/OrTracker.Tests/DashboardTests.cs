using Microsoft.Extensions.Options;
using OrTracker.Api.Dashboard;
using OrTracker.Api.His;

namespace OrTracker.Tests;

public sealed class HisTimeTests
{
    [Theory]
    [InlineData("09:30", 9, 30)]
    [InlineData("9:30", 9, 30)]
    [InlineData("14:05:00", 14, 5)]
    [InlineData("0930", 9, 30)]
    [InlineData("02:15 PM", 14, 15)]
    [InlineData(" 08:00 ", 8, 0)]
    public void Reads_the_times_HIS_keeps_as_text(string text, int hour, int minute) =>
        Assert.Equal(new TimeSpan(hour, minute, 0), HisTime.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("25:00")]
    [InlineData("00:00")]      // HIS's blank time
    [InlineData("0:00")]
    [InlineData("00:00:00")]
    [InlineData("12:00 AM")]
    public void An_unreadable_time_is_missing_not_guessed(string? text) => Assert.Null(HisTime.Parse(text));

    [Fact]
    public void An_end_before_its_start_is_after_midnight()
    {
        var (s, e) = HisTime.Span(new DateTime(2026, 12, 1), "23:00", "01:30");
        Assert.Equal(new DateTime(2026, 12, 1, 23, 0, 0), s);
        Assert.Equal(new DateTime(2026, 12, 2, 1, 30, 0), e);
        Assert.Equal(150, HisTime.Minutes((s, e)));
    }

    [Fact]
    public void A_surgery_end_of_00_00_is_not_recorded_not_the_next_midnight()
    {
        var (s, e) = HisTime.Span(new DateTime(2026, 12, 9), "14:20", "00:00");
        Assert.Equal(new DateTime(2026, 12, 9, 14, 20, 0), s);
        Assert.Null(e);
        Assert.Equal("16:30", HisTime.Text("16:30:00"));
        Assert.Null(HisTime.Clock(new DateTime(2026, 12, 9)));
        Assert.Equal(new DateTime(2026, 12, 9, 14, 40, 0), HisTime.Clock(new DateTime(2026, 12, 9, 14, 40, 0)));
    }
}

/// <summary>The dashboard rules, run on rows as HIS would give them (the queries are faked).</summary>
public sealed class DashboardServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);
    private static readonly DoctorInfo Doctor = new() { DoctorId = 1001, DoctorName = "Dr. Test", IsActive = true };
    private static readonly DateOnly From = new(2026, 11, 7);

    private sealed class Fake : IDashboardQueries
    {
        public List<SurgeryRow> Surgeries { get; } = [];
        public List<SurgeryRow> Recent { get; } = [];
        public List<UpcomingRow> Upcoming { get; } = [];
        public List<BookingRow> Bookings { get; } = [];
        public List<LabAlertRow> Labs { get; } = [];
        public List<VitalRow> Vitals { get; } = [];
        public List<DisruptionRow> Disruptions { get; } = [];
        public List<ProcedureRow> Procedures { get; } = [];

        public Task<DoctorInfo?> FindDoctorAsync(int doctorId, CancellationToken ct) => Task.FromResult<DoctorInfo?>(Doctor);
        // The period (cards, OR time) starts on the test's From; the recent days (recovery) start later.
        public Task<IReadOnlyList<SurgeryRow>> SurgeriesAsync(int doctorId, DateTime from, DateTime toExclusive, int top, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SurgeryRow>>(Surgeries.Take(top).ToList());
        public Task<IReadOnlyList<SurgeryRow>> SurgeryTimesAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SurgeryRow>>(from == From.ToDateTime(TimeOnly.MinValue) ? Surgeries : Recent);
        public Task<IReadOnlyList<UpcomingRow>> UpcomingAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<UpcomingRow>>(Upcoming);
        public Task<IReadOnlyList<BookingRow>> UnconfirmedBookingsAsync(int doctorId, DateTime since, CancellationToken ct) => Task.FromResult<IReadOnlyList<BookingRow>>(Bookings);
        public Task<IReadOnlyList<LabAlertRow>> UnreviewedLabsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<LabAlertRow>>(Labs);
        public Task<IReadOnlyList<VitalRow>> VitalsAsync(IReadOnlyCollection<int> admissionNos, DateTime from, DateTime toExclusive, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<VitalRow>>(Vitals.Where(v => admissionNos.Contains(v.AdmissionNo)).ToList());
        public Task<IReadOnlyList<DisruptionRow>> DisruptionsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) => Task.FromResult<IReadOnlyList<DisruptionRow>>(Disruptions);
        public Task<IReadOnlyList<ReservationInfoRow>> ReservationInfoAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ReservationInfoRow>>(reservationIds.Select(i => new ReservationInfoRow { ReservationId = i, PatientId = i, PatientName = $"Patient  {i}", Procedures = "A - One\nB - Two\n" }).ToList());
        public Task<IReadOnlyList<ProcedureRow>> ProceduresAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProcedureRow>>(Procedures);
    }

    private static Task<DashboardDto> Build(Fake f, Action<DashboardOptions>? configure = null)
    {
        var o = new DashboardOptions();
        configure?.Invoke(o);
        return new DashboardService(f, Options.Create(o)).BuildAsync(Doctor, From, new DateOnly(2026, 12, 6), Now, CancellationToken.None);
    }

    private static SurgeryRow Done(int id, DateTime day, string start, string end, string actualStart, string actualEnd, int admission = 0, string? surgeon = "Dr. A") => new()
    {
        ReservationId = id, AdmissionNo = admission, PatientId = id, OperationDate = day, TimeStart = start, TimeEnd = end, ActualStart = actualStart, ActualEnd = actualEnd,
        SurgeonId = 1, Surgeon = surgeon,
    };

    private static VitalRow Vital(int admission, DateTime at, int? hews) => new()
    {
        AdmissionNo = admission, VitalSignDate = at.Date, ActualTimeTaken = at.ToString("HH:mm"), Hews = hews, Pulse = 80, Systolic = 120, Diastolic = 80, Temperature = 37, Spo2 = 97,
    };

    [Fact]
    public async Task Hews_at_the_threshold_after_surgery_is_critical()
    {
        var f = new Fake();
        f.Recent.Add(Done(1, Now.Date, "08:00", "10:00", "08:05", "10:30", admission: 9));
        f.Vitals.AddRange([Vital(9, Now.Date.AddHours(9), 2), Vital(9, Now.Date.AddHours(11), 3), Vital(9, Now.Date.AddHours(11).AddMinutes(30), 5)]);
        var d = await Build(f);
        var item = Assert.Single(d.Attention.Items, i => i.Kind == "hews");
        Assert.Equal("critical", item.Urgency);
        Assert.Equal("Patient 1", item.PatientName);   // the double space in HIS names is tidied
        var r = Assert.Single(d.Recovery);
        Assert.Equal("above", r.Alert);
        Assert.Equal(5, r.LatestHews);
        Assert.Equal("A - One; B - Two", r.Procedures);
    }

    [Fact]
    public async Task Hews_that_climbs_is_flagged_as_rising_below_the_threshold()
    {
        var f = new Fake();
        f.Recent.Add(Done(1, Now.Date, "08:00", "10:00", "08:00", "10:00", admission: 9));
        f.Vitals.AddRange([Vital(9, Now.Date.AddHours(10).AddMinutes(30), 1), Vital(9, Now.Date.AddHours(11), 2), Vital(9, Now.Date.AddHours(11).AddMinutes(30), 3)]);
        var d = await Build(f);
        Assert.Equal("rising", Assert.Single(d.Recovery).Alert);
        Assert.Equal("high", Assert.Single(d.Attention.Items, i => i.Kind == "hews").Urgency);
    }

    [Fact]
    public async Task Hews_before_the_end_of_surgery_does_not_count_and_a_flat_score_is_not_flagged()
    {
        var f = new Fake();
        f.Recent.Add(Done(1, Now.Date, "08:00", "10:00", "08:00", "10:00", admission: 9));
        f.Vitals.AddRange([Vital(9, Now.Date.AddHours(9), 8), Vital(9, Now.Date.AddHours(11), 2), Vital(9, Now.Date.AddHours(11).AddMinutes(30), 2)]);
        var d = await Build(f);
        Assert.Null(Assert.Single(d.Recovery).Alert);
        Assert.DoesNotContain(d.Attention.Items, i => i.Kind == "hews");
    }

    [Fact]
    public async Task Recovery_covers_only_surgeries_that_ended_within_the_window()
    {
        var f = new Fake();
        f.Recent.Add(Done(1, Now.Date.AddDays(-5), "08:00", "10:00", "08:00", "10:00", admission: 1));
        f.Recent.Add(Done(2, Now.Date, "08:00", "10:00", "08:00", "10:00", admission: 2));
        f.Recent.Add(Done(3, Now.Date, "11:00", "15:00", "11:00", "15:00", admission: 3));   // not over yet
        var d = await Build(f);
        Assert.Equal([2], d.Recovery.Select(r => r.ReservationId));
        Assert.Empty(d.Recovery[0].Points);
    }

    [Fact]
    public async Task A_surgery_within_24_hours_that_is_not_ready_lists_what_is_missing()
    {
        var f = new Fake();
        f.Upcoming.Add(new UpcomingRow { ReservationId = 5, PatientId = 5, OperationDate = Now.Date.AddDays(1), TimeStart = "08:00", LabsOrdered = true });
        f.Upcoming.Add(new UpcomingRow { ReservationId = 6, PatientId = 6, OperationDate = Now.Date.AddDays(1), TimeStart = "13:00", HasPreAnaesthesia = true, ChecklistSigned = true, LabsOrdered = true, LabsResulted = true });
        f.Upcoming.Add(new UpcomingRow { ReservationId = 7, PatientId = 7, OperationDate = Now.Date.AddDays(2), TimeStart = "08:00" });   // 44 h away
        var d = await Build(f);
        var item = Assert.Single(d.Attention.Items, i => i.Kind == "readiness");
        Assert.Equal(5, item.ReservationId);
        Assert.Equal("high", item.Urgency);   // 20 h away
        Assert.Contains("Pre-op labs not resulted", item.Detail);
        Assert.Contains("No pre-anaesthesia assessment", item.Detail);
        Assert.Contains("Pre-op checklist not signed", item.Detail);
    }

    [Fact]
    public async Task A_surgery_in_a_few_hours_is_critical_and_no_labs_ordered_is_said_plainly()
    {
        var f = new Fake();
        f.Upcoming.Add(new UpcomingRow { ReservationId = 5, PatientId = 5, OperationDate = Now.Date, TimeStart = "15:00", HasPreAnaesthesia = true, ChecklistSigned = true });
        var item = Assert.Single((await Build(f)).Attention.Items);
        Assert.Equal("critical", item.Urgency);
        Assert.Equal("No pre-op labs ordered", item.Detail);
    }

    [Fact]
    public async Task Critical_labs_come_first_and_results_of_one_surgery_are_one_item()
    {
        var f = new Fake();
        f.Labs.Add(new LabAlertRow { ReservationId = 1, PatientId = 1, TestName = "Potassium", Value = "6.8", Flag = "H", Critical = true, ResultedOn = Now.AddHours(-3) });
        f.Labs.Add(new LabAlertRow { ReservationId = 1, PatientId = 1, TestName = "Glucose", Value = "9.0", Flag = "H", ResultedOn = Now.AddHours(-3) });
        f.Labs.Add(new LabAlertRow { ReservationId = 2, PatientId = 2, TestName = "Haemoglobin", Value = "10.1", Flag = "L", ResultedOn = Now.AddHours(-30) });
        f.Bookings.Add(new BookingRow { BookingNo = 8, PatientId = 8, PatientName = "Pat  Eight", Planned = Now.AddDays(10), RequestDate = Now.AddDays(-1) });
        var items = (await Build(f)).Attention.Items;
        Assert.Equal(3, items.Count);
        Assert.Equal(["labs", "labs", "booking"], items.Select(i => i.Kind));   // critical first, then the older result
        Assert.Equal("critical", items[0].Urgency);
        Assert.Equal("1 critical lab result not reviewed", items[0].Title);
        Assert.Contains("Potassium 6.8 (H)", items[0].Detail);
        Assert.Equal("Pat Eight", items[2].PatientName);
        Assert.Equal("normal", items[2].Urgency);
    }

    [Fact]
    public async Task An_unconfirmed_booking_planned_within_two_days_is_high()
    {
        var f = new Fake();
        f.Bookings.Add(new BookingRow { BookingNo = 8, PatientId = 8, Planned = Now.AddHours(30), RequestDate = Now.AddDays(-1) });
        Assert.Equal("high", Assert.Single((await Build(f)).Attention.Items).Urgency);
    }

    [Fact]
    public async Task Cancellations_count_by_reason_and_pre_op_means_a_word_that_starts_with_a_keyword()
    {
        var f = new Fake();
        DisruptionRow Row(string kind, string? reason, int? code = 1) => new() { Kind = kind, PatientId = 1, WhenDate = Now.AddDays(-2), ReasonText = reason, ReasonType = 9, ReasonCode = code };
        f.Disruptions.AddRange([
            Row("Cancelled", "Pre-op labs not done"),
            Row("Rescheduled", "Pre-op labs not done"),
            Row("Rescheduled", "Surgeon unavailable"),           // "unavailable" contains "lab" but is not about labs
            Row("Cancelled", "Anaesthesia assessment pending"),
            Row("Cancelled", null, null),
        ]);
        var s = (await Build(f)).Disruptions;
        Assert.Equal((3, 2, 5, 3), (s.Cancelled, s.Rescheduled, s.Total, s.PreOp));
        Assert.Equal(0.6, s.PreOpShare);
        Assert.Equal("Pre-op labs not done", s.ByReason[0].Reason);
        Assert.Equal((1, 1, 2), (s.ByReason[0].Cancelled, s.ByReason[0].Rescheduled, s.ByReason[0].Total));
        Assert.True(s.ByReason[0].PreOp);
        Assert.False(s.ByReason.Single(r => r.Reason == "Surgeon unavailable").PreOp);
        Assert.Contains(s.Items, i => i.Reason == "No reason recorded" && !i.ReasonRecorded);
    }

    [Fact]
    public async Task No_cancellations_means_no_share()
    {
        var s = (await Build(new Fake())).Disruptions;
        Assert.Equal(0, s.Total);
        Assert.Null(s.PreOpShare);
    }

    [Fact]
    public async Task Booked_against_actual_time_by_surgeon_and_procedure_with_late_starts()
    {
        var f = new Fake();
        var day = new DateTime(2026, 12, 1);
        f.Surgeries.Add(Done(1, day, "08:00", "10:00", "08:30", "10:30", surgeon: "Dr. A"));   // 120 planned, 120 actual, 30 min late
        f.Surgeries.Add(Done(2, day, "11:00", "12:00", "11:05", "12:35", surgeon: "Dr. A"));   // 60 planned, 90 actual, 5 min late
        f.Surgeries.Add(Done(3, day, "14:00", "15:00", "14:00", "14:50", surgeon: "Dr. B"));   // 60 planned, 50 actual, on time
        f.Surgeries.Add(Done(4, day, "bad", "15:00", "16:00", "16:30", surgeon: "Dr. B"));     // planned start unreadable: counted, not averaged
        f.Procedures.AddRange([
            new ProcedureRow { ReservationId = 1, LineItemNo = 2, ProcedureId = "P2", ProcedureName = "Second" },
            new ProcedureRow { ReservationId = 1, LineItemNo = 1, ProcedureId = "P1", ProcedureName = "Hernia repair" },
            new ProcedureRow { ReservationId = 2, LineItemNo = 1, ProcedureId = "P1", ProcedureName = "Hernia repair" },
            new ProcedureRow { ReservationId = 3, LineItemNo = 1, ProcedureId = "P3", ProcedureName = "Appendectomy" },
        ]);
        var t = (await Build(f)).OrTime;

        Assert.Equal(4, t.Overall.Cases);
        Assert.Equal(3, t.Overall.Timed);
        Assert.Equal(80, t.Overall.AvgPlannedMinutes);                 // (120 + 60 + 60) / 3
        Assert.Equal(86.7, t.Overall.AvgActualMinutes);                // (120 + 90 + 50) / 3
        Assert.Equal(6.7, t.Overall.AvgDifferenceMinutes);             // (0 + 30 - 10) / 3
        Assert.Equal((3, 1), (t.Overall.StartsMeasured, t.Overall.LateStarts));   // late: more than 15 min

        var a = t.BySurgeon.Single(g => g.Key == "Dr. A");
        Assert.Equal((2, 90.0, 105.0, 15.0), (a.Cases, a.AvgPlannedMinutes, a.AvgActualMinutes, a.AvgDifferenceMinutes));
        Assert.Equal(1, a.LateStarts);
        var b = t.BySurgeon.Single(g => g.Key == "Dr. B");
        Assert.Equal((2, 1), (b.Cases, b.Timed));

        Assert.Equal(2, t.ByProcedure.Single(g => g.Key == "Hernia repair").Cases);
        Assert.Equal(1, t.ByProcedure.Single(g => g.Key == "Appendectomy").Cases);
        Assert.Equal(1, t.ByProcedure.Single(g => g.Key == "No procedure recorded").Cases);
    }

    [Fact]
    public async Task Surgery_cards_show_planned_against_actual_and_what_is_missing()
    {
        var f = new Fake();
        var s = Done(1, new DateTime(2026, 12, 1), "08:00", "10:00", "08:40", "10:20");
        f.Surgeries.Add(new SurgeryRow
        {
            ReservationId = 1, PatientId = 1, OperationDate = s.OperationDate, TimeStart = s.TimeStart, TimeEnd = s.TimeEnd, ActualStart = s.ActualStart, ActualEnd = s.ActualEnd,
            AnesthesiaType = 2, Asa = "3", Specimens = 2, HistoTotal = 2, HistoBack = 1,
        });
        f.Surgeries.Add(new SurgeryRow { ReservationId = 2, PatientId = 2, OperationDate = s.OperationDate, ActualStart = "09:00", AnesthesiaType = 7, Specimens = 1 });
        var cards = (await Build(f, o => o.AnesthesiaTypes[2] = "Spinal")).Surgeries;

        var c1 = cards.Single(c => c.ReservationId == 1);
        Assert.Equal((120, 100, 40), (c1.PlannedMinutes, c1.ActualMinutes, c1.StartDelayMinutes));
        Assert.Equal(("Spinal", "3", "pending"), (c1.AnesthesiaType, c1.Asa, c1.Histopathology));
        var c2 = cards.Single(c => c.ReservationId == 2);
        Assert.Equal("Type 7", c2.AnesthesiaType);                    // a code without a label is shown as it is
        Assert.Null(c2.PlannedMinutes);
        Assert.Null(c2.ActualMinutes);
        Assert.Equal("no-order", c2.Histopathology);
    }
}
