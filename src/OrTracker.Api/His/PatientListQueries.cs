namespace OrTracker.Api.His;

/// <summary>One of the doctor's surgical patients for the list screen (issue #3).</summary>
public sealed record PatientListRow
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

/// <summary>
/// What the patient list reads only for the rows on the page: names (HIS functions), procedures, the anaesthesia evaluation, the
/// operative note, and the journey header's details. Kept out of the list query so a doctor with many patients does not pay for them all.
/// </summary>
public sealed class PatientDetailRow
{
    public int ReservationId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Procedures { get; init; }
    public string? RequestingDoctor { get; init; }
    public string? BookedByName { get; init; }
    public string? ConfirmedByName { get; init; }
    public string? BookingDoctor { get; init; }
    public int? EvalResultCode { get; init; }
    public string? EvalResult { get; init; }
    public DateTime? EvalOn { get; init; }
    public bool HasEvalForm { get; init; }
    public DateTime? OpReportOn { get; init; }
    public string? Diagnosis { get; init; }
    public string? RoomId { get; init; }
    public string? BedId { get; init; }
    public string? Anaesthetist { get; init; }
    public string? Asa { get; init; }
    public string? Allergies { get; init; }
}

public interface IPatientListQueries
{
    /// <summary>The doctor's reservations in the window; <paramref name="number"/>, when given, keeps only those whose MRN, admission request number or admission number it is.</summary>
    Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct);
    Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    /// <summary>For the patients on the page: names, procedures, evaluation, operative note, diagnosis, ward and bed, anaesthetist, ASA and allergies.</summary>
    Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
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
        // Only plain columns and key joins: what the tabs, filters, sort and paging need. No HIS functions, procedures or
        // per-row lookups here; DetailsAsync reads those for the rows on the page.
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive"
            + (number is null ? "" : " AND (o.PatientID = @Number OR o.AdmissionRequestNo = @Number OR (o.AdmissionNo = @Number AND o.AdmissionNo > 0))")) + """

            SELECT TOP 500
                   o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   ot.Description AS Theatre, o.OperationDate, o.TimeStart,
                   o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaStartTime AS AnesthesiaStart, o.AnesthesiaEndTime AS AnesthesiaEnd,
                   b.SurgeryPriority AS Priority,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.AdmissionRequestDate AS RequestDate, o.BookedOn, o.ConfirmedOn, a.DischargeDate,
                   o.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.Status AS BookingStatus,
                   a.AdmissionDate, d.DoctorName AS Surgeon, o.ArrivedOn
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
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


    public Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientDetailRow>>([]);
        // The same sources as the journey header. Allergies and the evaluation: the anaesthesia forms, on the anaesthesia-clinic
        // reservation (OTID 999) of the same request first, else on the surgery's own.
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var sql = $$"""
            SELECT o.OTReservationID AS ReservationId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth,
                   {{procedures}} AS Procedures,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS RequestingDoctor,
                   dbo.fn_GetMemberName(@SetupId, o.BookedBy, 0) AS BookedByName,
                   dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy, 0) AS ConfirmedByName,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, b.DoctorID, 0, 0) AS BookingDoctor,
                   ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   CAST(CASE WHEN ev.Found = 1 OR pa.Found = 1 THEN 1 ELSE 0 END AS bit) AS HasEvalForm,
                   rep.CreatedOn AS OpReportOn,
                   r.Diagnosis,
                   NULLIF(LTRIM(RTRIM(a.RoomID)), '') AS RoomId, NULLIF(LTRIM(RTRIM(a.BedID)), '') AS BedId,
                   an.DoctorName AS Anaesthetist, NULLIF(LTRIM(RTRIM(o.ASA)), '') AS Asa, pa.Allergies
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            OUTER APPLY (
                SELECT TOP 1 doc.DoctorName
                FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
                LEFT JOIN dbo.HIS_Doctor doc WITH (NOLOCK)
                  ON doc.SetupID = t.SetupID AND doc.ProjectID = t.ProjectID AND doc.DoctorID = t.MedicalStaffID
                WHERE t.SetupID = o.SetupID AND t.ProjectID = o.ProjectID AND t.OTReservationID = o.OTReservationID
                  AND t.MedicalStaffType = 2 AND ISNULL(t.IsActive, 1) = 1
                ORDER BY t.LineItemNo
            ) an
            OUTER APPLY (
                SELECT TOP 1 x.Allergies, 1 AS Found
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaI x WITH (NOLOCK)
                  ON x.SetupID = o2.SetupID AND x.ProjectID = o2.ProjectID AND x.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = o.SetupID AND o2.ProjectID = o.ProjectID
                  AND (o2.OTReservationID = o.OTReservationID OR (o2.OTID = 999 AND o2.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0))
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(x.IsActive, 1) = 1
                ORDER BY CASE WHEN o2.OTID = 999 THEN 0 ELSE 1 END, x.CreatedOn DESC
            ) pa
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
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids;
            """;
        return his.QueryAsync<PatientDetailRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }
}
