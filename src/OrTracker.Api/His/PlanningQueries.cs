namespace OrTracker.Api.His;

/// <summary>One open surgery request on the planning board, with what the board needs to place it.</summary>
public sealed class PlanningCaseRow
{
    public int AdmissionRequestNo { get; init; }
    public DateTime RequestDate { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? RequestingDoctor { get; init; }
    public bool Emergency { get; init; }
    public int? CompanyId { get; init; }
    public string? Insurer { get; init; }
    public int? BookingNo { get; init; }
    public DateTime? BookingRequestDate { get; init; }
    public int? BookingStatus { get; init; }
    public DateTime? PlannedSurgery { get; init; }
    public int? ReservationId { get; init; }
    public DateTime? OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public DateTime? ConfirmedOn { get; init; }
    public string? Theatre { get; init; }
    public string? Procedures { get; init; }
    public int AdmissionNo { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public int? ApprovalNo { get; init; }
    public DateTime? ApprovalDate { get; init; }
    public int? ApprovalStatus { get; init; }
    public string? ApprovalStatusLabel { get; init; }
    public string? InsurerApprovalNo { get; init; }
    public DateTime? SubmittedOn { get; init; }
    public DateTime? DecidedOn { get; init; }
    public DateTime? ValidTo { get; init; }
    public double? RequestedAmount { get; init; }
    public double? ApprovedAmount { get; init; }
    public string? ApprovalRemarks { get; init; }
    public int? EvalResultCode { get; init; }
    public string? EvalResult { get; init; }
    public DateTime? EvalOn { get; init; }
    public bool HasEvalForm { get; init; }
    public int ConsentsSigned { get; init; }
    public int ConsentsUnsigned { get; init; }
    public DateTime? ConsentSignedOn { get; init; }
}

/// <summary>A procedure line of an insurance approval.</summary>
public sealed class ApprovalProcedureRow
{
    public int ApprovalNo { get; init; }
    public string? ProcedureId { get; init; }
    public string? ProcedureName { get; init; }
    public bool Refused { get; init; }
    public string? Remarks { get; init; }
}

/// <summary>A lab order of a surgery request's patient, for the pre-op labs check.</summary>
public sealed class PlanningLabRow
{
    public int AdmissionRequestNo { get; init; }
    public int OrderNo { get; init; }
    public DateTime? OrderDate { get; init; }
    public bool HasResult { get; init; }
}

public interface IPlanningQueries
{
    Task<IReadOnlyList<PlanningCaseRow>> CasesAsync(int doctorId, DateTime since, DateTime dropBefore, CancellationToken ct);
    Task<IReadOnlyList<ApprovalProcedureRow>> ApprovalProceduresAsync(IReadOnlyCollection<int> approvalNos, CancellationToken ct);
    Task<IReadOnlyList<PlanningLabRow>> LabsAsync(IReadOnlyCollection<int> admissionRequestNos, CancellationToken ct);
}

/// <summary>
/// The doctor's open surgery requests (the planning board): surgical admission requests (with an OR booking request or an OR
/// reservation) made since <c>since</c>, not cancelled, not yet operated on (no actual surgery start), not discharged, and whose
/// surgery date, if any, is not before <c>dropBefore</c>. The doctor rule is the patient list's (<see cref="MyPatients"/>), applied to
/// the request, its booking request and its reservation. Each with its latest insurance approval (HIS_ApprovalMain, by admission
/// request), anaesthesia evaluation (on any reservation of the request, the anaesthesia-clinic one first) and consents.
/// </summary>
public sealed class PlanningQueries(HisDb his) : IPlanningQueries
{
    public Task<IReadOnlyList<PlanningCaseRow>> CasesAsync(int doctorId, DateTime since, DateTime dropBefore, CancellationToken ct)
    {
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var sql = $$"""
            SELECT TOP 500
                   r.AdmissionRequestNo, r.AdmissionRequestDate AS RequestDate, r.PatientType, r.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, r.PatientType, r.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS RequestingDoctor,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)) AS CompanyId,
                   NULLIF(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)), 0, 0), '') AS Insurer,
                   b.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.Status AS BookingStatus,
                   b.PlannedSurgeryDateTime AS PlannedSurgery,
                   o.OTReservationID AS ReservationId, o.OperationDate, o.TimeStart, o.ConfirmedOn, ot.Description AS Theatre,
                   CASE WHEN o.OTReservationID IS NOT NULL THEN {{procedures}} END AS Procedures,
                   ISNULL(a.AdmissionNo, 0) AS AdmissionNo, a.AdmissionDate,
                   am.ApprovalNo, am.ApprovalDate, am.Status AS ApprovalStatus,
                   NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, am.Status, 0, 0), '') AS ApprovalStatusLabel,
                   NULLIF(LTRIM(RTRIM(am.CompanyApprovalNo)), '') AS InsurerApprovalNo,
                   COALESCE(am.SubmitOn, am.ApprovalDate) AS SubmittedOn, COALESCE(am.ReceiptOn, am.FeedbackStatusOn) AS DecidedOn,
                   COALESCE(am.ValidTo, am.ExpiryDate) AS ValidTo, am.RequestedAmount, am.ActualApprovedAmount AS ApprovedAmount,
                   NULLIF(LTRIM(RTRIM(COALESCE(NULLIF(am.EApprovalRemarks, ''), NULLIF(am.Remarks1, ''), am.Remarks2))), '') AS ApprovalRemarks,
                   ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   CAST(CASE WHEN ev.Found = 1 OR pa.Found = 1 THEN 1 ELSE 0 END AS bit) AS HasEvalForm,
                   ISNULL(cs.Signed, 0) AS ConsentsSigned, ISNULL(cs.Unsigned, 0) AS ConsentsUnsigned, cs.SignedOn AS ConsentSignedOn
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = r.SetupID AND p.ProjectID = r.ProjectID AND p.PatientType = r.PatientType AND p.PatientID = r.PatientID
            -- The request's OR booking request (a live one before a cancelled one) and surgery reservation (not the anaesthesia clinic's).
            OUTER APPLY (
                SELECT TOP 1 b.OTBookingRequestNo, b.RequestDate, b.Status, b.PlannedSurgeryDateTime, b.SurgeryPriority, b.DoctorID
                FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                WHERE b.SetupID = r.SetupID AND b.ProjectID = r.ProjectID AND b.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY CASE WHEN ISNULL(b.Status, 0) = 4 THEN 1 ELSE 0 END, b.RequestDate DESC, b.OTBookingRequestNo DESC
            ) b
            OUTER APPLY (
                SELECT TOP 1 o.OTReservationID, o.OperationDate, o.TimeStart, o.ConfirmedOn, o.OTID, o.PrimaryDoctorID, o.DoctorID,
                       o.ActualSugeryStartTime, o.AdmissionNo
                FROM dbo.INP_OTReservation o WITH (NOLOCK)
                WHERE o.SetupID = r.SetupID AND o.ProjectID = r.ProjectID AND o.AdmissionRequestNo = r.AdmissionRequestNo
                  AND ISNULL(o.OTID, 0) <> 999 AND ISNULL(o.Status, 0) NOT IN (4, 5)
                ORDER BY o.OperationDate DESC, o.OTReservationID DESC
            ) o
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = r.SetupID AND ot.ProjectID = r.ProjectID AND ot.OTID = o.OTID
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo, a.AdmissionDate, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID, a.ApprovalNo
                FROM dbo.INP_Admission a WITH (NOLOCK)
                WHERE a.SetupID = r.SetupID AND a.ProjectID = r.ProjectID
                  AND (a.AdmissionRequestNo = r.AdmissionRequestNo OR (a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0))
                ORDER BY a.AdmissionDate DESC
            ) a
            -- The latest insurance approval of the request.
            OUTER APPLY (
                SELECT TOP 1 am.ApprovalNo, am.ApprovalDate, am.Status, am.CompanyID, am.CompanyApprovalNo, am.SubmitOn, am.ReceiptOn,
                       am.FeedbackStatusOn, am.ValidTo, am.ExpiryDate, am.RequestedAmount, am.ActualApprovedAmount,
                       am.EApprovalRemarks, am.Remarks1, am.Remarks2
                FROM dbo.HIS_ApprovalMain am WITH (NOLOCK)
                WHERE am.SetupID = r.SetupID AND am.ProjectID = r.ProjectID
                  AND {{ApprovalLink.Sql("am", "r.AdmissionRequestNo", "a.AdmissionNo", "a.ApprovalNo")}}
                ORDER BY am.ApprovalDate DESC, am.ApprovalNo DESC
            ) am
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '') AS Result,
                       COALESCE(e.EvaluatorDate1, e.CreatedOn) AS EvalOn, 1 AS Found
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK)
                  ON e.SetupID = o2.SetupID AND e.ProjectID = o2.ProjectID AND e.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = r.SetupID AND o2.ProjectID = r.ProjectID AND o2.AdmissionRequestNo = r.AdmissionRequestNo
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(e.IsActive, 1) = 1
                ORDER BY CASE WHEN o2.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            OUTER APPLY (
                SELECT TOP 1 1 AS Found
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaI x WITH (NOLOCK)
                  ON x.SetupID = o2.SetupID AND x.ProjectID = o2.ProjectID AND x.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = r.SetupID AND o2.ProjectID = r.ProjectID AND o2.AdmissionRequestNo = r.AdmissionRequestNo
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(x.IsActive, 1) = 1
            ) pa
            -- Consents have no admission link in HIS: the patient's consents from the day before the request on (not an earlier
            -- surgery's). Status 2 = signed.
            OUTER APPLY (
                SELECT SUM(CASE WHEN c.Status = 2 THEN 1 ELSE 0 END) AS Signed, SUM(CASE WHEN ISNULL(c.Status, 0) <> 2 THEN 1 ELSE 0 END) AS Unsigned,
                       MAX(CASE WHEN c.Status = 2 THEN COALESCE(c.EditedOn, c.CreatedOn) END) AS SignedOn
                FROM dbo.EMR_ConsentFormLog c WITH (NOLOCK)
                WHERE c.SetupID = r.SetupID AND c.ProjectID = r.ProjectID AND c.PatientID = r.PatientID
                  AND c.CreatedOn >= DATEADD(day, -1, CAST(r.AdmissionRequestDate AS date))
            ) cs
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId
              AND r.AdmissionRequestDate >= @Since AND ISNULL(r.Status, 0) <> 4
              -- Surgical: an OR booking request or reservation; not when the booking was cancelled and there is no reservation.
              AND (o.OTReservationID IS NOT NULL OR (b.OTBookingRequestNo IS NOT NULL AND ISNULL(b.Status, 0) <> 4))
              -- Open: not operated on, not discharged, and the surgery date (if any) not long past.
              AND NULLIF(LTRIM(RTRIM(o.ActualSugeryStartTime)), '') IS NULL
              AND a.DischargeDate IS NULL
              AND COALESCE(o.OperationDate, b.PlannedSurgeryDateTime, @DropBefore) >= @DropBefore
              -- The doctor's (the patient list's rule).
              AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId OR b.DoctorID = @DoctorId
                   OR o.PrimaryDoctorID = @DoctorId OR o.DoctorID = @DoctorId
                   OR a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId
                   OR EXISTS (SELECT 1 FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
                               WHERE t.SetupID = r.SetupID AND t.ProjectID = r.ProjectID AND t.OTReservationID = o.OTReservationID
                                 AND t.MedicalStaffID = @DoctorId AND ISNULL(t.IsActive, 1) = 1))
              AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                               WHERE bp.SetupID = r.SetupID AND bp.ProjectID = r.ProjectID AND bp.DoctorID = @DoctorId
                                 AND bp.PatientType = r.PatientType AND bp.PatientID = r.PatientID AND ISNULL(bp.Status, 1) = 1)
            ORDER BY COALESCE(o.OperationDate, b.PlannedSurgeryDateTime, r.ExpectedAdmissionDate, r.AdmissionRequestDate), r.AdmissionRequestNo;
            """;
        return his.QueryAsync<PlanningCaseRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, Since = since, DropBefore = dropBefore }, ct);
    }

    public Task<IReadOnlyList<ApprovalProcedureRow>> ApprovalProceduresAsync(IReadOnlyCollection<int> approvalNos, CancellationToken ct)
    {
        if (approvalNos.Count == 0) return Task.FromResult<IReadOnlyList<ApprovalProcedureRow>>([]);
        // A line is refused when the insurer gave a disapproval remark.
        const string sql = """
            SELECT ap.ApprovalNo, ap.ProcedureID AS ProcedureId, pr.ProcedureName,
                   CAST(CASE WHEN NULLIF(LTRIM(RTRIM(ap.DisapprovedRemarks)), '') IS NOT NULL THEN 1 ELSE 0 END AS bit) AS Refused,
                   NULLIF(LTRIM(RTRIM(COALESCE(NULLIF(ap.DisapprovedRemarks, ''), ap.ApprovalRemarks))), '') AS Remarks
            FROM dbo.HIS_ApprovalProcedure ap WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Procedure pr WITH (NOLOCK) ON pr.SetupID = ap.SetupID AND pr.ProjectID = ap.ProjectID AND pr.ProcedureID = ap.ProcedureID
            WHERE ap.SetupID = @SetupId AND ap.ProjectID = @ProjectId AND ap.ApprovalNo IN @Nos
            ORDER BY ap.ApprovalNo, ap.LineItemNo
            """;
        return his.QueryAsync<ApprovalProcedureRow>(sql, new { his.SetupId, his.ProjectId, Nos = approvalNos }, ct);
    }

    public Task<IReadOnlyList<PlanningLabRow>> LabsAsync(IReadOnlyCollection<int> admissionRequestNos, CancellationToken ct)
    {
        if (admissionRequestNos.Count == 0) return Task.FromResult<IReadOnlyList<PlanningLabRow>>([]);
        // The patient's lab orders from 14 days before the request on (outpatient, or on this request's admission):
        // resulted when every test of the order has a result, as the journey counts it.
        const string sql = """
            SELECT r.AdmissionRequestNo, om.OrderNo, om.OrderDate,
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
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo FROM dbo.INP_Admission a WITH (NOLOCK)
                WHERE a.SetupID = r.SetupID AND a.ProjectID = r.ProjectID AND a.AdmissionRequestNo = r.AdmissionRequestNo
            ) a
            JOIN dbo.LAB_OrderMain om WITH (NOLOCK)
              ON om.SetupID = r.SetupID AND om.ProjectID = r.ProjectID AND om.PatientType = r.PatientType AND om.PatientID = r.PatientID
             AND ISNULL(om.AdmissionNo, 0) IN (0, ISNULL(a.AdmissionNo, 0)) AND ISNULL(om.Status, 0) <> 4
             AND om.OrderDate >= DATEADD(day, -14, r.AdmissionRequestDate)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.AdmissionRequestNo IN @Nos
            """;
        return his.QueryAsync<PlanningLabRow>(sql, new { his.SetupId, his.ProjectId, Nos = admissionRequestNos }, ct);
    }
}
