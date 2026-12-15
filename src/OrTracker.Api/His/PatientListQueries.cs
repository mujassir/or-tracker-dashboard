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
    /// <summary>The reservation was cancelled (status 4): counted apart, on the Planned tile, never in the list itself.</summary>
    public bool Cancelled { get; init; }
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

    // The SME OR flow (Journey/OrFlow): what each step's rule needs, as the journey reads it.
    public int? CompanyId { get; init; }
    public int? ApprovalStatus { get; init; }
    public string? ApprovalLabel { get; init; }
    public DateTime? ApprovalOn { get; init; }
    public int RadStudies { get; init; }
    public int RadReported { get; init; }
    public DateTime? RadOn { get; init; }
    public DateTime? AppointmentDate { get; init; }
    public string? AppointmentTime { get; init; }
    public DateTime? AppointmentBookedOn { get; init; }
    public bool GeneralConsent { get; init; }
    public DateTime? HandedOverOn { get; init; }
    public DateTime? ReceivedOn { get; init; }
    public DateTime? SurgeonConfirmedOn { get; init; }
    public DateTime? AnaesthetistConfirmedOn { get; init; }
    public bool HasPreInduction { get; init; }
    public DateTime? PreInductionOn { get; init; }
    public DateTime? RoomIn { get; init; }
    public DateTime? RoomOut { get; init; }
    public bool HasRecovery { get; init; }
    public int? RecoveryScore { get; init; }
    public DateTime? RecoveryOn { get; init; }
    public string? TransferredTo { get; init; }
    public bool HasWardNurse { get; init; }
    public bool InIcu { get; init; }
}

public interface IPatientListQueries
{
    /// <summary>The doctor's reservations in the window; <paramref name="number"/>, when given, keeps only those whose MRN, admission request number or admission number it is.</summary>
    Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct);
    Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct);
    /// <summary>For the patients on the page: names, procedures, evaluation, operative note, diagnosis, ward and bed, anaesthetist, ASA and allergies.</summary>
    /// <summary>
    /// The step facts and display details of these reservations. Light: the step facts only, without the display details read
    /// through per-row HIS functions (patient and doctor names, procedures, anaesthetist), for building every row of a list.
    /// </summary>
    Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct, bool light = false);
}

/// <summary>
/// The doctor's surgical patients for the list screen (issue #3). The list itself is one set-based query;
/// pre-op labs for the stage strip are loaded for the page of reservations and classified in the service
/// against the actual surgery start (same rule as the journey). Stages follow the OR flow (Journey/OrFlow).
/// </summary>
public sealed class PatientListQueries(HisDb his, Microsoft.Extensions.Options.IOptions<JourneyOptions> journey) : IPatientListQueries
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
                   a.AdmissionDate, d.DoctorName AS Surgeon, o.ArrivedOn,
                   CAST(CASE WHEN ISNULL(o.Status, 0) = 4 THEN 1 ELSE 0 END AS bit) AS Cancelled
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
            -- Postponed reservations (5) are left out; cancelled ones (4) come flagged, for the Planned tile's cancelled part.
            WHERE ISNULL(o.Status, 0) <> 5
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


    public Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct, bool light = false)
    {
        if (reservationIds.Count == 0) return Task.FromResult<IReadOnlyList<PatientDetailRow>>([]);
        // The same sources as the journey header. Allergies and the evaluation: the anaesthesia forms, on the anaesthesia-clinic
        // reservation (OTID 999) of the same request first, else on the surgery's own.
        // Light leaves out the per-row HIS functions and the anaesthetist's lookup: the display details, read for the page only.
        // In steps, so each HIS table is read once for all the reservations, joined on their keys, never looked up once per reservation
        // (on a real HIS a per-reservation lookup scans the table: about a second a patient). The last SELECT picks each reservation's
        // rows from these small tables, as the lookups did.
        string Show(string expr) => light ? "NULL" : expr;
        var procedures = Show(SurgicalProcedures.Lines(his.Options, "o.OTReservationID"));
        var anaesthetistRead = light ? "" : """
            SELECT t.OTReservationID, t.LineItemNo, doc.DoctorName
            INTO #an
            FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
            JOIN #o o ON t.OTReservationID = o.OTReservationID
            LEFT JOIN dbo.HIS_Doctor doc WITH (NOLOCK)
              ON doc.SetupID = t.SetupID AND doc.ProjectID = t.ProjectID AND doc.DoctorID = t.MedicalStaffID
            WHERE t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.MedicalStaffType = 2 AND ISNULL(t.IsActive, 1) = 1;
            """;
        var anaesthetist = light ? "" : """
            OUTER APPLY (SELECT TOP 1 x.DoctorName FROM #an x WHERE x.OTReservationID = o.OTReservationID ORDER BY x.LineItemNo) an
            """;
        var sql = $$"""
            SET NOCOUNT ON;

            SELECT o.SetupID, o.ProjectID, o.OTReservationID, o.OTID, o.Status, o.PatientType, o.PatientID, o.OTBookingRequestNo,
                   o.AdmissionRequestNo, o.AdmissionNo, o.OperationDate, o.BookedBy, o.ConfirmedBy, o.ASA
            INTO #o
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID IN @Ids;
            CREATE CLUSTERED INDEX ix ON #o (OTReservationID);

            -- The reservations the anaesthesia forms may be on: each reservation itself, and the anaesthesia-clinic reservations (OTID
            -- 999) of the same requests; live ones only. The clinic's are also the anaesthesia appointment.
            SELECT o2.OTReservationID, o2.OTID, o2.AdmissionRequestNo, o2.OperationDate, o2.TimeStart, o2.BookedOn
            INTO #o2
            FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
            JOIN (SELECT DISTINCT OTReservationID FROM #o) k ON o2.OTReservationID = k.OTReservationID
            WHERE o2.SetupID = @SetupId AND o2.ProjectID = @ProjectId AND ISNULL(o2.Status, 0) NOT IN (4, 5)
            UNION ALL
            SELECT o2.OTReservationID, o2.OTID, o2.AdmissionRequestNo, o2.OperationDate, o2.TimeStart, o2.BookedOn
            FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionRequestNo FROM #o WHERE AdmissionRequestNo > 0) k ON o2.AdmissionRequestNo = k.AdmissionRequestNo
            WHERE o2.SetupID = @SetupId AND o2.ProjectID = @ProjectId AND o2.OTID = 999 AND ISNULL(o2.Status, 0) NOT IN (4, 5);
            CREATE CLUSTERED INDEX ix ON #o2 (OTReservationID);

            SELECT o2.OTReservationID, o2.OTID, o2.AdmissionRequestNo, x.Allergies, x.CreatedOn
            INTO #pa
            FROM dbo.His_PreAnesthesiaI x WITH (NOLOCK)
            JOIN (SELECT DISTINCT OTReservationID, OTID, AdmissionRequestNo FROM #o2) o2 ON x.OTReservationID = o2.OTReservationID
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND ISNULL(x.IsActive, 1) = 1;

            SELECT o2.OTReservationID, o2.OTID, o2.AdmissionRequestNo, e.EvaluationResult, e.EvaluatorDate1, e.CreatedOn
            INTO #ev
            FROM dbo.His_PreAnesthesiaII e WITH (NOLOCK)
            JOIN (SELECT DISTINCT OTReservationID, OTID, AdmissionRequestNo FROM #o2) o2 ON e.OTReservationID = o2.OTReservationID
            WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND ISNULL(e.IsActive, 1) = 1;

            SELECT r2.ReservationNo, r2.CreatedOn
            INTO #rep
            FROM dbo.HIS_OperationalReport r2 WITH (NOLOCK)
            JOIN #o o ON r2.ReservationNo = o.OTReservationID
            WHERE r2.SetupID = @SetupId AND r2.ProjectID = @ProjectId AND ISNULL(r2.IsActive, 1) = 1;

            -- Approvals: of the request, the admission's own, or naming the admission (ApprovalLink).
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.SubmitOn, x.ApprovalDate
            INTO #am
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionRequestNo FROM #o WHERE AdmissionRequestNo > 0) k ON x.AdmissionRequestNo = k.AdmissionRequestNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId
            UNION ALL
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.SubmitOn, x.ApprovalDate
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionNo FROM #o WHERE AdmissionNo > 0) k ON x.AdmissionNo = k.AdmissionNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId
            UNION ALL
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.SubmitOn, x.ApprovalDate
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN (SELECT DISTINCT a.ApprovalNo FROM #o o
                  JOIN dbo.INP_Admission a WITH (NOLOCK) ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo
                  WHERE o.AdmissionNo > 0 AND a.ApprovalNo > 0) k ON x.ApprovalNo = k.ApprovalNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId;

            -- The patients' radiology reports and consent forms, from the earliest date any reservation looks back to.
            SELECT rr.PatientType, rr.PatientID, COALESCE(rr.StudyConductedOn, rr.CreatedOn) AS [At],
                   CASE WHEN NULLIF(LTRIM(rr.ResultFindings), '') IS NOT NULL OR DATALENGTH(rr.ReportData) > 0 THEN 1 ELSE 0 END AS Reported,
                   COALESCE(rr.EditedOn, rr.CreatedOn) AS LastOn
            INTO #rad
            FROM dbo.HIS_RadReport rr WITH (NOLOCK)
            JOIN (SELECT o.PatientType, o.PatientID, MIN(DATEADD(day, -@RadDays, COALESCE(r.AdmissionRequestDate, o.OperationDate))) AS Since
                  FROM #o o
                  LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
                    ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
                  GROUP BY o.PatientType, o.PatientID) k ON rr.PatientType = k.PatientType AND rr.PatientID = k.PatientID
            WHERE rr.SetupID = @SetupId AND rr.ProjectID = @ProjectId AND COALESCE(rr.StudyConductedOn, rr.CreatedOn) >= k.Since;

            SELECT c.PatientID, c.CreatedOn
            INTO #gc
            FROM dbo.EMR_ConsentFormLog c WITH (NOLOCK)
            JOIN (SELECT PatientID, MIN(DATEADD(day, -60, OperationDate)) AS Since FROM #o GROUP BY PatientID) k ON c.PatientID = k.PatientID
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.Status = 2 AND c.ConsentID IN @GeneralConsentIds AND c.CreatedOn >= k.Since;

            SELECT c.OTReservationID, MIN(c.EndorsedOn) AS HandedOverOn, MAX(c.ReceivedOn) AS ReceivedOn
            INTO #ck
            FROM dbo.HIS_PreOperativeCheckList c WITH (NOLOCK)
            JOIN #o o ON c.OTReservationID = o.OTReservationID
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND ISNULL(c.IsActive, 1) = 1
            GROUP BY c.OTReservationID;

            SELECT s.OTReservationID, MAX(s.DoctorVerifyOn) AS DoctorVerifyOn, MAX(s.AnesthtistVerifyOn) AS AnesthtistVerifyOn
            INTO #sf
            FROM dbo.INP_SurgicalSafetyCheckList s WITH (NOLOCK)
            JOIN #o o ON s.OTReservationID = o.OTReservationID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId
            GROUP BY s.OTReservationID;

            SELECT p2.OTReservationID, p2.CreatedOn, p2.RoomInTime, p2.RoomOutTime
            INTO #pi
            FROM dbo.HIS_AnesthesiaPreInduction p2 WITH (NOLOCK)
            JOIN #o o ON p2.OTReservationID = o.OTReservationID
            WHERE p2.SetupID = @SetupId AND p2.ProjectID = @ProjectId AND ISNULL(p2.IsActive, 1) = 1;

            SELECT n.OTReservationID, n.CreatedOn, n.DischargeAldreteScore
            INTO #rn
            FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
            JOIN #o o ON n.OTReservationID = o.OTReservationID
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId;

            SELECT x.OTReservationID, x.LineItemNo, SUM(CAST(x.Score AS int)) AS Total, MAX(x.CreatedOn) AS CreatedOn
            INTO #rs
            FROM dbo.INP_RecoveryRoomAldreteScore x WITH (NOLOCK)
            JOIN #o o ON x.OTReservationID = o.OTReservationID
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId
            GROUP BY x.OTReservationID, x.LineItemNo;

            SELECT x.OTReservationID, x.Transferred_Room, x.Transferred_Ward, x.Transferred_Other, x.WardNurseId
            INTO #nr
            FROM dbo.INP_NursingOperativeReport x WITH (NOLOCK)
            JOIN #o o ON x.OTReservationID = o.OTReservationID
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId;
            {{anaesthetistRead}}

            SELECT o.OTReservationID AS ReservationId,
                   {{Show("dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0)")}} AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth,
                   {{procedures}} AS Procedures,
                   {{Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0)")}} AS RequestingDoctor,
                   {{Show("dbo.fn_GetMemberName(@SetupId, o.BookedBy, 0)")}} AS BookedByName,
                   {{Show("dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy, 0)")}} AS ConfirmedByName,
                   {{Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, b.DoctorID, 0, 0)")}} AS BookingDoctor,
                   ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   CAST(CASE WHEN ev.Found = 1 OR pa.Found = 1 THEN 1 ELSE 0 END AS bit) AS HasEvalForm,
                   rep.CreatedOn AS OpReportOn,
                   r.Diagnosis,
                   NULLIF(LTRIM(RTRIM(a.RoomID)), '') AS RoomId, NULLIF(LTRIM(RTRIM(a.BedID)), '') AS BedId,
                   {{Show("an.DoctorName")}} AS Anaesthetist, NULLIF(LTRIM(RTRIM(o.ASA)), '') AS Asa, pa.Allergies,
                   NULLIF(r.CompanyID, 0) AS CompanyId, am.Status AS ApprovalStatus,
                   CASE WHEN am.ApprovalNo IS NOT NULL THEN NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, am.Status, 0, 0), '') END AS ApprovalLabel,
                   COALESCE(am.ReceiptOn, am.FeedbackStatusOn, am.SubmitOn, am.ApprovalDate) AS ApprovalOn,
                   ISNULL(rad.Studies, 0) AS RadStudies, ISNULL(rad.Reported, 0) AS RadReported, rad.LastOn AS RadOn,
                   ap.OperationDate AS AppointmentDate, NULLIF(LTRIM(ap.TimeStart), '') AS AppointmentTime, ap.BookedOn AS AppointmentBookedOn,
                   CAST(CASE WHEN a.IsPatientConsentTaken = 1 OR gc.Found = 1 THEN 1 ELSE 0 END AS bit) AS GeneralConsent,
                   ck.HandedOverOn, ck.ReceivedOn,
                   sf.DoctorVerifyOn AS SurgeonConfirmedOn, sf.AnesthtistVerifyOn AS AnaesthetistConfirmedOn,
                   CAST(CASE WHEN pi.CreatedOn IS NOT NULL THEN 1 ELSE 0 END AS bit) AS HasPreInduction, pi.CreatedOn AS PreInductionOn,
                   pi.RoomInTime AS RoomIn, pi.RoomOutTime AS RoomOut,
                   CAST(CASE WHEN rn.CreatedOn IS NOT NULL OR rs.Total IS NOT NULL THEN 1 ELSE 0 END AS bit) AS HasRecovery,
                   COALESCE(CAST(rn.DischargeAldreteScore AS int), rs.Total) AS RecoveryScore, COALESCE(rn.CreatedOn, rs.CreatedOn) AS RecoveryOn,
                   CASE WHEN rn.CreatedOn IS NOT NULL THEN NULLIF(STUFF(CASE WHEN nr.Transferred_Room = 1 THEN ', Room' ELSE '' END
                              + CASE WHEN nr.Transferred_Ward = 1 THEN ', Ward' ELSE '' END
                              + CASE WHEN nr.Transferred_Other = 1 THEN ', Other' ELSE '' END, 1, 2, ''), '') END AS TransferredTo,
                   CAST(CASE WHEN nr.WardNurseId > 0 THEN 1 ELSE 0 END AS bit) AS HasWardNurse,
                   CAST(CASE WHEN a.IsPatientInICU = 1 THEN 1 ELSE 0 END AS bit) AS InIcu
            FROM #o o
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            {{anaesthetist}}
            OUTER APPLY (
                SELECT TOP 1 x.Allergies, 1 AS Found FROM #pa x
                WHERE x.OTReservationID = o.OTReservationID OR (x.OTID = 999 AND x.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0)
                ORDER BY CASE WHEN x.OTID = 999 THEN 0 ELSE 1 END, x.CreatedOn DESC
            ) pa
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '') AS Result,
                       COALESCE(e.EvaluatorDate1, e.CreatedOn) AS EvalOn, 1 AS Found
                FROM #ev e
                WHERE e.OTReservationID = o.OTReservationID OR (e.OTID = 999 AND e.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0)
                ORDER BY CASE WHEN e.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            OUTER APPLY (SELECT TOP 1 r2.CreatedOn FROM #rep r2 WHERE r2.ReservationNo = o.OTReservationID ORDER BY r2.CreatedOn DESC) rep
            OUTER APPLY (
                SELECT TOP 1 x.ApprovalNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.SubmitOn, x.ApprovalDate
                FROM #am x
                WHERE {{ApprovalLink.Sql("x", "o.AdmissionRequestNo", "o.AdmissionNo", "a.ApprovalNo")}}
                ORDER BY x.ApprovalDate DESC, x.ApprovalNo DESC
            ) am
            OUTER APPLY (
                SELECT COUNT(*) AS Studies, SUM(rr.Reported) AS Reported, MAX(rr.LastOn) AS LastOn
                FROM #rad rr
                WHERE rr.PatientType = o.PatientType AND rr.PatientID = o.PatientID
                  AND rr.[At] >= DATEADD(day, -@RadDays, COALESCE(r.AdmissionRequestDate, o.OperationDate))
                  AND rr.[At] < DATEADD(day, 1, o.OperationDate)
            ) rad
            OUTER APPLY (
                SELECT TOP 1 o3.OperationDate, o3.TimeStart, o3.BookedOn
                FROM #o2 o3
                WHERE o3.OTID = 999 AND o3.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0
                ORDER BY o3.OperationDate DESC, o3.OTReservationID DESC
            ) ap
            OUTER APPLY (
                SELECT TOP 1 1 AS Found FROM #gc c
                WHERE c.PatientID = o.PatientID AND c.CreatedOn >= DATEADD(day, -60, o.OperationDate) AND c.CreatedOn < DATEADD(day, 2, o.OperationDate)
            ) gc
            LEFT JOIN #ck ck ON ck.OTReservationID = o.OTReservationID
            LEFT JOIN #sf sf ON sf.OTReservationID = o.OTReservationID
            OUTER APPLY (SELECT TOP 1 p2.CreatedOn, p2.RoomInTime, p2.RoomOutTime FROM #pi p2 WHERE p2.OTReservationID = o.OTReservationID ORDER BY p2.CreatedOn DESC) pi
            OUTER APPLY (SELECT TOP 1 n.CreatedOn, n.DischargeAldreteScore FROM #rn n WHERE n.OTReservationID = o.OTReservationID ORDER BY n.CreatedOn DESC) rn
            OUTER APPLY (SELECT TOP 1 x.Total, x.CreatedOn FROM #rs x WHERE x.OTReservationID = o.OTReservationID ORDER BY x.LineItemNo DESC) rs
            OUTER APPLY (SELECT TOP 1 x.Transferred_Room, x.Transferred_Ward, x.Transferred_Other, x.WardNurseId FROM #nr x WHERE x.OTReservationID = o.OTReservationID) nr;
            """;
        var o = journey.Value;
        // An empty list would not bind; 0 is no consent form.
        int[] general = o.GeneralConsentIds.Length > 0 ? o.GeneralConsentIds : [0];
        return his.QueryAsync<PatientDetailRow>(sql, new { his.SetupId, his.ProjectId, Ids = reservationIds, GeneralConsentIds = general,
            RadDays = o.RadiologyLookbackDays }, ct);
    }
}
