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
    public int? BookingNo { get; init; }
    public DateTime? BookingRequestDate { get; init; }
    public int? BookingStatus { get; init; }
    public string? BookingDoctor { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public string? Surgeon { get; init; }
    public DateTime? ArrivedOn { get; init; }
    public int? EvalResultCode { get; init; }
    public string? EvalResult { get; init; }
    public DateTime? EvalOn { get; init; }
    public bool HasEvalForm { get; init; }
    public DateTime? OpReportOn { get; init; }
}

public sealed class PatientLabFactRow
{
    public int ReservationId { get; init; }
    public int OrderNo { get; init; }
    public DateTime? OrderDate { get; init; }
    public DateTime? ResultedOn { get; init; }
    public bool HasResult { get; init; }
}

/// <summary>Recovery-room records of a reservation (PACU): any Aldrete score, medication, airway/oxygen or note, and the latest time.</summary>
public sealed class PatientRecoveryRow
{
    public int ReservationId { get; init; }
    public DateTime? LastAt { get; init; }
}

/// <summary>One vital-signs reading of the reservation's admission, on or after the day of surgery.</summary>
public sealed class PatientVitalRow
{
    public int ReservationId { get; init; }
    public DateTime VitalSignDate { get; init; }
    public string? ActualTimeTaken { get; init; }
}

public interface IPatientListQueries
{
    /// <summary>The doctor's reservations in the window; <paramref name="number"/>, when given, keeps only those whose MRN, admission request number or admission number it is.</summary>
    Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct);
    Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    /// <summary>For the Post-Op dot of the patients on the page: their recovery-room records.</summary>
    Task<IReadOnlyList<PatientRecoveryRow>> RecoveryAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    /// <summary>For the Post-Op dot: vitals from the day of surgery on (split at the end of surgery in the service).</summary>
    Task<IReadOnlyList<PatientVitalRow>> VitalsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
}

/// <summary>
/// The doctor's surgical patients for the list screen (issue #3). The list itself is one set-based query;
/// pre-op labs for the stage strip are loaded for the page of reservations and classified in the service
/// against the actual surgery start (same rule as the journey). Stages follow the OR flow (Journey/OrFlow).
/// </summary>
public sealed class PatientListQueries(HisDb his) : IPatientListQueries
{
    public Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct)
    {
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive"
            + (number is null ? "" : " AND (o.PatientID = @Number OR o.AdmissionRequestNo = @Number OR (o.AdmissionNo = @Number AND o.AdmissionNo > 0))")) + $$"""

            SELECT TOP 500
                   o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth,
                   {{procedures}} AS Procedures,
                   ot.Description AS Theatre, o.OperationDate, o.TimeStart,
                   o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaStartTime AS AnesthesiaStart, o.AnesthesiaEndTime AS AnesthesiaEnd,
                   b.SurgeryPriority AS Priority,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.AdmissionRequestDate AS RequestDate,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS RequestingDoctor,
                   o.BookedOn, dbo.fn_GetMemberName(@SetupId, o.BookedBy, 0) AS BookedByName,
                   o.ConfirmedOn, dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy, 0) AS ConfirmedByName,
                   a.DischargeDate,
                   o.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.Status AS BookingStatus,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, b.DoctorID, 0, 0) AS BookingDoctor,
                   a.AdmissionDate, d.DoctorName AS Surgeon, o.ArrivedOn,
                   ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   CAST(CASE WHEN ev.Found = 1 OR EXISTS (
                            SELECT 1 FROM dbo.His_PreAnesthesiaI pa WITH (NOLOCK)
                            WHERE pa.SetupID = o.SetupID AND pa.ProjectID = o.ProjectID AND pa.OTReservationID = o.OTReservationID AND ISNULL(pa.IsActive, 1) = 1)
                        THEN 1 ELSE 0 END AS bit) AS HasEvalForm,
                   rep.CreatedOn AS OpReportOn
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
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            -- Anaesthesia evaluation: on the anaesthesia-clinic reservation (OTID 999) of the same request, else on the surgery's own.
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '') AS Result,
                       COALESCE(e.EvaluatorDate1, e.CreatedOn) AS EvalOn, 1 AS Found
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK)
                  ON e.SetupID = o2.SetupID AND e.ProjectID = o2.ProjectID AND e.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = o.SetupID AND o2.ProjectID = o.ProjectID
                  AND (o2.OTReservationID = o.OTReservationID OR (o2.OTID = 999 AND o2.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0))
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(e.IsActive, 1) = 1
                ORDER BY CASE WHEN o2.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            OUTER APPLY (
                SELECT TOP 1 r2.CreatedOn FROM dbo.HIS_OperationalReport r2 WITH (NOLOCK)
                WHERE r2.SetupID = o.SetupID AND r2.ProjectID = o.ProjectID AND r2.ReservationNo = o.OTReservationID AND ISNULL(r2.IsActive, 1) = 1
                ORDER BY r2.CreatedOn DESC
            ) rep
            WHERE ISNULL(o.Status, 0) NOT IN (4, 5)
            ORDER BY o.OperationDate, o.TimeStart, o.OTReservationID;
            """;
        return his.QueryAsync<PatientListRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive, Number = number }, ct);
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
                   -- Resulted when every test of the order has a result (value or text), as the journey counts it.
                   CAST(CASE WHEN EXISTS (
                           SELECT 1 FROM dbo.LAB_OrderDetail od WITH (NOLOCK)
                           WHERE od.SetupID = om.SetupID AND od.ProjectID = om.ProjectID AND od.OrderNo = om.OrderNo)
                       AND NOT EXISTS (
                           SELECT 1 FROM dbo.LAB_OrderDetail od WITH (NOLOCK)
                           WHERE od.SetupID = om.SetupID AND od.ProjectID = om.ProjectID AND od.OrderNo = om.OrderNo
                             AND NOT EXISTS (SELECT 1 FROM dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                                             WHERE rv.SetupID = od.SetupID AND rv.ProjectID = od.ProjectID AND rv.OrderNo = od.OrderNo
                                               AND rv.OrderLineItemNo = od.LineItemNo AND rv.ResultedOn IS NOT NULL)
                             AND NOT EXISTS (SELECT 1 FROM dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                                             WHERE tb.SetupID = od.SetupID AND tb.ProjectID = od.ProjectID AND tb.OrderNo = od.OrderNo
                                               AND tb.OrderLineItemNo = od.LineItemNo AND tb.ResultedOn IS NOT NULL))
                       THEN 1 ELSE 0 END AS bit) AS HasResult
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN dbo.LAB_OrderMain om WITH (NOLOCK)
              ON om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType AND om.PatientID = o.PatientID
             AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo) AND ISNULL(om.Status, 0) <> 4
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids
            """;
        return his.QueryAsync<PatientLabFactRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }


    public Task<IReadOnlyList<PatientRecoveryRow>> RecoveryAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientRecoveryRow>>([]);
        const string sql = """
            SELECT x.ReservationId, MAX(x.At) AS LastAt
            FROM (
                SELECT a.OTReservationID AS ReservationId, a.CreatedOn AS At FROM dbo.INP_RecoveryRoomAldreteScore a WITH (NOLOCK)
                WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID IN @Ids
                UNION ALL
                SELECT m.OTReservationID, m.MedicationDateTime FROM dbo.INP_RecoveryRoomMedication m WITH (NOLOCK)
                WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.OTReservationID IN @Ids
                UNION ALL
                SELECT w.OTReservationID, NULL FROM dbo.INP_RecoveryRoomAirwayOxygenTherapy w WITH (NOLOCK)
                WHERE w.SetupID = @SetupId AND w.ProjectID = @ProjectId AND w.OTReservationID IN @Ids
                UNION ALL
                SELECT n.OTReservationID, n.CreatedOn FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
                WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID IN @Ids
            ) x
            GROUP BY x.ReservationId;
            """;
        return his.QueryAsync<PatientRecoveryRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }

    public Task<IReadOnlyList<PatientVitalRow>> VitalsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientVitalRow>>([]);
        const string sql = """
            SELECT o.OTReservationID AS ReservationId, v.VitalSignDate, v.ActualTimeTaken
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN dbo.INP_ProgNoteVitalSign v WITH (NOLOCK)
              ON v.SetupID = o.SetupID AND v.ProjectID = o.ProjectID AND v.AdmissionNo = o.AdmissionNo
             AND v.VitalSignDate >= CAST(o.OperationDate AS date)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids AND o.AdmissionNo > 0;
            """;
        return his.QueryAsync<PatientVitalRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }
}
