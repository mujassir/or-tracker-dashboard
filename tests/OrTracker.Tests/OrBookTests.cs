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
        public Task<IReadOnlyList<TheatreRow>> TheatresAsync(DateTime from, DateTime to, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TheatreRow>>(Theatres);
        public Task<IReadOnlyList<OrBookingRow>> BookingsAsync(DateTime from, DateTime to, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrBookingRow>>(Bookings);
    }

    private static OrBookingRow Row(int id, int theatre = 1, string? start = "08:00", string? end = "10:30", int? status = 2,
        DateTime? confirmed = null, string? actualStart = null, string? actualEnd = null, int? reservationStatus = 1) => new()
    {
        ReservationId = id, TheatreId = theatre, OperationDate = new DateTime(2026, 12, 15), TimeStart = start, TimeEnd = end,
        Status = status, ReservationStatus = reservationStatus, ConfirmedOn = confirmed, ActualStart = actualStart, ActualEnd = actualEnd,
        PatientType = 1, PatientId = 300000 + id, PatientName = "Test  Patient", Gender = 2, DateOfBirth = new DateTime(1980, 6, 1),
        SurgeonId = 1001, Surgeon = "Dr. Sara Malik", Procedures = "030101 - Lap chole\r\n\r\n050101 - GA",
    };

    private static Task<OrBookView> Build(Fake f) =>
        new OrBookService(f, Options.Create(new JourneyOptions { AnesthesiaTypes = { [1] = "General" } }), Options.Create(new DashboardOptions()))
            .BuildAsync(Sunday, Sunday.AddDays(6), Now, CancellationToken.None);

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
}
