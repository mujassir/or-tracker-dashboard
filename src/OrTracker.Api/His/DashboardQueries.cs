namespace OrTracker.Api.His;

// ── Rows as HIS gives them. Times that HIS keeps as text stay text here; DashboardService reads them with HisTime. ──

public sealed class SurgeryRow
{
    public int ReservationId { get; init; }
    public int AdmissionRequestNo { get; init; }
    public int AdmissionNo { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? TimeEnd { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public int? AnesthesiaType { get; init; }
    public string? Asa { get; init; }
    public int Status { get; init; }
    public string? Theatre { get; init; }
    public int SurgeonId { get; init; }
    public string? Surgeon { get; init; }
    public string? BloodLoss { get; init; }
    public string? Complications { get; init; }
    public int Specimens { get; init; }
    public int HistoTotal { get; init; }
    public int HistoBack { get; init; }
}

public sealed class UpcomingRow
{
    public int ReservationId { get; init; }
    public int AdmissionNo { get; init; }
    public int PatientId { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public bool HasPreAnaesthesia { get; init; }
    public bool ChecklistSigned { get; init; }
    public bool LabsOrdered { get; init; }
    public bool LabsResulted { get; init; }
    /// <summary>The anaesthesia evaluation's result and its HIS label (to see an unfit patient).</summary>
    public int? EvalResultCode { get; init; }
    public string? EvalResult { get; init; }
}

public sealed class BookingRow
{
    public int BookingNo { get; init; }
    public int AdmissionRequestNo { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public DateTime? Planned { get; init; }
    public DateTime? RequestDate { get; init; }
    public int? Priority { get; init; }
    public int Status { get; init; }
}

public sealed class LabAlertRow
{
    public int ReservationId { get; init; }
    public int AdmissionNo { get; init; }
    public int PatientId { get; init; }
    public int OrderNo { get; init; }
    public string? TestName { get; init; }
    public string? Value { get; init; }
    public string? Range { get; init; }
    public string? Flag { get; init; }
    public bool Critical { get; init; }
    public DateTime? ResultedOn { get; init; }
}

public sealed class VitalRow
{
    public int AdmissionNo { get; init; }
    public DateTime VitalSignDate { get; init; }
    public string? ActualTimeTaken { get; init; }
    public int? Systolic { get; init; }
    public int? Diastolic { get; init; }
    public int? Pulse { get; init; }
    public double? Temperature { get; init; }
    public int? Spo2 { get; init; }
    public int? Hews { get; init; }
}

public sealed class DisruptionRow
{
    public string Kind { get; init; } = "";
    public int? ReservationId { get; init; }
    public int? BookingNo { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public DateTime WhenDate { get; init; }
    public int? ReasonType { get; init; }
    public int? ReasonCode { get; init; }
    public string? ReasonText { get; init; }
}

public sealed class ReservationInfoRow
{
    public int ReservationId { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public string? Procedures { get; init; }
}

public sealed class ProcedureRow
{
    public int ReservationId { get; init; }
    public int LineItemNo { get; init; }
    public string ProcedureId { get; init; } = "";
    public string? ProcedureName { get; init; }
}

public sealed class DoctorInfo
{
    public int DoctorId { get; init; }
    public string DoctorName { get; init; } = "";
    public bool IsActive { get; init; }
}

/// <summary>
/// What the doctor dashboard reads from HIS (issue #1, "Dashboard widgets"). Every query is a read-only SELECT with NOLOCK, filtered by
/// SetupID and ProjectID, and by "my patients" (<see cref="MyPatients"/>). No HIS procedure gives these, so they are custom queries;
/// where a HIS function exists (names, procedures) it is used, and only on the rows that are shown.
///
/// INP_OTReservation.Status: 4 cancelled and 5 excluded (as the other queries here read it).
/// INP_OTBookingRequest.Status: 79 requested, 2 active, 4 cancelled, 42 confirmed, 5 excluded (from INP_GetORJourneySummary).
/// </summary>
public interface IDashboardQueries
{
    Task<DoctorInfo?> FindDoctorAsync(int doctorId, CancellationToken ct);
    Task<IReadOnlyList<SurgeryRow>> SurgeriesAsync(int doctorId, DateTime from, DateTime toExclusive, int top, CancellationToken ct);
    Task<IReadOnlyList<SurgeryRow>> SurgeryTimesAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<UpcomingRow>> UpcomingAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<BookingRow>> UnconfirmedBookingsAsync(int doctorId, DateTime since, CancellationToken ct);
    Task<IReadOnlyList<LabAlertRow>> UnreviewedLabsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<VitalRow>> VitalsAsync(IReadOnlyCollection<int> admissionNos, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<DisruptionRow>> DisruptionsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<ReservationInfoRow>> ReservationInfoAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    Task<IReadOnlyList<ProcedureRow>> ProceduresAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
}

public sealed class DashboardQueries(HisDb his) : IDashboardQueries
{
    public async Task<DoctorInfo?> FindDoctorAsync(int doctorId, CancellationToken ct)
    {
        const string sql = """
            SELECT d.DoctorID AS DoctorId, d.DoctorName, CAST(d.IsActive AS bit) AS IsActive
            FROM dbo.HIS_Doctor d WITH (NOLOCK)
            WHERE d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.DoctorID = @DoctorId AND ISNULL(d.IsDoctorDummy, 0) = 0
            """;
        return (await his.QueryAsync<DoctorInfo>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId }, ct)).FirstOrDefault();
    }

    /// <summary>
    /// The latest <paramref name="top"/> surgeries that took place (actual start recorded, not cancelled) on the doctor's patients,
    /// with everything the summary cards show (specimens, histopathology, operative report): only for the cards shown.
    /// </summary>
    public Task<IReadOnlyList<SurgeryRow>> SurgeriesAsync(int doctorId, DateTime from, DateTime toExclusive, int top, CancellationToken ct)
    {
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive") + """

            SELECT TOP (@Top)
                   o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaType, o.ASA AS Asa, o.Status, ot.Description AS Theatre,
                   o.PrimaryDoctorID AS SurgeonId, d.DoctorName AS Surgeon,
                   rep.BloodLossDetail AS BloodLoss, rep.ComplicationDetail AS Complications,
                   (SELECT COUNT(*) FROM dbo.INP_OTSpecimen sp WITH (NOLOCK)
                     WHERE sp.SetupID = o.SetupID AND sp.ProjectID = o.ProjectID AND sp.OTReservationID = o.OTReservationID) AS Specimens,
                   ISNULL(h.Total, 0) AS HistoTotal, ISNULL(h.Back, 0) AS HistoBack
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            LEFT JOIN dbo.HIS_OperationalReport rep WITH (NOLOCK)
              ON rep.SetupID = o.SetupID AND rep.ProjectID = o.ProjectID AND rep.ReservationNo = o.OTReservationID
            OUTER APPLY (
                -- Histopathology: a text result with a histopathology barcode, on a lab order from the day of surgery on.
                SELECT COUNT(*) AS Total, SUM(CASE WHEN tb.ResultedOn IS NOT NULL THEN 1 ELSE 0 END) AS Back
                FROM dbo.LAB_OrderMain om WITH (NOLOCK)
                JOIN dbo.LAB_ResultTextBased tb WITH (NOLOCK) ON tb.SetupID = om.SetupID AND tb.ProjectID = om.ProjectID AND tb.OrderNo = om.OrderNo
                WHERE om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType AND om.PatientID = o.PatientID
                  AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo)
                  AND om.OrderDate >= o.OperationDate AND om.OrderDate < DATEADD(day, 90, o.OperationDate)
                  AND ISNULL(tb.HistopathBarcodeNo, '') <> ''
            ) h
            WHERE ISNULL(o.Status, 0) NOT IN (4, 5) AND ISNULL(o.ActualSugeryStartTime, '') <> ''
            ORDER BY o.OperationDate DESC, o.OTReservationID DESC;
            """;
        return his.QueryAsync<SurgeryRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive, Top = top }, ct);
    }

    /// <summary>
    /// The surgeries that took place in a period, with their planned and actual times and surgeon only: for OR time and recovery,
    /// without the per-surgery lookups the cards need.
    /// </summary>
    public Task<IReadOnlyList<SurgeryRow>> SurgeryTimesAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive") + """

            SELECT TOP 2000
                   o.OTReservationID AS ReservationId, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.PrimaryDoctorID AS SurgeonId, d.DoctorName AS Surgeon
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            WHERE ISNULL(o.Status, 0) NOT IN (4, 5) AND ISNULL(o.ActualSugeryStartTime, '') <> ''
            ORDER BY o.OperationDate DESC, o.OTReservationID DESC;
            """;
        return his.QueryAsync<SurgeryRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>Surgeries still to happen, and what is ready for them: pre-anaesthesia assessment, pre-op checklist, pre-op labs.</summary>
    public Task<IReadOnlyList<UpcomingRow>> UpcomingAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive") + """

            SELECT o.OTReservationID AS ReservationId, o.AdmissionNo, o.PatientID AS PatientId, o.OperationDate, o.TimeStart,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.His_PreAnesthesiaI p WITH (NOLOCK)
                                           WHERE p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.OTReservationID = o.OTReservationID
                                             AND ISNULL(p.IsActive, 1) = 1) THEN 1 ELSE 0 END AS bit) AS HasPreAnaesthesia,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.HIS_PreOperativeCheckList c WITH (NOLOCK)
                                           WHERE c.SetupID = o.SetupID AND c.ProjectID = o.ProjectID AND c.OTReservationID = o.OTReservationID
                                             AND ISNULL(c.IsActive, 1) = 1 AND c.EndorsedOn IS NOT NULL) THEN 1 ELSE 0 END AS bit) AS ChecklistSigned,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.LAB_OrderMain om WITH (NOLOCK)
                                           WHERE om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType
                                             AND om.PatientID = o.PatientID AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo)
                                             AND om.OrderDate >= DATEADD(day, -14, o.OperationDate) AND om.OrderDate < DATEADD(day, 1, o.OperationDate)
                                             AND ISNULL(om.Status, 0) <> 4) THEN 1 ELSE 0 END AS bit) AS LabsOrdered,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.LAB_OrderMain om WITH (NOLOCK)
                                           WHERE om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType
                                             AND om.PatientID = o.PatientID AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo)
                                             AND om.OrderDate >= DATEADD(day, -14, o.OperationDate) AND om.OrderDate < DATEADD(day, 1, o.OperationDate)
                                             AND (EXISTS (SELECT 1 FROM dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                                                           WHERE rv.SetupID = om.SetupID AND rv.ProjectID = om.ProjectID AND rv.OrderNo = om.OrderNo
                                                             AND rv.ResultedOn IS NOT NULL)
                                                  OR EXISTS (SELECT 1 FROM dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                                                              WHERE tb.SetupID = om.SetupID AND tb.ProjectID = om.ProjectID AND tb.OrderNo = om.OrderNo
                                                                AND tb.ResultedOn IS NOT NULL))) THEN 1 ELSE 0 END AS bit) AS LabsResulted,
                   ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            -- The anaesthesia evaluation: on the anaesthesia-clinic reservation (OTID 999) of the same request first, else on the surgery's own.
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '') AS Result
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK)
                  ON e.SetupID = o2.SetupID AND e.ProjectID = o2.ProjectID AND e.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = o.SetupID AND o2.ProjectID = o.ProjectID
                  AND (o2.OTReservationID = o.OTReservationID OR (o2.OTID = 999 AND o2.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0))
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(e.IsActive, 1) = 1
                ORDER BY CASE WHEN o2.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            WHERE ISNULL(o.Status, 0) NOT IN (4, 5) AND ISNULL(o.ActualSugeryStartTime, '') = ''
            ORDER BY o.OperationDate, o.TimeStart;
            """;
        return his.QueryAsync<UpcomingRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>OR booking requests that have no confirmed reservation (booking requests that are not cancelled or excluded).</summary>
    public Task<IReadOnlyList<BookingRow>> UnconfirmedBookingsAsync(int doctorId, DateTime since, CancellationToken ct)
    {
        var sql = $"""
            SELECT x.*, dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, x.PatientType, x.PatientId, 0, 0) AS PatientName
            FROM (
                SELECT TOP 100 b.OTBookingRequestNo AS BookingNo, b.AdmissionRequestNo, b.PatientType, b.PatientID AS PatientId,
                       b.PlannedSurgeryDateTime AS Planned, b.RequestDate, b.SurgeryPriority AS Priority, b.Status
                FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId AND ISNULL(b.Status, 0) NOT IN (4, 5)
                  -- Not COALESCE(...) >= @Since: written out, each date can use an index.
                  AND (b.PlannedSurgeryDateTime >= @Since OR (b.PlannedSurgeryDateTime IS NULL AND b.RequestDate >= @Since))
                  AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTReservation o WITH (NOLOCK)
                                   WHERE o.SetupID = b.SetupID AND o.ProjectID = b.ProjectID AND o.OTBookingRequestNo = b.OTBookingRequestNo
                                     AND o.ConfirmedOn IS NOT NULL AND ISNULL(o.Status, 0) NOT IN (4, 5))
                  AND {MyPatients.BookingCondition}
                ORDER BY b.PlannedSurgeryDateTime
            ) x
            ORDER BY x.Planned;
            """;
        return his.QueryAsync<BookingRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, Since = since }, ct);
    }

    /// <summary>
    /// Abnormal or critical results that the doctor has not reviewed (ReviewedOn is null), on the doctor's patients: value-based results
    /// with a flag, and critical text results. A result belongs to the reservation whose surgery date is nearest to its order.
    /// </summary>
    public Task<IReadOnlyList<LabAlertRow>> UnreviewedLabsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        // The surgeries of the period, as the patient list has them (not cancelled); their lab orders from 30 days before surgery on.
        var sql = MyPatients.Cte("o.OperationDate >= @From AND o.OperationDate < @ToExclusive AND ISNULL(o.Status, 0) NOT IN (4, 5)") + """
            ,
            val AS (
                SELECT o.OTReservationID AS ReservationId, o.AdmissionNo, o.PatientID AS PatientId, om.OrderNo, rv.TestID,
                       CAST(rv.ResultValue AS nvarchar(100)) AS Value, rv.ReferenceRange AS [Range], rv.ResultValueFlag AS Flag,
                       CAST(CASE WHEN ISNULL(rv.ResultCriticalFlag, '') <> '' THEN 1 ELSE 0 END AS bit) AS Critical, rv.ResultedOn,
                       ROW_NUMBER() OVER (PARTITION BY rv.OrderNo, rv.OrderLineItemNo, rv.LineItemNo
                                          ORDER BY ABS(DATEDIFF(day, o.OperationDate, om.OrderDate)), o.OTReservationID) AS rn
                FROM mine m
                JOIN dbo.INP_OTReservation o WITH (NOLOCK)
                  ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
                JOIN dbo.LAB_OrderMain om WITH (NOLOCK)
                  ON om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType AND om.PatientID = o.PatientID
                 AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo) AND om.OrderDate >= DATEADD(day, -30, o.OperationDate)
                JOIN dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                  ON rv.SetupID = om.SetupID AND rv.ProjectID = om.ProjectID AND rv.OrderNo = om.OrderNo
                WHERE rv.ReviewedOn IS NULL AND rv.ResultedOn IS NOT NULL
                  AND (ISNULL(rv.ResultCriticalFlag, '') <> '' OR ISNULL(rv.ResultValueFlag, '') <> '')
            ),
            txt AS (
                SELECT o.OTReservationID AS ReservationId, o.AdmissionNo, o.PatientID AS PatientId, om.OrderNo, tb.TestID,
                       CAST(LEFT(CAST(tb.ResultData AS nvarchar(max)), 100) AS nvarchar(100)) AS Value, CAST(NULL AS varchar(30)) AS [Range],
                       CAST(NULL AS char(1)) AS Flag, CAST(1 AS bit) AS Critical, tb.ResultedOn,
                       ROW_NUMBER() OVER (PARTITION BY tb.OrderNo, tb.OrderLineItemNo, tb.LineItemNo
                                          ORDER BY ABS(DATEDIFF(day, o.OperationDate, om.OrderDate)), o.OTReservationID) AS rn
                FROM mine m
                JOIN dbo.INP_OTReservation o WITH (NOLOCK)
                  ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
                JOIN dbo.LAB_OrderMain om WITH (NOLOCK)
                  ON om.SetupID = o.SetupID AND om.ProjectID = o.ProjectID AND om.PatientType = o.PatientType AND om.PatientID = o.PatientID
                 AND ISNULL(om.AdmissionNo, 0) IN (0, o.AdmissionNo) AND om.OrderDate >= DATEADD(day, -30, o.OperationDate)
                JOIN dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                  ON tb.SetupID = om.SetupID AND tb.ProjectID = om.ProjectID AND tb.OrderNo = om.OrderNo
                WHERE tb.ReviewedOn IS NULL AND tb.ResultedOn IS NOT NULL AND tb.IsCritical = 1
            )
            SELECT TOP 500 u.ReservationId, u.AdmissionNo, u.PatientId, u.OrderNo, t.Description AS TestName,
                   u.Value, u.[Range], u.Flag, u.Critical, u.ResultedOn
            FROM (SELECT * FROM val WHERE rn = 1 UNION ALL SELECT * FROM txt WHERE rn = 1) u
            LEFT JOIN dbo.LAB_TestMain t WITH (NOLOCK) ON t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.TestID = u.TestID
            ORDER BY u.Critical DESC, u.ResultedOn DESC;
            """;
        return his.QueryAsync<LabAlertRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>
    /// Vitals of inpatients in a time window, by admission (never a scan of the vitals table).
    /// </summary>
    public Task<IReadOnlyList<VitalRow>> VitalsAsync(IReadOnlyCollection<int> admissionNos, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        if (admissionNos.Count == 0) return Task.FromResult<IReadOnlyList<VitalRow>>([]);
        const string sql = """
            SELECT v.AdmissionNo, v.VitalSignDate, v.ActualTimeTaken,
                   v.BloodPressureHigher AS Systolic, v.BloodPressureLower AS Diastolic, v.PulseBeatPerMinute AS Pulse,
                   v.TemperatureCelcius AS Temperature, v.SAO2 AS Spo2, v.HEWSScore AS Hews
            FROM dbo.INP_ProgNoteVitalSign v WITH (NOLOCK)
            WHERE v.SetupID = @SetupId AND v.ProjectID = @ProjectId AND v.AdmissionNo IN @AdmissionNos
              AND v.VitalSignDate >= @From AND v.VitalSignDate < @ToExclusive
            ORDER BY v.AdmissionNo, v.VitalSignDate, v.LineItemNo;
            """;
        return his.QueryAsync<VitalRow>(sql, new { his.SetupId, his.ProjectId, AdmissionNos = admissionNos, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>
    /// Cancelled and rescheduled surgeries of the doctor's patients in a period, with the reason as HIS gives it.
    /// Cancelled: reservations with Status 4 whose surgery date is in the period, and cancelled booking requests that never got a reservation.
    /// Rescheduled: reservations whose RescheduledOn is in the period.
    /// The reason is the one on INP_OTReservationReason; its text is in STP_Parameter.
    /// </summary>
    public Task<IReadOnlyList<DisruptionRow>> DisruptionsAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        // Both kinds bounded by the operation date (an index on it applies): a surgery rescheduled in the period is moved to a
        // date after it, and one rescheduled to more than 60 days before the period is not looked for.
        var sql = MyPatients.Cte("o.OperationDate >= DATEADD(day, -60, @From) AND ((o.OperationDate >= @From AND o.OperationDate < @ToExclusive) OR (o.RescheduledOn >= @From AND o.RescheduledOn < @ToExclusive))") + $"""
            ,
            res AS (
                SELECT o.OTReservationID, o.Status, o.OperationDate, o.RescheduledOn, o.PatientType, o.PatientID,
                       rs.ParameterType, rs.ParameterCode, rs.Description
                FROM mine m
                JOIN dbo.INP_OTReservation o WITH (NOLOCK)
                  ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
                OUTER APPLY (
                    SELECT TOP 1 r.ParameterType, r.ParameterCode, p.Description
                    FROM dbo.INP_OTReservationReason r WITH (NOLOCK)
                    LEFT JOIN dbo.STP_Parameter p WITH (NOLOCK)
                      ON p.SetupID = r.SetupID AND p.ParameterType = r.ParameterType AND p.ParameterCode = r.ParameterCode
                    WHERE r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.ReservationNo = o.OTReservationID AND ISNULL(r.IsActive, 1) = 1
                    ORDER BY r.CreatedOn DESC
                ) rs
            ),
            ev AS (
                SELECT 'Cancelled' AS Kind, OTReservationID AS ReservationId, CAST(NULL AS int) AS BookingNo, PatientType, PatientID AS PatientId,
                       OperationDate AS WhenDate, ParameterType AS ReasonType, ParameterCode AS ReasonCode, Description AS ReasonText
                FROM res
                WHERE Status = 4 AND OperationDate >= @From AND OperationDate < @ToExclusive
                UNION ALL
                SELECT 'Rescheduled', OTReservationID, NULL, PatientType, PatientID, RescheduledOn, ParameterType, ParameterCode, Description
                FROM res
                WHERE RescheduledOn >= @From AND RescheduledOn < @ToExclusive
                UNION ALL
                -- A booking request that was cancelled before it ever became a reservation.
                SELECT 'Cancelled', NULL, b.OTBookingRequestNo, b.PatientType, b.PatientID, b.PlannedSurgeryDateTime, NULL, NULL, NULL
                FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId AND b.Status = 4
                  AND b.PlannedSurgeryDateTime >= @From AND b.PlannedSurgeryDateTime < @ToExclusive
                  AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                                   WHERE o2.SetupID = b.SetupID AND o2.ProjectID = b.ProjectID AND o2.OTBookingRequestNo = b.OTBookingRequestNo)
                  AND {MyPatients.BookingCondition}
            )
            SELECT TOP 1000 e.Kind, e.ReservationId, e.BookingNo, e.PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, e.PatientType, e.PatientId, 0, 0) AS PatientName,
                   e.WhenDate, e.ReasonType, e.ReasonCode, e.ReasonText
            FROM ev e
            ORDER BY e.WhenDate DESC;
            """;
        return his.QueryAsync<DisruptionRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>Patient name (HIS function) and surgical procedures of the reservations that are shown.</summary>
    public Task<IReadOnlyList<ReservationInfoRow>> ReservationInfoAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<ReservationInfoRow>>([]);
        var sql = $$"""
            SELECT o.OTReservationID AS ReservationId, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   {{SurgicalProcedures.Lines(his.Options, "o.OTReservationID")}} AS Procedures
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids;
            """;
        return his.QueryAsync<ReservationInfoRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }

    /// <summary>The surgical procedures of reservations, in booking order: the first is the main one.</summary>
    public Task<IReadOnlyList<ProcedureRow>> ProceduresAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<ProcedureRow>>([]);
        var sql = $$"""
            SELECT m.OTReservationID AS ReservationId, m.LineItemNo, m.ProcedureID AS ProcedureId, p.ProcedureName
            FROM dbo.INP_OTProcedureMapping m WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Procedure p WITH (NOLOCK) ON p.SetupID = m.SetupID AND p.ProjectID = m.ProjectID AND p.ProcedureID = m.ProcedureID
            LEFT JOIN dbo.HIS_ProcedureCategory c WITH (NOLOCK) ON c.SetupID = p.SetupID AND c.ProjectID = p.ProjectID AND c.CategoryID = p.CategoryID
            WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.OTReservationID IN @Ids AND ISNULL(m.IsActive, 1) = 1
              AND {{SurgicalProcedures.Show(his.Options, "m", "p", "c", "m.OTReservationID")}}
            ORDER BY m.OTReservationID, m.LineItemNo;
            """;
        return his.QueryAsync<ProcedureRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds }, ct);
    }
}
