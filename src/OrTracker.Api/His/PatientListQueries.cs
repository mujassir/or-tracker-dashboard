namespace OrTracker.Api.His;

/// <summary>One of the doctor's surgical patients for the list screen (issue #3).</summary>
public sealed class PatientListRow
{
    public int ReservationId { get; init; }
    public int AdmissionRequestNo { get; init; }
    public int AdmissionNo { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Procedures { get; init; }
    public string? Theatre { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public string? AnesthesiaStart { get; init; }
    public string? AnesthesiaEnd { get; init; }
    public int? Priority { get; init; }
    public bool Emergency { get; init; }
    public DateTime? RequestDate { get; init; }
    public string? RequestingDoctor { get; init; }
    public DateTime? BookedOn { get; init; }
    public string? BookedByName { get; init; }
    public DateTime? ConfirmedOn { get; init; }
    public string? ConfirmedByName { get; init; }
    public DateTime? DischargeDate { get; init; }
}

public sealed class PatientLabFactRow
{
    public int ReservationId { get; init; }
    public int OrderNo { get; init; }
    public DateTime? OrderDate { get; init; }
    public DateTime? ResultedOn { get; init; }
    public bool HasResult { get; init; }
}

public sealed class PatientVitalFactRow
{
    public int ReservationId { get; init; }
    public DateTime VitalSignDate { get; init; }
    public string? ActualTimeTaken { get; init; }
    public string? Nurse { get; init; }
}

public interface IPatientListQueries
{
    Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    Task<IReadOnlyList<PatientVitalFactRow>> VitalsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
}

/// <summary>
/// The doctor's surgical patients for the list screen (issue #3). The list itself is one set-based query;
/// labs and vitals for the stage strip are loaded for the page of reservations and classified in the service
/// against the actual surgery start and end (same rule as the journey).
/// </summary>
public sealed class PatientListQueries(HisDb his) : IPatientListQueries
{
    public Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive") + """

            SELECT TOP 500
                   o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth,
                   dbo.fn_INP_GetOTProceduresDescription(@SetupId, @ProjectId, o.OTReservationID) AS Procedures,
                   ot.Description AS Theatre, o.OperationDate, o.TimeStart,
                   o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaStartTime AS AnesthesiaStart, o.AnesthesiaEndTime AS AnesthesiaEnd,
                   b.SurgeryPriority AS Priority,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.AdmissionRequestDate AS RequestDate,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0) AS RequestingDoctor,
                   o.BookedOn, dbo.fn_GetMemberName(@SetupId, o.BookedBy) AS BookedByName,
                   o.ConfirmedOn, dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy) AS ConfirmedByName,
                   a.DischargeDate
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            WHERE ISNULL(o.Status, 0) NOT IN (4, 5)
            ORDER BY o.OperationDate, o.TimeStart, o.OTReservationID;
            """;
        return his.QueryAsync<PatientListRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive }, ct);
    }

    public Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientLabFactRow>>([]);
        const string sql = """
            SELECT o.OTReservationID AS ReservationId, om.OrderNo, om.OrderDate,
                   COALESCE(
                       (SELECT MAX(rv.ResultedOn) FROM dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                         WHERE rv.SetupID = om.SetupID AND rv.ProjectID = om.ProjectID AND rv.OrderNo = om.OrderNo),
                       (SELECT MAX(tb.ResultedOn) FROM dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                         WHERE tb.SetupID = om.SetupID AND tb.ProjectID = om.ProjectID AND tb.OrderNo = om.OrderNo)
                   ) AS ResultedOn,
                   CAST(CASE WHEN EXISTS (
                           SELECT 1 FROM dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                           WHERE rv.SetupID = om.SetupID AND rv.ProjectID = om.ProjectID AND rv.OrderNo = om.OrderNo AND rv.ResultedOn IS NOT NULL)
                       OR EXISTS (
                           SELECT 1 FROM dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                           WHERE tb.SetupID = om.SetupID AND tb.ProjectID = om.ProjectID AND tb.OrderNo = om.OrderNo AND tb.ResultedOn IS NOT NULL)
                       THEN 1 ELSE 0 END AS bit) AS HasResult
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN dbo.LAB_OrderMain om WITH (NOLOCK)
              ON om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType AND om.PatientID = o.PatientID
             AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo) AND ISNULL(om.Status, 0) <> 4
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids
            """;
        return his.QueryAsync<PatientLabFactRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }

    public Task<IReadOnlyList<PatientVitalFactRow>> VitalsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientVitalFactRow>>([]);
        const string sql = """
            SELECT o.OTReservationID AS ReservationId, v.VitalSignDate, v.ActualTimeTaken,
                   dbo.fn_GetMemberName(@SetupId, v.CreatedBy) AS Nurse
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN dbo.INP_ProgNoteVitalSign v WITH (NOLOCK)
              ON v.SetupID = o.SetupID AND v.ProjectID = o.ProjectID AND v.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids
            """;
        return his.QueryAsync<PatientVitalFactRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }
}
