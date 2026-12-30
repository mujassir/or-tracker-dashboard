using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.OrBook;

public sealed record Theatre(int TheatreId, string Name, int Bookings);

/// <summary>
/// One reservation placed on the calendar. StartMinute / EndMinute: minutes after midnight of <see cref="Date"/> (planned times),
/// null when HIS has no readable start time (listed apart, as "time not set"). An end past midnight is cut at 1440.
/// Status: booked (not yet confirmed), confirmed, in-progress (surgery started, not ended), done, cancelled.
/// StandardMinutes: the procedures' standard OR time (HIS's needed time); BookedMinutes: the booked slot; OverStandardMinutes: how far the
/// slot passes the standard, when by more than the tolerance (Dashboard:OrStandardToleranceMinutes), else null.
/// </summary>
public sealed record Booking(
    int ReservationId, int TheatreId, DateTime Date, string? Start, string? End, int? StartMinute, int? EndMinute,
    string? ActualStart, string? ActualEnd, string Status, bool Emergency,
    int PatientId, string Mrn, string? PatientName, int? AgeYears, string? Sex, int AdmissionNo,
    int? SurgeonId, string? Surgeon, string? Anaesthetist, string? Anaesthesia, string? Asa, string? Procedures, string? Remarks,
    DateTime? BookedOn, DateTime? ConfirmedOn, int? StandardMinutes, int? BookedMinutes, int? OverStandardMinutes);

/// <summary>The OR book of a period: every room, and the bookings (all, or one doctor's when <see cref="Doctor"/> is set).</summary>
public sealed record OrBookView(string From, string To, OrTracker.Api.Dashboard.DoctorRef? Doctor, IReadOnlyList<Theatre> Theatres, IReadOnlyList<Booking> Bookings);

/// <summary>The OR book: every operating room and its reservations in a period, for the read-only calendar.</summary>
public sealed class OrBookService(IOrBookQueries his, IOptions<JourneyOptions> journey, IOptions<DashboardOptions> dashboard)
{
    /// <summary>The longest period the calendar asks for (a month view and a little).</summary>
    public const int MaxDays = 42;

    private readonly JourneyOptions _j = journey.Value;
    private readonly DashboardOptions _d = dashboard.Value;

    public async Task<OrBookView> BuildAsync(DateOnly from, DateOnly to, DateTime now, CancellationToken ct, DoctorInfo? doctor = null)
    {
        var f = from.ToDateTime(TimeOnly.MinValue);
        var t = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var theatres = his.TheatresAsync(f, t, ct);
        var rows = await his.BookingsAsync(f, t, doctor?.DoctorId, ct);
        var bookings = rows.Select(r => Map(r, now)).ToList();
        var counts = bookings.Where(b => b.Status != "cancelled").GroupBy(b => b.TheatreId).ToDictionary(g => g.Key, g => g.Count());
        var rooms = (await theatres)
            .Select(x => new Theatre(x.TheatreId, Tidy(x.Name) ?? $"OR {x.TheatreId}", counts.GetValueOrDefault(x.TheatreId)))
            .ToList();
        // A booking in a room the room list does not have (a room of another type): the room is shown all the same.
        foreach (var id in bookings.Select(b => b.TheatreId).Distinct().Where(id => rooms.All(r => r.TheatreId != id)).ToList())
            rooms.Add(new Theatre(id, $"OR {id}", counts.GetValueOrDefault(id)));
        var who = doctor is null ? null : new OrTracker.Api.Dashboard.DoctorRef(doctor.DoctorId, doctor.DoctorName);
        return new OrBookView(from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), who, rooms.OrderBy(r => r.TheatreId).ToList(), bookings);
    }

    /// <summary>The surgery is done: HIS has its actual end, or marks the reservation done. Also the Management page's rule.</summary>
    public static bool IsDone(string? actualEnd, int? reservationStatus) => HisTime.Parse(actualEnd) is not null || reservationStatus == 2;

    public static string StatusOf(OrBookingRow r)
    {
        if (r.Status == 4) return "cancelled";
        var started = HisTime.Parse(r.ActualStart) is not null;
        if (IsDone(r.ActualEnd, r.ReservationStatus)) return "done";
        if (started) return "in-progress";
        return r.ConfirmedOn is null ? "booked" : "confirmed";
    }

    private Booking Map(OrBookingRow r, DateTime now)
    {
        var start = HisTime.Parse(r.TimeStart);
        var end = HisTime.Parse(r.TimeEnd);
        int? startMin = start is { } s ? (int)s.TotalMinutes : null;
        int? endMin = null;
        if (startMin is { } sm)
        {
            var em = end is { } e ? (int)e.TotalMinutes : sm + 60; // no end in HIS: an hour, so the block is visible
            if (em <= sm) em = 1440;                               // past midnight
            endMin = Math.Min(em, 1440);
        }
        var booked = HisTime.Minutes(HisTime.Span(r.OperationDate, r.TimeStart, r.TimeEnd));
        var standard = r.StandardMinutes is > 0 ? r.StandardMinutes : null;
        var age = r.DateOfBirth is { } dob ? (int?)Math.Max(0, (int)((now.Date - dob.Date).TotalDays / 365.25)) : null;
        return new Booking(
            r.ReservationId, r.TheatreId, r.OperationDate.Date, HisTime.Text(r.TimeStart), HisTime.Text(r.TimeEnd), startMin, endMin,
            HisTime.Text(r.ActualStart), HisTime.Text(r.ActualEnd), StatusOf(r), r.Emergency,
            r.PatientId, r.PatientId.ToString(CultureInfo.InvariantCulture), Tidy(r.PatientName), age,
            r.Gender switch { 1 => "Male", 2 => "Female", _ => null }, r.AdmissionNo,
            r.SurgeonId, Tidy(r.Surgeon), Tidy(r.Anaesthetist), Anaesthesia(r.AnesthesiaType), Tidy(r.Asa), Lines(r.Procedures),
            HisText.Plain(r.Remarks), r.BookedOn, r.ConfirmedOn,
            standard, booked, ProcedureStandardTime.Over(booked, standard, _d.OrStandardToleranceMinutes));
    }

    private string? Anaesthesia(int? type) =>
        type is not { } t || t == 0 ? null
        : _j.AnesthesiaTypes.TryGetValue(t, out var l) ? l : _d.AnesthesiaTypes.TryGetValue(t, out var l2) ? l2 : $"Type {t}";

    private static string? Tidy(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string? Lines(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : string.Join("\n", s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).Where(x => x is not null));
}
