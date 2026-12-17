namespace OrTracker.Api.His;

/// <summary>An operating room of the hospital (INP_OTMain).</summary>
public sealed class TheatreRow
{
    public int TheatreId { get; init; }
    public string? Name { get; init; }
}

/// <summary>One OR reservation (INP_OTReservation) on the OR book.</summary>
public sealed class OrBookingRow
{
    public int ReservationId { get; init; }
    public int TheatreId { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? TimeEnd { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public int? Status { get; init; }
    public int? ReservationStatus { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public int AdmissionNo { get; init; }
    public int? SurgeonId { get; init; }
    public string? Surgeon { get; init; }
    public string? Anaesthetist { get; init; }
    public int? AnesthesiaType { get; init; }
    public string? Asa { get; init; }
    public bool Emergency { get; init; }
    public string? Procedures { get; init; }
    /// <summary>The procedures' standard OR time, minutes (<see cref="ProcedureStandardTime"/>); null when HIS has none.</summary>
    public int? StandardMinutes { get; init; }
    public string? Remarks { get; init; }
    public DateTime? BookedOn { get; init; }
    public DateTime? ConfirmedOn { get; init; }
}

public interface IOrBookQueries
{
    Task<IReadOnlyList<TheatreRow>> TheatresAsync(DateTime from, DateTime to, CancellationToken ct);
    /// <summary>The reservations in the period; with a doctor, only that doctor's (<see cref="MyPatients"/>).</summary>
    Task<IReadOnlyList<OrBookingRow>> BookingsAsync(DateTime from, DateTime to, int? doctorId, CancellationToken ct);
}

/// <summary>
/// The OR book: the hospital's operating rooms and their reservations by day. Read-only, like everything else.
/// An operating room is an INP_OTMain row of type 1 (not the anaesthesia clinic, OTID 999), or any room other than the clinic
/// with a reservation in the period, so a hospital that types its rooms otherwise still sees them.
/// Reservations of status 5 (superseded by a reschedule) are left out; status 4 (cancelled) is kept and shown as cancelled.
/// </summary>
public sealed class OrBookQueries(HisDb his) : IOrBookQueries
{
    public Task<IReadOnlyList<TheatreRow>> TheatresAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        const string sql = """
            SELECT ot.OTID AS TheatreId, NULLIF(LTRIM(RTRIM(ot.Description)), '') AS Name
            FROM dbo.INP_OTMain ot WITH (NOLOCK)
            WHERE ot.SetupID = @SetupId AND ot.ProjectID = @ProjectId AND ot.OTID <> 999
              AND (ISNULL(ot.OTtype, 1) = 1 OR EXISTS (
                    SELECT 1 FROM dbo.INP_OTReservation o WITH (NOLOCK)
                    WHERE o.SetupID = ot.SetupID AND o.ProjectID = ot.ProjectID AND o.OTID = ot.OTID
                      AND o.OperationDate >= @From AND o.OperationDate < @To AND ISNULL(o.Status, 0) <> 5))
            ORDER BY ot.OTID
            """;
        return his.QueryAsync<TheatreRow>(sql, new { his.SetupId, his.ProjectId, From = from, To = to }, ct);
    }

    public Task<IReadOnlyList<OrBookingRow>> BookingsAsync(DateTime from, DateTime to, int? doctorId, CancellationToken ct)
    {
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var standard = ProcedureStandardTime.Minutes(his.Options, "o.OTReservationID", "o.PrimaryDoctorID");
        // A doctor's book: their reservations only, by the rule every doctor screen uses.
        var mine = doctorId is null ? "" : MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @To");
        var onlyMine = doctorId is null ? "" : "AND o.OTReservationID IN (SELECT OTReservationID FROM mine)";
        var sql = $$"""
            {{mine}}
            SELECT TOP 3000
                   o.OTReservationID AS ReservationId, o.OTID AS TheatreId, o.OperationDate, o.TimeStart, o.TimeEnd,
                   o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd, o.Status, o.ReservationStatus,
                   o.PatientType, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth, ISNULL(o.AdmissionNo, 0) AS AdmissionNo,
                   o.PrimaryDoctorID AS SurgeonId, d.DoctorName AS Surgeon, an.DoctorName AS Anaesthetist,
                   o.AnesthesiaType, o.ASA AS Asa,
                   CAST(CASE WHEN b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   {{procedures}} AS Procedures, {{standard}} AS StandardMinutes,
                   NULLIF(LTRIM(RTRIM(o.Remarks)), '') AS Remarks, o.BookedOn, o.ConfirmedOn
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            OUTER APPLY (
                SELECT TOP 1 doc.DoctorName
                FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
                LEFT JOIN dbo.HIS_Doctor doc WITH (NOLOCK)
                  ON doc.SetupID = t.SetupID AND doc.ProjectID = t.ProjectID AND doc.DoctorID = t.MedicalStaffID
                WHERE t.SetupID = o.SetupID AND t.ProjectID = o.ProjectID AND t.OTReservationID = o.OTReservationID
                  AND t.MedicalStaffType = 2 AND ISNULL(t.IsActive, 1) = 1
                ORDER BY t.LineItemNo
            ) an
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @To
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) <> 5
              {{onlyMine}}
            ORDER BY o.OperationDate, o.OTID, o.TimeStart, o.OTReservationID;
            """;
        return his.QueryAsync<OrBookingRow>(sql, new { his.SetupId, his.ProjectId, From = from, To = to, DoctorId = doctorId ?? 0 }, ct);
    }
}
