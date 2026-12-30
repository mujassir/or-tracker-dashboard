namespace OrTracker.Api.Er;

/// <summary>Says in the log how many ER visits of a period are tied to an OR reservation and by what, so a hospital's log shows where "OR ADT" goes missing.</summary>
public static class ErLinks
{
    public static void Log(ILogger? log, string what, IReadOnlyList<ErFlow> visits)
    {
        if (log is null) return;
        int By(int kind) => visits.Count(v => v.Row.OrLink == kind);
        var tied = visits.Where(v => v.Row.ReservationId is not null).ToList();
        var loose = visits.Where(v => v.Row.ReservationId is null && v.Row.OrNearby is not null).ToList();
        log.LogInformation("ER to OR, {Period}: {Visits} visits, {Admitted} with an admission request, {Tied} tied to an OR reservation (by request {ByRequest}, admission {ByAdmission}, booked in the ER {ByBooking}, OR arrival {ByArrival}); "
            + "{ToOr} went from the ER to the OR; of those tied, {NoArrival} have no OR arrival, room-in or surgery start time in HIS",
            what, visits.Count, visits.Count(v => v.Admitted), tied.Count, By(0), By(1), By(2), By(3), visits.Count(v => v.Outcome == "or"),
            tied.Count(v => v.Row.OrArrivedOn is null && v.Row.OrRoomInOn is null && His.HisTime.Parse(v.Row.OrStart) is null));
        if (loose.Count > 0)
            log.LogWarning("ER to OR, {Period}: {Loose} visits have a surgery of the same patient around them that nothing in HIS ties to the visit. ER visit/OR reservation: {Examples}",
                what, loose.Count, string.Join(", ", loose.Take(10).Select(v => $"{v.Row.AssessmentNo}/{v.Row.OrNearby}")));
    }
}
