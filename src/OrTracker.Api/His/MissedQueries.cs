namespace OrTracker.Api.His;

/// <summary>A surgery request that never led to surgery, with what HIS has on how far it got.</summary>
public sealed class MissedRow
{
    public int AdmissionRequestNo { get; init; }
    public DateTime RequestDate { get; init; }
    public int? RequestStatus { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Mobile { get; init; }
    public string? RequestingDoctor { get; init; }
    public string? Diagnosis { get; init; }
    public bool Emergency { get; init; }
    public int? CompanyId { get; init; }
    public string? Insurer { get; init; }
    public int? BookingNo { get; init; }
    public DateTime? BookingRequestDate { get; init; }
    public int? BookingStatus { get; init; }
    public DateTime? PlannedSurgery { get; init; }
    public int? ReservationId { get; init; }
    public DateTime? OperationDate { get; init; }
    public int? ReservationStatus { get; init; }
    public DateTime? ConfirmedOn { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public int? EvalResultCode { get; init; }
    public string? EvalResult { get; init; }
    public DateTime? EvalOn { get; init; }
    public DateTime? AppointmentDate { get; init; }
    public string? AppointmentTime { get; init; }
    public string? Procedures { get; init; }
    public int AdmissionNo { get; init; }
    public DateTime? DischargeDate { get; init; }
    public int? ApprovalNo { get; init; }
    public int? ApprovalStatus { get; init; }
    public string? ApprovalStatusLabel { get; init; }
    public DateTime? SubmittedOn { get; init; }
    public DateTime? DecidedOn { get; init; }
    public string? ApprovalRemarks { get; init; }
}

/// <summary>One contact of the OR coordinator with the patient about a surgery request (INP_ORPatientCommunication).</summary>
public sealed class ContactRow
{
    public int AdmissionRequestNo { get; init; }
    public int LineItemNo { get; init; }
    public DateTime At { get; init; }
    public int Type { get; init; }
    public string? Coordinator { get; init; }
    public string? Notes { get; init; }
    public bool Responded { get; init; }
    public string? Feedback { get; init; }
}

public interface IMissedQueries
{
    Task<IReadOnlyList<MissedRow>> CasesAsync(int doctorId, DateTime from, DateTime toExclusive, DateTime today, IReadOnlyCollection<string> surgicalTypes,
        CancellationToken ct);
    Task<IReadOnlyList<ContactRow>> ContactsAsync(IReadOnlyCollection<int> admissionRequestNos, CancellationToken ct);
}

/// <summary>
/// Missed opportunities: the doctor's surgical admission requests made from <c>from</c> to before <c>toExclusive</c> that never led to
/// surgery and have nothing ahead of them. Surgical: TypeOfAdmission is one of the surgical types, or the request has an OR booking
/// request or reservation. Not operated: no surgery reservation of the request or of its admission shows a
/// surgery (<see cref="OperatedSql"/>). Nothing ahead: no live OR
/// reservation or booking request with a date from today on, and the patient is not in hospital on the request's admission.
/// Cancelled requests are included (the page shows them apart). The doctor rule is the planning board's.
/// </summary>
public sealed class MissedQueries(HisDb his) : IMissedQueries
{
    public Task<IReadOnlyList<MissedRow>> CasesAsync(int doctorId, DateTime from, DateTime toExclusive, DateTime today,
        IReadOnlyCollection<string> surgicalTypes, CancellationToken ct)
    {
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var sql = $$"""
            SELECT TOP 500
                   r.AdmissionRequestNo, r.AdmissionRequestDate AS RequestDate, r.Status AS RequestStatus, r.PatientType, r.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, r.PatientType, r.PatientID, 0, 0) AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth, NULLIF(LTRIM(RTRIM(p.MobileNumber)), '') AS Mobile,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS RequestingDoctor,
                   NULLIF(LTRIM(RTRIM(r.Diagnosis)), '') AS Diagnosis,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)) AS CompanyId,
                   NULLIF(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)), 0, 0), '') AS Insurer,
                   b.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.Status AS BookingStatus, b.PlannedSurgeryDateTime AS PlannedSurgery,
                   o.OTReservationID AS ReservationId, o.OperationDate, o.Status AS ReservationStatus, o.ConfirmedOn,
                   a.AdmissionDate, ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   ap.OperationDate AS AppointmentDate, NULLIF(LTRIM(ap.TimeStart), '') AS AppointmentTime,
                   CASE WHEN o.OTReservationID IS NOT NULL THEN {{procedures}} END AS Procedures,
                   ISNULL(a.AdmissionNo, 0) AS AdmissionNo, a.DischargeDate,
                   am.ApprovalNo, am.Status AS ApprovalStatus,
                   NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, am.Status, 0, 0), '') AS ApprovalStatusLabel,
                   COALESCE(am.SubmitOn, am.ApprovalDate) AS SubmittedOn, COALESCE(am.ReceiptOn, am.FeedbackStatusOn) AS DecidedOn,
                   NULLIF(LTRIM(RTRIM(COALESCE(NULLIF(am.EApprovalRemarks, ''), NULLIF(am.Remarks1, ''), am.Remarks2))), '') AS ApprovalRemarks
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = r.SetupID AND p.ProjectID = r.ProjectID AND p.PatientType = r.PatientType AND p.PatientID = r.PatientID
            -- The request's latest OR booking request (a live one before a cancelled one) and surgery reservation (a live one first).
            OUTER APPLY (
                SELECT TOP 1 b.OTBookingRequestNo, b.RequestDate, b.Status, b.PlannedSurgeryDateTime, b.SurgeryPriority, b.DoctorID
                FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                WHERE b.SetupID = r.SetupID AND b.ProjectID = r.ProjectID AND b.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY CASE WHEN ISNULL(b.Status, 0) = 4 THEN 1 ELSE 0 END, b.RequestDate DESC, b.OTBookingRequestNo DESC
            ) b
            OUTER APPLY (
                SELECT TOP 1 o.OTReservationID, o.OperationDate, o.Status, o.PrimaryDoctorID, o.DoctorID, o.AdmissionNo, o.ConfirmedOn
                FROM dbo.INP_OTReservation o WITH (NOLOCK)
                WHERE o.SetupID = r.SetupID AND o.ProjectID = r.ProjectID AND o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999
                ORDER BY CASE WHEN ISNULL(o.Status, 0) IN (4, 5) THEN 1 ELSE 0 END, o.OperationDate DESC, o.OTReservationID DESC
            ) o
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo, a.AdmissionDate, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID
                FROM dbo.INP_Admission a WITH (NOLOCK)
                WHERE a.SetupID = r.SetupID AND a.ProjectID = r.ProjectID
                  AND (a.AdmissionRequestNo = r.AdmissionRequestNo OR (a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0))
                ORDER BY a.AdmissionDate DESC
            ) a
            OUTER APPLY (
                SELECT TOP 1 am.ApprovalNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn, am.FeedbackStatusOn,
                       am.EApprovalRemarks, am.Remarks1, am.Remarks2
                FROM dbo.HIS_ApprovalMain am WITH (NOLOCK)
                WHERE am.SetupID = r.SetupID AND am.ProjectID = r.ProjectID AND am.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY am.ApprovalDate DESC, am.ApprovalNo DESC
            ) am
            -- The anaesthesia appointment (the anaesthesia clinic's reservation of the request) and its evaluation, as the patient list reads them.
            OUTER APPLY (
                SELECT TOP 1 ap.OperationDate, ap.TimeStart
                FROM dbo.INP_OTReservation ap WITH (NOLOCK)
                WHERE ap.SetupID = r.SetupID AND ap.ProjectID = r.ProjectID AND ap.OTID = 999 AND ap.AdmissionRequestNo = r.AdmissionRequestNo
                  AND ISNULL(ap.Status, 0) NOT IN (4, 5)
                ORDER BY ap.OperationDate DESC, ap.OTReservationID DESC
            ) ap
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '') AS Result,
                       COALESCE(e.EvaluatorDate1, e.CreatedOn) AS EvalOn
                FROM dbo.INP_OTReservation o2 WITH (NOLOCK)
                JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK)
                  ON e.SetupID = o2.SetupID AND e.ProjectID = o2.ProjectID AND e.OTReservationID = o2.OTReservationID
                WHERE o2.SetupID = r.SetupID AND o2.ProjectID = r.ProjectID AND o2.AdmissionRequestNo = r.AdmissionRequestNo
                  AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(e.IsActive, 1) = 1
                ORDER BY CASE WHEN o2.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId
              AND r.AdmissionRequestDate >= @From AND r.AdmissionRequestDate < @ToExclusive
              AND (r.TypeOfAdmission IN @Types OR b.OTBookingRequestNo IS NOT NULL OR o.OTReservationID IS NOT NULL)
              -- Never operated on: no surgery reservation of the request, or of the admission it led to (HIS can reserve the OR under
              -- the admission alone), has anything HIS records only once surgery happened, whatever the reservation's status.
              AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTReservation x WITH (NOLOCK)
                               WHERE x.SetupID = r.SetupID AND x.ProjectID = r.ProjectID AND ISNULL(x.OTID, 0) <> 999
                                 AND (x.AdmissionRequestNo = r.AdmissionRequestNo OR (x.AdmissionNo > 0 AND x.AdmissionNo = a.AdmissionNo))
                                 AND ({{OperatedSql("x")}}))
              -- Nothing ahead: no live reservation or booking request dated today or later, not in hospital on it now.
              AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTReservation x WITH (NOLOCK)
                               WHERE x.SetupID = r.SetupID AND x.ProjectID = r.ProjectID AND x.AdmissionRequestNo = r.AdmissionRequestNo
                                 AND ISNULL(x.OTID, 0) <> 999 AND ISNULL(x.Status, 0) NOT IN (4, 5) AND x.OperationDate >= @Today)
              AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTBookingRequest x WITH (NOLOCK)
                               WHERE x.SetupID = r.SetupID AND x.ProjectID = r.ProjectID AND x.AdmissionRequestNo = r.AdmissionRequestNo
                                 AND ISNULL(x.Status, 0) <> 4 AND x.PlannedSurgeryDateTime >= @Today)
              AND NOT (ISNULL(a.AdmissionNo, 0) > 0 AND a.DischargeDate IS NULL)
              -- The doctor's (the planning board's rule).
              AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId OR b.DoctorID = @DoctorId
                   OR o.PrimaryDoctorID = @DoctorId OR o.DoctorID = @DoctorId
                   OR a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId)
              AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                               WHERE bp.SetupID = r.SetupID AND bp.ProjectID = r.ProjectID AND bp.DoctorID = @DoctorId
                                 AND bp.PatientType = r.PatientType AND bp.PatientID = r.PatientID AND ISNULL(bp.Status, 1) = 1)
            ORDER BY r.AdmissionRequestDate DESC, r.AdmissionRequestNo DESC;
            """;
        return his.QueryAsync<MissedRow>(sql, new
        {
            his.SetupId, his.ProjectId, DoctorId = doctorId, From = from, ToExclusive = toExclusive, Today = today.Date,
            Types = surgicalTypes.Count > 0 ? surgicalTypes : ["Surgical"],
        }, ct);
    }

    /// <summary>
    /// SQL that is true when the reservation <paramref name="o"/> was operated on, from anything HIS records only once surgery happened,
    /// as the journey page reads it: an actual surgery start or end on the reservation, a surgery or room-out time on the pre-induction
    /// form, an operative report, a nursing operative report, or a recovery room note or Aldrete score.
    /// </summary>
    public static string OperatedSql(string o) => $"""
        {RealTime($"{o}.ActualSugeryStartTime")} OR {RealTime($"{o}.ActualSurgeryEndTime")}
        OR EXISTS (SELECT 1 FROM dbo.HIS_AnesthesiaPreInduction e WITH (NOLOCK)
                    WHERE e.SetupID = {o}.SetupID AND e.ProjectID = {o}.ProjectID AND e.OTReservationID = {o}.OTReservationID AND ISNULL(e.IsActive, 1) = 1
                      AND ({RealClock("e.SurgeryStartTime")} OR {RealClock("e.SurgeryEndTime")} OR {RealClock("e.RoomOutTime")}))
        OR EXISTS (SELECT 1 FROM dbo.HIS_OperationalReport e WITH (NOLOCK)
                    WHERE e.SetupID = {o}.SetupID AND e.ProjectID = {o}.ProjectID AND e.ReservationNo = {o}.OTReservationID AND ISNULL(e.IsActive, 1) = 1)
        OR EXISTS (SELECT 1 FROM dbo.INP_NursingOperativeReport e WITH (NOLOCK)
                    WHERE e.SetupID = {o}.SetupID AND e.ProjectID = {o}.ProjectID AND e.OTReservationID = {o}.OTReservationID)
        OR EXISTS (SELECT 1 FROM dbo.INP_RecoveryRoomNote e WITH (NOLOCK)
                    WHERE e.SetupID = {o}.SetupID AND e.ProjectID = {o}.ProjectID AND e.OTReservationID = {o}.OTReservationID)
        OR EXISTS (SELECT 1 FROM dbo.INP_RecoveryRoomAldreteScore e WITH (NOLOCK)
                    WHERE e.SetupID = {o}.SetupID AND e.ProjectID = {o}.ProjectID AND e.OTReservationID = {o}.OTReservationID)
        """;

    /// <summary>
    /// A text time (varchar, as HIS keeps OR times) that holds a real time: one that reads as a time other than 00:00 (HIS leaves 00:00, or
    /// 12:00 AM, in a time nobody entered), or that does not read as a time but has a digit other than 0 in it ("1420").
    /// </summary>
    private static string RealTime(string col) =>
        $"(CASE WHEN TRY_CONVERT(time, LTRIM(RTRIM({col}))) IS NOT NULL THEN CASE WHEN TRY_CONVERT(time, LTRIM(RTRIM({col}))) <> '00:00' THEN 1 ELSE 0 END"
        + $" WHEN {col} LIKE '%[1-9]%' THEN 1 ELSE 0 END) = 1";

    /// <summary>A date-time that carries a time of day (not the date alone, nor the empty 1900-01-01).</summary>
    private static string RealClock(string col) => $"({col} > '1900-01-02' AND CAST({col} AS time) <> '00:00')";

    public Task<IReadOnlyList<ContactRow>> ContactsAsync(IReadOnlyCollection<int> admissionRequestNos, CancellationToken ct)
    {
        if (admissionRequestNos.Count == 0) return Task.FromResult<IReadOnlyList<ContactRow>>([]);
        const string sql = """
            SELECT c.AdmissionRequestNo, c.LineItemNo, c.ORCommunicationDateTime AS [At], c.ORCommunicationType AS [Type],
                   NULLIF(dbo.fn_GetMemberName(@SetupId, c.ORCoordinatorID, 0), '') AS Coordinator,
                   NULLIF(LTRIM(RTRIM(c.ORCoordinatorNotes)), '') AS Notes, CAST(ISNULL(c.IsPatientResponsed, 0) AS bit) AS Responded,
                   NULLIF(LTRIM(RTRIM(c.PatientFeedback)), '') AS Feedback
            FROM dbo.INP_ORPatientCommunication c WITH (NOLOCK)
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.AdmissionRequestNo IN @Nos
            ORDER BY c.AdmissionRequestNo, c.ORCommunicationDateTime, c.LineItemNo
            """;
        return his.QueryAsync<ContactRow>(sql, new { his.SetupId, his.ProjectId, Nos = admissionRequestNos }, ct);
    }
}
