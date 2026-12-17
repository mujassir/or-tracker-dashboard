using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.OrBook;

namespace OrTracker.Tests;

/// <summary>The OR book: rooms, where each reservation sits on the calendar, and its status.</summary>
public sealed class OrBookTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 10, 0, 0);
    private static readonly DateOnly Sunday = new(2026, 12, 13);

    private sealed class Fake : IOrBookQueries
    {
        public List<TheatreRow> Theatres { get; } = [new() { TheatreId = 1, Name = "OR 1" }, new() { TheatreId = 2, Name = "  OR   2 " }];
        public List<OrBookingRow> Bookings { get; } = [];
        public int? AskedDoctor { get; private set; }
        public Task<IReadOnlyList<TheatreRow>> TheatresAsync(DateTime from, DateTime to, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TheatreRow>>(Theatres);
        public Task<IReadOnlyList<OrBookingRow>> BookingsAsync(DateTime from, DateTime to, int? doctorId, CancellationToken ct)
        {
            AskedDoctor = doctorId;
            return Task.FromResult<IReadOnlyList<OrBookingRow>>(Bookings);
        }
    }

    private static OrBookingRow Row(int id, int theatre = 1, string? start = "08:00", string? end = "10:30", int? status = 2,
        DateTime? confirmed = null, string? actualStart = null, string? actualEnd = null, int? reservationStatus = 1, int? standard = null) => new()
    {
        ReservationId = id, TheatreId = theatre, OperationDate = new DateTime(2026, 12, 15), TimeStart = start, TimeEnd = end,
        Status = status, ReservationStatus = reservationStatus, ConfirmedOn = confirmed, ActualStart = actualStart, ActualEnd = actualEnd,
        PatientType = 1, PatientId = 300000 + id, PatientName = "Test  Patient", Gender = 2, DateOfBirth = new DateTime(1980, 6, 1),
        SurgeonId = 1001, Surgeon = "Dr. Sara Malik", Procedures = "030101 - Lap chole\r\n\r\n050101 - GA", StandardMinutes = standard,
    };

    private static Task<OrBookView> Build(Fake f, DoctorInfo? doctor = null, DashboardOptions? dashboard = null) =>
        new OrBookService(f, Options.Create(new JourneyOptions { AnesthesiaTypes = { [1] = "General" } }), Options.Create(dashboard ?? new DashboardOptions()))
            .BuildAsync(Sunday, Sunday.AddDays(6), Now, CancellationToken.None, doctor);

    [Fact]
    public async Task Places_each_booking_by_its_planned_times()
    {
        var f = new Fake();
        f.Bookings.Add(Row(1));
        f.Bookings.Add(Row(2, start: "2:30 PM", end: null));   // no end: an hour
        f.Bookings.Add(Row(3, start: "23:00", end: "01:15")); // past midnight: cut at the day's end
        f.Bookings.Add(Row(4, start: null, end: null));       // no time: listed apart
        var v = await Build(f);
        var b = v.Bookings.ToDictionary(x => x.ReservationId);
        Assert.Equal((480, 630), (b[1].StartMinute!.Value, b[1].EndMinute!.Value));
        Assert.Equal((870, 930), (b[2].StartMinute!.Value, b[2].EndMinute!.Value));
        Assert.Equal("14:30", b[2].Start);
        Assert.Equal((1380, 1440), (b[3].StartMinute!.Value, b[3].EndMinute!.Value));
        Assert.Null(b[4].StartMinute);
        Assert.Equal("Test Patient", b[1].PatientName);
        Assert.Equal("030101 - Lap chole\n050101 - GA", b[1].Procedures);
        Assert.Equal(46, b[1].AgeYears);
        Assert.Equal("Female", b[1].Sex);
    }

    [Theory]
    [InlineData(4, null, null, null, 1, "cancelled")]
    [InlineData(2, null, "09:00", "10:00", 1, "done")]
    [InlineData(2, null, null, null, 2, "done")]
    [InlineData(2, null, "09:00", null, 1, "in-progress")]
    [InlineData(2, true, null, null, 1, "confirmed")]
    [InlineData(2, null, null, null, 1, "booked")]
    [InlineData(4, true, "09:00", "10:00", 2, "cancelled")]
    public void Reads_the_status_of_a_reservation(int status, bool? confirmed, string? actualStart, string? actualEnd, int reservationStatus, string expected) =>
        Assert.Equal(expected, OrBookService.StatusOf(Row(1, status: status, confirmed: confirmed == true ? Now : null,
            actualStart: actualStart, actualEnd: actualEnd, reservationStatus: reservationStatus)));

    [Fact]
    public async Task Lists_every_room_with_its_live_bookings_and_a_room_only_bookings_name()
    {
        var f = new Fake();
        f.Bookings.Add(Row(1));
        f.Bookings.Add(Row(2, status: 4)); // cancelled: on the calendar, not counted
        f.Bookings.Add(Row(3, theatre: 7));
        var v = await Build(f);
        Assert.Equal([1, 2, 7], v.Theatres.Select(t => t.TheatreId));
        Assert.Equal(["OR 1", "OR 2", "OR 7"], v.Theatres.Select(t => t.Name));
        Assert.Equal([1, 0, 1], v.Theatres.Select(t => t.Bookings));
        Assert.Equal("2026-12-13", v.From);
        Assert.Equal("2026-12-19", v.To);
    }

    [Fact]
    public async Task A_doctors_book_asks_for_that_doctors_bookings_and_names_the_doctor()
    {
        var f = new Fake();
        f.Bookings.Add(Row(1));
        var all = await Build(f);
        Assert.Null(f.AskedDoctor);
        Assert.Null(all.Doctor);

        var mine = await Build(f, new DoctorInfo { DoctorId = 1001, DoctorName = "Dr. Sara Malik", IsActive = true });
        Assert.Equal(1001, f.AskedDoctor);
        Assert.Equal(1001, mine.Doctor!.DoctorId);
        Assert.Equal([1, 2], mine.Theatres.Select(t => t.TheatreId)); // every room still, for the day's picture
    }

    [Fact]
    public async Task A_booking_longer_than_its_standard_or_time_is_over_standard_past_the_tolerance()
    {
        var f = new Fake();
        f.Bookings.Add(Row(1, start: "08:00", end: "10:30", standard: 90));   // 150 booked: 60 over
        f.Bookings.Add(Row(2, start: "11:00", end: "12:45", standard: 90));   // 105: 15 over, within the 20 min default
        f.Bookings.Add(Row(3, start: "13:00", end: "14:00", standard: null)); // HIS has no standard time
        f.Bookings.Add(Row(4, start: "23:30", end: "01:00", standard: 60));   // past midnight: 90 booked, 30 over
        f.Bookings.Add(Row(5, start: "15:00", end: "16:00", standard: 0));    // 0: no standard time
        var b = (await Build(f)).Bookings.ToDictionary(x => x.ReservationId);
        Assert.Equal((90, 150, 60), (b[1].StandardMinutes!.Value, b[1].BookedMinutes!.Value, b[1].OverStandardMinutes!.Value));
        Assert.Null(b[2].OverStandardMinutes);
        Assert.Equal((null, 60, null), (b[3].StandardMinutes, b[3].BookedMinutes, b[3].OverStandardMinutes));
        Assert.Equal((90, 30), (b[4].BookedMinutes!.Value, b[4].OverStandardMinutes!.Value));
        Assert.Null(b[5].StandardMinutes);

        var strict = (await Build(f, dashboard: new DashboardOptions { OrStandardToleranceMinutes = 0 })).Bookings.Single(x => x.ReservationId == 2);
        Assert.Equal(15, strict.OverStandardMinutes);
    }

    [Theory]
    [InlineData(150, 90, 20, 60)]
    [InlineData(110, 90, 20, null)]  // 20 over: not past the tolerance
    [InlineData(111, 90, 20, 21)]
    [InlineData(91, 90, 0, 1)]
    [InlineData(80, 90, 0, null)]
    [InlineData(150, null, 20, null)]
    [InlineData(null, 90, 20, null)]
    [InlineData(150, 90, -5, 60)]    // a negative tolerance reads as 0
    public void Over_standard_is_the_minutes_past_it_beyond_the_tolerance(int? minutes, int? standard, int tolerance, int? expected) =>
        Assert.Equal(expected, ProcedureStandardTime.Over(minutes, standard, tolerance));
}
