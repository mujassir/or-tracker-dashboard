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
/// request or reservation. Not operated: no reservation of the request has an actual surgery start. Nothing ahead: no live OR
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
                   o.OTReservationID AS ReservationId, o.OperationDate, o.Status AS ReservationStatus,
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
                SELECT TOP 1 o.OTReservationID, o.OperationDate, o.Status, o.PrimaryDoctorID, o.DoctorID, o.AdmissionNo
                FROM dbo.INP_OTReservation o WITH (NOLOCK)
                WHERE o.SetupID = r.SetupID AND o.ProjectID = r.ProjectID AND o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999
                ORDER BY CASE WHEN ISNULL(o.Status, 0) IN (4, 5) THEN 1 ELSE 0 END, o.OperationDate DESC, o.OTReservationID DESC
            ) o
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID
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
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId
              AND r.AdmissionRequestDate >= @From AND r.AdmissionRequestDate < @ToExclusive
              AND (r.TypeOfAdmission IN @Types OR b.OTBookingRequestNo IS NOT NULL OR o.OTReservationID IS NOT NULL)
              -- Never operated on (HIS leaves 00:00 in a time nobody entered).
              AND NOT EXISTS (SELECT 1 FROM dbo.INP_OTReservation x WITH (NOLOCK)
                               WHERE x.SetupID = r.SetupID AND x.ProjectID = r.ProjectID AND x.AdmissionRequestNo = r.AdmissionRequestNo
                                 AND ISNULL(x.OTID, 0) <> 999 AND ISNULL(x.Status, 0) NOT IN (4, 5)
                                 AND NULLIF(NULLIF(LTRIM(RTRIM(x.ActualSugeryStartTime)), ''), '00:00') IS NOT NULL)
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
