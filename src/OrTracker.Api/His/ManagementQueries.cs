namespace OrTracker.Api.His;

/// <summary>One OR reservation, with only what the Management page counts: no patient, no names of people.</summary>
public sealed class ManagementRow
{
    public int ReservationId { get; init; }
    public int TheatreId { get; init; }
    public string? Theatre { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? TimeEnd { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public int? Status { get; init; }
    public int? ReservationStatus { get; init; }
    public int? SurgeonId { get; init; }
    public bool Emergency { get; init; }
    public DateTime? RequestDate { get; init; }
    /// <summary>The latest reason on a cancelled reservation (STP_Parameter type and code, and its text).</summary>
    public int? ReasonType { get; init; }
    public int? ReasonCode { get; init; }
    public string? ReasonText { get; init; }
    /// <summary>When the reason was entered: the cancellation, as HIS asks for the reason on cancelling.</summary>
    public DateTime? CancelledOn { get; init; }
}

/// <summary>A doctor's speciality: the first active one, as on the other pages.</summary>
public sealed class DoctorSpecialtyRow
{
    public int DoctorId { get; init; }
    public int SpecialtyId { get; init; }
    public string? Specialty { get; init; }
}

/// <summary>What HIS holds of a reservation's safety checks. A reservation with none of the forms has no row.</summary>
public sealed class SafetyRow
{
    public int ReservationId { get; init; }
    public bool SurgeonSigned { get; init; }
    public bool AnaesthetistSigned { get; init; }
    /// <summary>The latest surgical site infection form: antibiotic given, not given, or null when neither is ticked or there is no form.</summary>
    public bool? AntibioticGiven { get; init; }
    public DateTime? AntibioticAt { get; init; }
    /// <summary>The pre-induction form's surgery start: the incision when the reservation has no actual start, as on the journey.</summary>
    public DateTime? SurgeryStart { get; init; }
    public DateTime? RoomIn { get; init; }
    public DateTime? RoomOut { get; init; }
    /// <summary>The Aldrete score on leaving recovery (the recovery note's, else the last round's), as on the journey.</summary>
    public int? RecoveryScore { get; init; }
    public DateTime? DischargeDate { get; init; }
}

public interface IManagementQueries
{
    Task<IReadOnlyList<SafetyRow>> SafetyAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<ManagementRow>> ReservationsAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<DoctorSpecialtyRow>> SpecialtiesAsync(CancellationToken ct);
}

/// <summary>
/// Every OR reservation of the hospital in a period, for the Management page. The reservations are the OR Book's: theatre 0 and 999 (the
/// anaesthesia clinic) and status 5 (superseded by a reschedule) are left out; status 4 is cancelled. Unlike the OR Book there is no row
/// limit and no HIS function per row, so a long period can be read.
/// </summary>
public sealed class ManagementQueries(HisDb his) : IManagementQueries
{
    public Task<IReadOnlyList<ManagementRow>> ReservationsAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT o.OTReservationID AS ReservationId, o.OTID AS TheatreId, NULLIF(LTRIM(RTRIM(ot.Description)), '') AS Theatre,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.Status, o.ReservationStatus, o.PrimaryDoctorID AS SurgeonId,
                   CAST(CASE WHEN b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.AdmissionRequestDate AS RequestDate,
                   rs.ParameterType AS ReasonType, rs.ParameterCode AS ReasonCode, NULLIF(LTRIM(RTRIM(rs.Description)), '') AS ReasonText, rs.CreatedOn AS CancelledOn
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0
            OUTER APPLY (
                SELECT TOP 1 x.ParameterType, x.ParameterCode, x.CreatedOn, p.Description
                FROM dbo.INP_OTReservationReason x WITH (NOLOCK)
                LEFT JOIN dbo.STP_Parameter p WITH (NOLOCK)
                  ON p.SetupID = x.SetupID AND p.ParameterType = x.ParameterType AND p.ParameterCode = x.ParameterCode
                WHERE o.Status = 4 AND x.SetupID = o.SetupID AND x.ProjectID = o.ProjectID AND x.ReservationNo = o.OTReservationID
                  AND ISNULL(x.IsActive, 1) = 1
                ORDER BY x.CreatedOn DESC
            ) rs
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) <> 5
            """;
        return his.QueryAsync<ManagementRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>The WHO sign-in, antibiotic, pre-induction and recovery forms and the discharge of the period's surgeries, by the journey's rules.
    /// Each table is read once, by its own key.</summary>
    public Task<IReadOnlyList<SafetyRow>> SafetyAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SET NOCOUNT ON;

            SELECT o.OTReservationID, MAX(o.AdmissionNo) AS AdmissionNo
            INTO #o
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) NOT IN (4, 5)
            GROUP BY o.OTReservationID;
            CREATE CLUSTERED INDEX ix ON #o (OTReservationID);

            SELECT s.OTReservationID, MAX(s.DoctorVerifyOn) AS DoctorVerifyOn, MAX(s.AnesthtistVerifyOn) AS AnesthtistVerifyOn
            INTO #sf
            FROM dbo.INP_SurgicalSafetyCheckList s WITH (NOLOCK)
            JOIN #o o ON s.OTReservationID = o.OTReservationID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId
            GROUP BY s.OTReservationID;

            SELECT s.OTReservationID, s.PreOpAntibioticYes, s.PreOpAntibioticNo, s.PreOpAntibioticTime,
                   ROW_NUMBER() OVER (PARTITION BY s.OTReservationID ORDER BY s.TransactionDate DESC, s.TransactionNo DESC) AS N
            INTO #ab
            FROM dbo.INP_SurgicalSiteInfection s WITH (NOLOCK)
            JOIN #o o ON s.OTReservationID = o.OTReservationID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId;

            SELECT p.OTReservationID, p.SurgeryStartTime, p.RoomInTime, p.RoomOutTime, ROW_NUMBER() OVER (PARTITION BY p.OTReservationID ORDER BY p.CreatedOn DESC) AS N
            INTO #pi
            FROM dbo.HIS_AnesthesiaPreInduction p WITH (NOLOCK)
            JOIN #o o ON p.OTReservationID = o.OTReservationID
            WHERE p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND ISNULL(p.IsActive, 1) = 1;

            SELECT n.OTReservationID, CAST(n.DischargeAldreteScore AS int) AS Score,
                   ROW_NUMBER() OVER (PARTITION BY n.OTReservationID ORDER BY n.CreatedOn DESC) AS N
            INTO #rn
            FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
            JOIN #o o ON n.OTReservationID = o.OTReservationID
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.DischargeAldreteScore IS NOT NULL;

            SELECT s.OTReservationID, SUM(CAST(s.Score AS int)) AS Score,
                   ROW_NUMBER() OVER (PARTITION BY s.OTReservationID ORDER BY s.LineItemNo DESC) AS N
            INTO #al
            FROM dbo.INP_RecoveryRoomAldreteScore s WITH (NOLOCK)
            JOIN #o o ON s.OTReservationID = o.OTReservationID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId
            GROUP BY s.OTReservationID, s.LineItemNo;

            SELECT o.OTReservationID AS ReservationId,
                   CAST(CASE WHEN sf.DoctorVerifyOn IS NULL THEN 0 ELSE 1 END AS bit) AS SurgeonSigned,
                   CAST(CASE WHEN sf.AnesthtistVerifyOn IS NULL THEN 0 ELSE 1 END AS bit) AS AnaesthetistSigned,
                   CAST(CASE WHEN ab.PreOpAntibioticYes = 1 THEN 1 WHEN ab.PreOpAntibioticNo = 1 THEN 0 END AS bit) AS AntibioticGiven,
                   ab.PreOpAntibioticTime AS AntibioticAt, pin.SurgeryStartTime AS SurgeryStart,
                   pin.RoomInTime AS RoomIn, pin.RoomOutTime AS RoomOut, COALESCE(rn.Score, al.Score) AS RecoveryScore, a.DischargeDate
            FROM #o o
            LEFT JOIN #sf sf ON sf.OTReservationID = o.OTReservationID
            LEFT JOIN #ab ab ON ab.OTReservationID = o.OTReservationID AND ab.N = 1
            LEFT JOIN #pi pin ON pin.OTReservationID = o.OTReservationID AND pin.N = 1
            LEFT JOIN #rn rn ON rn.OTReservationID = o.OTReservationID AND rn.N = 1
            LEFT JOIN #al al ON al.OTReservationID = o.OTReservationID AND al.N = 1
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            WHERE sf.OTReservationID IS NOT NULL OR ab.OTReservationID IS NOT NULL OR pin.OTReservationID IS NOT NULL
               OR rn.OTReservationID IS NOT NULL OR al.OTReservationID IS NOT NULL OR a.AdmissionNo IS NOT NULL;
            """;
        return his.QueryAsync<SafetyRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive }, ct);
    }

    public Task<IReadOnlyList<DoctorSpecialtyRow>> SpecialtiesAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT s.DoctorID AS DoctorId, s.SpecialityID AS SpecialtyId, NULLIF(LTRIM(RTRIM(sp.Description)), '') AS Specialty
            FROM dbo.HIS_DoctorSpeciality s WITH (NOLOCK)
            LEFT JOIN dbo.STP_Parameter sp WITH (NOLOCK)
              ON sp.SetupID = @SetupId AND sp.ParameterGroup = 1 AND sp.ParameterType = 10 AND sp.ParameterCode = s.SpecialityID AND sp.IsActive = 1
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.IsActive = 1
            """;
        return his.QueryAsync<DoctorSpecialtyRow>(sql, new { his.SetupId, his.ProjectId }, ct);
    }
}
