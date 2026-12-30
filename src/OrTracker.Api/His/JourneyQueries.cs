namespace OrTracker.Api.His;

// ── Rows for the detailed journey (issue #4). Times HIS keeps as text stay text; JourneyService reads them with HisTime. ──

public sealed class JourneyCoreRow
{
    public int ReservationId { get; init; }
    public int AdmissionRequestNo { get; init; }
    public int AdmissionNo { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public DateTime? OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? TimeEnd { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public string? AnesthesiaStart { get; init; }
    public string? AnesthesiaEnd { get; init; }
    public int? AnesthesiaType { get; init; }
    public string? Asa { get; init; }
    public int? Priority { get; init; }
    public int Status { get; init; }
    public string? Theatre { get; init; }
    public int SurgeonId { get; init; }
    public string? Surgeon { get; init; }
    public int? AnaesthetistId { get; init; }
    public string? Anaesthetist { get; init; }
    public string? Procedures { get; init; }
    public DateTime? BookedOn { get; init; }
    public string? BookedByName { get; init; }
    public DateTime? ConfirmedOn { get; init; }
    public string? ConfirmedByName { get; init; }
    public DateTime? RescheduledOn { get; init; }
    public string? RescheduledByName { get; init; }
    public DateTime? ArrivedOn { get; init; }
    public int? BookingNo { get; init; }
    public DateTime? BookingRequestDate { get; init; }
    public DateTime? PlannedSurgery { get; init; }
    public string? AssistantDoctors { get; init; }
    public int? BookingStatus { get; init; }
    public string? RescheduleReason { get; init; }
    public string? CancelReason { get; init; }
}

public sealed class AdmissionRequestDetailRow
{
    public int AdmissionRequestNo { get; init; }
    public DateTime? RequestDate { get; init; }
    public DateTime? ExpectedAdmission { get; init; }
    public string? RequestingDoctor { get; init; }
    public string? AdmittingDoctor { get; init; }
    public string? ReferringDoctor { get; init; }
    public string? Diagnosis { get; init; }
    public string? PlanOfCare { get; init; }
    public string? MainLineOfTreatment { get; init; }
    public string? PreOpOrders { get; init; }
    public string? RiskFactors { get; init; }
    public string? PastMedicalHistory { get; init; }
    public string? PastSurgicalHistory { get; init; }
    public decimal? EstimatedCost { get; init; }
    public bool Emergency { get; init; }
    public string? TypeOfAdmission { get; init; }
}

public sealed class AdmissionDetailRow
{
    public int AdmissionNo { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public DateTime? DischargeDate { get; init; }
    public string? AdmittingDoctor { get; init; }
    public string? PerformingDoctor { get; init; }
    public int? RoomId { get; init; }
    public int? BedId { get; init; }
    public bool ConsentTaken { get; init; }
    public bool FromEr { get; init; }
    public bool InIcu { get; init; }
}

public sealed class LabOrderRow
{
    public int OrderNo { get; init; }
    public DateTime? OrderDate { get; init; }
    public string? OrderingDoctor { get; init; }
    public int Status { get; init; }
}

public sealed class LabResultRow
{
    public int OrderNo { get; init; }
    public int LineItemNo { get; init; }
    public int TestId { get; init; }
    public string? TestCode { get; init; }
    public string? TestName { get; init; }
    public string? Value { get; init; }
    public string? Unit { get; init; }
    public string? Range { get; init; }
    public string? Flag { get; init; }
    public string? CriticalFlag { get; init; }
    public string? TextResult { get; init; }
    public DateTime? CollectedOn { get; init; }
    public string? CollectedBy { get; init; }
    public DateTime? ReceivedOn { get; init; }
    public string? ReceivedBy { get; init; }
    public DateTime? ResultedOn { get; init; }
    public string? ResultedBy { get; init; }
    public DateTime? VerifiedOn { get; init; }
    public string? VerifiedBy { get; init; }
}

public sealed class JourneyVitalRow
{
    public int AdmissionNo { get; init; }
    public int LineItemNo { get; init; }
    public DateTime VitalSignDate { get; init; }
    public string? ActualTimeTaken { get; init; }
    public int? Systolic { get; init; }
    public int? Diastolic { get; init; }
    public int? Pulse { get; init; }
    public double? Temperature { get; init; }
    public int? Respiration { get; init; }
    public int? Spo2 { get; init; }
    public double? WeightKg { get; init; }
    public double? HeightCm { get; init; }
    public double? Bmi { get; init; }
    public int? PainScore { get; init; }
    public double? BloodSugar { get; init; }
    public int? Hews { get; init; }
    public string? Nurse { get; init; }
}

public sealed class ChecklistRow
{
    public int LineItemId { get; init; }
    public string? Comments { get; init; }
    public bool? IsYes { get; init; }
    public DateTime? EndorsedOn { get; init; }
    public string? EndorsedBy { get; init; }
    public DateTime? ReceivedOn { get; init; }
    public string? ReceivedBy { get; init; }
}

public sealed class SafetyChecklistRow
{
    public DateTime? DoctorVerifyOn { get; init; }
    public string? DoctorVerifyBy { get; init; }
    public DateTime? AnaesthetistVerifyOn { get; init; }
    public string? AnaesthetistVerifyBy { get; init; }
}

public sealed class ConsentRow
{
    public string? ConsentName { get; init; }
    public DateTime? SignedOn { get; init; }
    public string? SignedBy { get; init; }
}

public sealed class PreAnesthesiaRow
{
    public string? Allergies { get; init; }
    public string? CurrentMedication { get; init; }
    public string? PreviousAnesthesia { get; init; }
    public string? Airway { get; init; }
    public string? LabResults { get; init; }
    public string? Ecg { get; init; }
    public string? Cxr { get; init; }
    public string? Echo { get; init; }
    public string? Part2Notes { get; init; }
    public string? Part3Notes { get; init; }
}

public sealed class AnesthesiaCarePlanRow
{
    public DateTime? PlanDate { get; init; }
    public string? Plan { get; init; }
    public string? CreatedBy { get; init; }
}

public sealed class AnestheticTechniqueRow
{
    public string? Technique { get; init; }
    public string? LocalAnaesthetic { get; init; }
    public string? Narcotic { get; init; }
    public string? Additive { get; init; }
}

public sealed class IntraOpReadingRow
{
    public string? Time { get; init; }
    public string? ReadingType { get; init; }
    public string? ReadingValue { get; init; }
    public string? Unit { get; init; }
}

public sealed class PostOpAnesthNoteRow
{
    public string? Notes { get; init; }
    public DateTime? NoteDate { get; init; }
    public string? CreatedBy { get; init; }
}

public sealed class OperativeReportRow
{
    public string? PreOpDiagnosis { get; init; }
    public string? PostOpDiagnosis { get; init; }
    public string? Surgeon { get; init; }
    public string? Assistant { get; init; }
    public string? Anaesthetist { get; init; }
    public string? Operation { get; init; }
    public string? Incision { get; init; }
    public string? Finding { get; init; }
    public string? Procedure { get; init; }
    public string? PostOpInstruction { get; init; }
    public string? Complications { get; init; }
    public string? BloodLoss { get; init; }
    public string? BloodTransfused { get; init; }
    public string? ScrubNurse { get; init; }
    public string? CirculatingNurse { get; init; }
    public string? WoundClass { get; init; }
    public string? SpongeCount { get; init; }
    public string? NeedleCount { get; init; }
}

public sealed class NursingOpReportRow
{
    public string? Notes { get; init; }
    public string? ScrubNurse { get; init; }
    public string? CirculatingNurse { get; init; }
}

public sealed class SpecimenRow
{
    public string? Specimen { get; init; }
    public int Status { get; init; }
}

public sealed class ImplantRow
{
    public string? Description { get; init; }
    public string? LotNumber { get; init; }
    public int? Quantity { get; init; }
}

public sealed class TeamMemberRow
{
    public int MedicalStaffId { get; init; }
    public int MedicalStaffType { get; init; }
    public string? Name { get; init; }
}

public sealed class AldreteRow
{
    public int? Score { get; init; }
    public DateTime? ScoreDate { get; init; }
    public string? Nurse { get; init; }
}

public sealed class RecoveryMedRow
{
    public string? Medication { get; init; }
    public string? Dosage { get; init; }
    public string? Route { get; init; }
    public DateTime? GivenAt { get; init; }
}

public sealed class RecoveryAirwayRow
{
    public string? Airway { get; init; }
    public string? Oxygen { get; init; }
}

public sealed class RecoveryNoteRow
{
    public string? Note { get; init; }
    public DateTime? NoteDate { get; init; }
    public string? TransferredTo { get; init; }
    public string? Nurse { get; init; }
}

/// <summary>
/// What the detailed journey reads from HIS (issue #4). Every query is a read-only SELECT with NOLOCK,
/// filtered by SetupID and ProjectID. The reservation must belong to the doctor's patients (<see cref="MyPatients"/>).
/// </summary>
public interface IJourneyQueries
{
    Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct);
    Task<AdmissionRequestDetailRow?> AdmissionRequestAsync(int admissionRequestNo, CancellationToken ct);
    Task<AdmissionDetailRow?> AdmissionAsync(int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<LabOrderRow>> LabOrdersAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<LabResultRow>> LabResultsAsync(IReadOnlyCollection<int> orderNos, CancellationToken ct);
    Task<IReadOnlyList<JourneyVitalRow>> VitalsAsync(int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<ChecklistRow>> PreOpChecklistAsync(int reservationId, CancellationToken ct);
    Task<SafetyChecklistRow?> SafetyChecklistAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<ConsentRow>> ConsentsAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct);
    Task<PreAnesthesiaRow?> PreAnesthesiaAsync(int reservationId, CancellationToken ct);
    Task<AnesthesiaCarePlanRow?> CarePlanAsync(int reservationId, CancellationToken ct);
    Task<AnestheticTechniqueRow?> TechniqueAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<IntraOpReadingRow>> IntraOpReadingsAsync(int reservationId, CancellationToken ct);
    Task<PostOpAnesthNoteRow?> PostOpAnesthNotesAsync(int reservationId, CancellationToken ct);
    Task<OperativeReportRow?> OperativeReportAsync(int reservationId, CancellationToken ct);
    Task<NursingOpReportRow?> NursingReportAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<SpecimenRow>> SpecimensAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<ImplantRow>> ImplantsAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<TeamMemberRow>> TeamAsync(int reservationId, CancellationToken ct);
    Task<AldreteRow?> AldreteAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<RecoveryMedRow>> RecoveryMedsAsync(int reservationId, CancellationToken ct);
    Task<RecoveryAirwayRow?> RecoveryAirwayAsync(int reservationId, CancellationToken ct);
    Task<RecoveryNoteRow?> RecoveryNoteAsync(int reservationId, CancellationToken ct);
}

public sealed class JourneyQueries(HisDb his) : IJourneyQueries
{
    public async Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct)
    {
        var sql = MyPatients.Cte("o.OTReservationID = @ReservationId") + """

            SELECT o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.FirstName, p.LastName, p.Gender, p.DateofBirth AS DateOfBirth,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaStartTime AS AnesthesiaStart, o.AnesthesiaEndTime AS AnesthesiaEnd,
                   o.AnesthesiaType, o.ASA AS Asa, b.SurgeryPriority AS Priority, o.Status, ot.Description AS Theatre,
                   o.PrimaryDoctorID AS SurgeonId, d.DoctorName AS Surgeon,
                   an.DoctorID AS AnaesthetistId, an.DoctorName AS Anaesthetist,
                   dbo.fn_INP_GetOTProceduresDescription(@SetupId, @ProjectId, o.OTReservationID) AS Procedures,
                   o.BookedOn, dbo.fn_GetMemberName(@SetupId, o.BookedBy) AS BookedByName,
                   o.ConfirmedOn, dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy) AS ConfirmedByName,
                   o.RescheduledOn, dbo.fn_GetMemberName(@SetupId, o.RescheduledBy) AS RescheduledByName,
                   o.ArrivedOn, o.OTBookingRequestNo AS BookingNo,
                   b.RequestDate AS BookingRequestDate, b.PlannedSurgeryDateTime AS PlannedSurgery,
                   b.AssistanceDoctorIDs AS AssistantDoctors, b.Status AS BookingStatus,
                   CASE WHEN ISNULL(o.Status, 0) = 4 THEN rs.Description END AS CancelReason,
                   CASE WHEN o.RescheduledOn IS NOT NULL THEN rs.Description END AS RescheduleReason
            FROM mine m
            JOIN dbo.INP_OTReservation o WITH (NOLOCK)
              ON o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTReservationID = m.OTReservationID
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            OUTER APPLY (
                SELECT TOP 1 t.MedicalStaffID AS DoctorID, doc.DoctorName
                FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
                LEFT JOIN dbo.HIS_Doctor doc WITH (NOLOCK)
                  ON doc.SetupID = t.SetupID AND doc.ProjectID = t.ProjectID AND doc.DoctorID = t.MedicalStaffID
                WHERE t.SetupID = o.SetupID AND t.ProjectID = o.ProjectID AND t.OTReservationID = o.OTReservationID
                  AND t.MedicalStaffType = 2 AND ISNULL(t.IsActive, 1) = 1
                ORDER BY t.LineItemNo
            ) an
            OUTER APPLY (
                SELECT TOP 1 p2.Description
                FROM dbo.INP_OTReservationReason r WITH (NOLOCK)
                LEFT JOIN dbo.STP_Parameter p2 WITH (NOLOCK)
                  ON p2.SetupID = r.SetupID AND p2.ParameterType = r.ParameterType AND p2.ParameterCode = r.ParameterCode
                WHERE r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.ReservationNo = o.OTReservationID AND ISNULL(r.IsActive, 1) = 1
                ORDER BY r.CreatedOn DESC
            ) rs
            """;
        return (await his.QueryAsync<JourneyCoreRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, ReservationId = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<AdmissionRequestDetailRow?> AdmissionRequestAsync(int admissionRequestNo, CancellationToken ct)
    {
        if (admissionRequestNo <= 0) return null;
        const string sql = """
            SELECT r.AdmissionRequestNo, r.AdmissionRequestDate AS RequestDate, r.ExpectedAdmissionDate AS ExpectedAdmission,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0) AS RequestingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.AdmittingDoctorID, 0) AS AdmittingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.ReferringDoctorID, 0) AS ReferringDoctor,
                   r.Diagnosis, r.PlanofCare AS PlanOfCare, r.MainLineOfTreatement AS MainLineOfTreatment,
                   r.PreOperativeOrders AS PreOpOrders, r.OtherRiskFactors AS RiskFactors,
                   r.PastMedicalHistory, r.PastSurgicalHistory, r.EstimatedCost,
                   CAST(CASE WHEN r.EmergencyAdmissionReq = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.TypeOfAdmission
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.AdmissionRequestNo = @No
            """;
        return (await his.QueryAsync<AdmissionRequestDetailRow>(sql, new { his.SetupId, his.ProjectId, No = admissionRequestNo }, ct)).FirstOrDefault();
    }

    public async Task<AdmissionDetailRow?> AdmissionAsync(int admissionNo, CancellationToken ct)
    {
        if (admissionNo <= 0) return null;
        const string sql = """
            SELECT a.AdmissionNo, a.AdmissionDate, a.DischargeDate,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, a.AdmittingDoctorID, 0) AS AdmittingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, a.PerformingDoctorID, 0) AS PerformingDoctor,
                   a.RoomID AS RoomId, a.BedID AS BedId,
                   CAST(CASE WHEN a.IsPatientConsentTaken = 1 THEN 1 ELSE 0 END AS bit) AS ConsentTaken,
                   CAST(CASE WHEN a.IsPatientAdmittedFromER = 1 THEN 1 ELSE 0 END AS bit) AS FromEr,
                   CAST(CASE WHEN a.IsPatientInICU = 1 THEN 1 ELSE 0 END AS bit) AS InIcu
            FROM dbo.INP_Admission a WITH (NOLOCK)
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.AdmissionNo = @No
            """;
        return (await his.QueryAsync<AdmissionDetailRow>(sql, new { his.SetupId, his.ProjectId, No = admissionNo }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<LabOrderRow>> LabOrdersAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct)
    {
        const string sql = """
            SELECT om.OrderNo, om.OrderDate, dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, om.DoctorId, 0) AS OrderingDoctor, om.Status
            FROM dbo.LAB_OrderMain om WITH (NOLOCK)
            WHERE om.SetupID = @SetupId AND om.ProjectID = @ProjectId AND om.PatientType = @PatientType AND om.PatientID = @PatientId
              AND ISNULL(om.AdmissionNo, 0) IN (0, @AdmissionNo) AND ISNULL(om.Status, 0) <> 4
            ORDER BY om.OrderDate, om.OrderNo
            """;
        return his.QueryAsync<LabOrderRow>(sql, new { his.SetupId, his.ProjectId, PatientType = patientType, PatientId = patientId, AdmissionNo = admissionNo }, ct);
    }

    public Task<IReadOnlyList<LabResultRow>> LabResultsAsync(IReadOnlyCollection<int> orderNos, CancellationToken ct)
    {
        if (orderNos.Count == 0) return Task.FromResult<IReadOnlyList<LabResultRow>>([]);
        const string sql = """
            SELECT od.OrderNo, od.LineItemNo, od.TestID AS TestId, t.TestCode, t.Description AS TestName,
                   CAST(rv.ResultValue AS nvarchar(100)) AS Value, CAST(NULL AS varchar(20)) AS Unit, rv.ReferenceRange AS [Range],
                   rv.ResultValueFlag AS Flag, rv.ResultCriticalFlag AS CriticalFlag, CAST(NULL AS nvarchar(max)) AS TextResult,
                   COALESCE(od.SampleCollectedOn, rv.SampleCollectedOn) AS CollectedOn,
                   dbo.fn_GetMemberName(@SetupId, od.SampleCollectedBy) AS CollectedBy,
                   COALESCE(od.SampleReceivedOn, rv.SampleReceivedOn) AS ReceivedOn,
                   dbo.fn_GetMemberName(@SetupId, od.SampleReceivedBy) AS ReceivedBy,
                   rv.ResultedOn, dbo.fn_GetMemberName(@SetupId, rv.ResultedBy) AS ResultedBy,
                   rv.VerifiedOn, dbo.fn_GetMemberName(@SetupId, rv.VerifiedBy) AS VerifiedBy
            FROM dbo.LAB_OrderDetail od WITH (NOLOCK)
            LEFT JOIN dbo.LAB_TestMain t WITH (NOLOCK) ON t.SetupID = od.SetupID AND t.ProjectID = od.ProjectID AND t.TestID = od.TestID
            LEFT JOIN dbo.LAB_ResultValueBased rv WITH (NOLOCK)
              ON rv.SetupID = od.SetupID AND rv.ProjectID = od.ProjectID AND rv.OrderNo = od.OrderNo AND rv.OrderLineItemNo = od.LineItemNo
            WHERE od.SetupID = @SetupId AND od.ProjectID = @ProjectId AND od.OrderNo IN @OrderNos
            UNION ALL
            SELECT od.OrderNo, od.LineItemNo, od.TestID, t.TestCode, t.Description,
                   CAST(NULL AS nvarchar(100)), CAST(NULL AS varchar(20)), CAST(NULL AS varchar(30)),
                   CAST(NULL AS char(1)), CAST(NULL AS char(1)), CAST(tb.ResultData AS nvarchar(max)),
                   od.SampleCollectedOn, dbo.fn_GetMemberName(@SetupId, od.SampleCollectedBy),
                   od.SampleReceivedOn, dbo.fn_GetMemberName(@SetupId, od.SampleReceivedBy),
                   tb.ResultedOn, dbo.fn_GetMemberName(@SetupId, tb.ResultedBy),
                   tb.VerifiedOn, dbo.fn_GetMemberName(@SetupId, tb.VerifiedBy)
            FROM dbo.LAB_OrderDetail od WITH (NOLOCK)
            LEFT JOIN dbo.LAB_TestMain t WITH (NOLOCK) ON t.SetupID = od.SetupID AND t.ProjectID = od.ProjectID AND t.TestID = od.TestID
            JOIN dbo.LAB_ResultTextBased tb WITH (NOLOCK)
              ON tb.SetupID = od.SetupID AND tb.ProjectID = od.ProjectID AND tb.OrderNo = od.OrderNo AND tb.OrderLineItemNo = od.LineItemNo
            WHERE od.SetupID = @SetupId AND od.ProjectID = @ProjectId AND od.OrderNo IN @OrderNos
            ORDER BY OrderNo, LineItemNo
            """;
        return his.QueryAsync<LabResultRow>(sql, new { his.SetupId, his.ProjectId, OrderNos = orderNos }, ct);
    }

    public Task<IReadOnlyList<JourneyVitalRow>> VitalsAsync(int admissionNo, CancellationToken ct)
    {
        if (admissionNo <= 0) return Task.FromResult<IReadOnlyList<JourneyVitalRow>>([]);
        const string sql = """
            SELECT v.AdmissionNo, v.LineItemNo, v.VitalSignDate, v.ActualTimeTaken,
                   v.BloodPressureHigher AS Systolic, v.BloodPressureLower AS Diastolic, v.PulseBeatPerMinute AS Pulse,
                   v.TemperatureCelcius AS Temperature, v.RespirationBeatPerMinute AS Respiration, v.SAO2 AS Spo2,
                   v.WeightKg, v.HeightCm,
                   CASE WHEN v.WeightKg > 0 AND v.HeightCm > 0
                        THEN CAST(v.WeightKg / NULLIF(POWER(v.HeightCm / 100.0, 2), 0) AS float) END AS Bmi,
                   v.PainScore, CAST(NULL AS float) AS BloodSugar, v.HEWSScore AS Hews,
                   dbo.fn_GetMemberName(@SetupId, v.CreatedBy) AS Nurse
            FROM dbo.INP_ProgNoteVitalSign v WITH (NOLOCK)
            WHERE v.SetupID = @SetupId AND v.ProjectID = @ProjectId AND v.AdmissionNo = @AdmissionNo
            ORDER BY v.VitalSignDate, v.LineItemNo
            """;
        return his.QueryAsync<JourneyVitalRow>(sql, new { his.SetupId, his.ProjectId, AdmissionNo = admissionNo }, ct);
    }

    public Task<IReadOnlyList<ChecklistRow>> PreOpChecklistAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT c.LineItemID AS LineItemId, c.Comments, CAST(c.IsYes AS bit) AS IsYes,
                   c.EndorsedOn, dbo.fn_GetMemberName(@SetupId, c.EndorsedBy) AS EndorsedBy,
                   c.ReceivedOn, dbo.fn_GetMemberName(@SetupId, c.ReceivedBy) AS ReceivedBy
            FROM dbo.HIS_PreOperativeCheckList c WITH (NOLOCK)
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.OTReservationID = @Id AND ISNULL(c.IsActive, 1) = 1
            ORDER BY c.LineItemID
            """;
        return his.QueryAsync<ChecklistRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<SafetyChecklistRow?> SafetyChecklistAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 s.DoctorVerifyOn, dbo.fn_GetMemberName(@SetupId, s.DoctorVerifyBy) AS DoctorVerifyBy,
                   s.AnesthtistVerifyOn AS AnaesthetistVerifyOn, dbo.fn_GetMemberName(@SetupId, s.AnesthtistVerifyBy) AS AnaesthetistVerifyBy
            FROM dbo.INP_SurgicalSafetyCheckList s WITH (NOLOCK)
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.OTReservationID = @Id AND ISNULL(s.IsActive, 1) = 1
            ORDER BY s.DoctorVerifyOn DESC
            """;
        return (await his.QueryAsync<SafetyChecklistRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<ConsentRow>> ConsentsAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct)
    {
        const string sql = """
            SELECT COALESCE(cf.ConsentName, CAST(c.ConsentID AS varchar(20))) AS ConsentName,
                   c.CreatedOn AS SignedOn, dbo.fn_GetMemberName(@SetupId, c.CreatedBy) AS SignedBy
            FROM dbo.EMR_ConsentFormLog c WITH (NOLOCK)
            LEFT JOIN SENTRY.dbo.SEC_ConsentForm cf WITH (NOLOCK) ON cf.SetupID = c.SetupID AND cf.ConsentID = c.ConsentID
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.PatientType = @PatientType AND c.PatientID = @PatientId
              AND (ISNULL(c.AdmissionNo, 0) IN (0, @AdmissionNo) OR @AdmissionNo = 0)
            ORDER BY c.CreatedOn
            """;
        return his.QueryAsync<ConsentRow>(sql, new { his.SetupId, his.ProjectId, PatientType = patientType, PatientId = patientId, AdmissionNo = admissionNo }, ct);
    }

    public async Task<PreAnesthesiaRow?> PreAnesthesiaAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 i.Allergies, i.CurrentMedication, i.PreviousAnesthesia,
                   CAST(NULL AS nvarchar(200)) AS Airway, i.LabResults, i.ECG AS Ecg, i.CXR AS Cxr, i.Echo,
                   CAST(NULL AS nvarchar(max)) AS Part2Notes, CAST(NULL AS nvarchar(max)) AS Part3Notes
            FROM dbo.His_PreAnesthesiaI i WITH (NOLOCK)
            WHERE i.SetupID = @SetupId AND i.ProjectID = @ProjectId AND i.OTReservationID = @Id AND ISNULL(i.IsActive, 1) = 1
            """;
        return (await his.QueryAsync<PreAnesthesiaRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<AnesthesiaCarePlanRow?> CarePlanAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 c.CarePlanDate AS PlanDate, c.CarePlan AS Plan, dbo.fn_GetMemberName(@SetupId, c.CreatedBy) AS CreatedBy
            FROM dbo.INP_AnesthesiaCarePlan c WITH (NOLOCK)
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.OTReservationID = @Id AND ISNULL(c.IsActive, 1) = 1
            ORDER BY c.CarePlanDate DESC
            """;
        return (await his.QueryAsync<AnesthesiaCarePlanRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<AnestheticTechniqueRow?> TechniqueAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 t.Technique, t.LocalAnaesthetic, t.Narcotic, t.Additive
            FROM dbo.HIS_AnestheticTechnique t WITH (NOLOCK)
            WHERE t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.OTReservationID = @Id AND ISNULL(t.IsActive, 1) = 1
            """;
        return (await his.QueryAsync<AnestheticTechniqueRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<IntraOpReadingRow>> IntraOpReadingsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT r.[Time], r.ReadingType, r.ReadingValue, r.Unit
            FROM dbo.INP_IntraOpAnesthesia r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.OTReservationID = @Id AND ISNULL(r.IsActive, 1) = 1
            ORDER BY r.[Time], r.LineItemNo
            """;
        return his.QueryAsync<IntraOpReadingRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<PostOpAnesthNoteRow?> PostOpAnesthNotesAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 n.Notes, n.CreatedOn AS NoteDate, dbo.fn_GetMemberName(@SetupId, n.CreatedBy) AS CreatedBy
            FROM dbo.His_POSTOPAnestethologistNotes n WITH (NOLOCK)
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id AND ISNULL(n.IsActive, 1) = 1
            ORDER BY n.CreatedOn DESC
            """;
        return (await his.QueryAsync<PostOpAnesthNoteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<OperativeReportRow?> OperativeReportAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 r.PreOpDiagnosis, r.PostOpDiagnosis, r.Surgeon, r.Assistant, r.Anasthetist AS Anaesthetist,
                   r.Operation, r.Inasion AS Incision, r.Finding, r.SurgeryProcedure AS [Procedure],
                   r.PostOpInstruction, r.ComplicationDetail AS Complications, r.BloodLossDetail AS BloodLoss,
                   CAST(NULL AS nvarchar(200)) AS BloodTransfused, r.ScrubNurse, r.CirculatingNurse,
                   CAST(NULL AS nvarchar(50)) AS WoundClass, CAST(NULL AS nvarchar(50)) AS SpongeCount, CAST(NULL AS nvarchar(50)) AS NeedleCount
            FROM dbo.HIS_OperationalReport r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.ReservationNo = @Id
            """;
        return (await his.QueryAsync<OperativeReportRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<NursingOpReportRow?> NursingReportAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 n.Notes, n.ScrubNurse, n.CirculatingNurse
            FROM dbo.INP_NursingOperativeReport n WITH (NOLOCK)
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id AND ISNULL(n.IsActive, 1) = 1
            """;
        return (await his.QueryAsync<NursingOpReportRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<SpecimenRow>> SpecimensAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT s.Specimen, s.Status
            FROM dbo.INP_OTSpecimen s WITH (NOLOCK)
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.OTReservationID = @Id
            ORDER BY s.LineItemNo
            """;
        return his.QueryAsync<SpecimenRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public Task<IReadOnlyList<ImplantRow>> ImplantsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT i.Description, i.LotNumber, i.Quantity
            FROM dbo.INP_ImplantDetail i WITH (NOLOCK)
            WHERE i.SetupID = @SetupId AND i.ProjectID = @ProjectId AND i.OTReservationID = @Id AND ISNULL(i.IsActive, 1) = 1
            ORDER BY i.LineItemNo
            """;
        return his.QueryAsync<ImplantRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public Task<IReadOnlyList<TeamMemberRow>> TeamAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT t.MedicalStaffID AS MedicalStaffId, t.MedicalStaffType,
                   COALESCE(d.DoctorName, dbo.fn_GetMemberName(@SetupId, t.MedicalStaffID)) AS Name
            FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK)
              ON d.SetupID = t.SetupID AND d.ProjectID = t.ProjectID AND d.DoctorID = t.MedicalStaffID
            WHERE t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.OTReservationID = @Id AND ISNULL(t.IsActive, 1) = 1
            ORDER BY t.LineItemNo
            """;
        return his.QueryAsync<TeamMemberRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<AldreteRow?> AldreteAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 a.TotalScore AS Score, a.CreatedOn AS ScoreDate, dbo.fn_GetMemberName(@SetupId, a.RecoveryNurseId) AS Nurse
            FROM dbo.INP_RecoveryRoomAldreteScore a WITH (NOLOCK)
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID = @Id AND ISNULL(a.IsActive, 1) = 1
            ORDER BY a.CreatedOn DESC
            """;
        return (await his.QueryAsync<AldreteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<RecoveryMedRow>> RecoveryMedsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT m.Medication, m.Dosage, m.Route, m.MedicationDateTime AS GivenAt
            FROM dbo.INP_RecoveryRoomMedication m WITH (NOLOCK)
            WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.OTReservationID = @Id AND ISNULL(m.IsActive, 1) = 1
            ORDER BY m.MedicationDateTime
            """;
        return his.QueryAsync<RecoveryMedRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<RecoveryAirwayRow?> RecoveryAirwayAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 a.Airway, a.OxygenTherapy AS Oxygen
            FROM dbo.INP_RecoveryRoomAirwayOxygenTherapy a WITH (NOLOCK)
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID = @Id AND ISNULL(a.IsActive, 1) = 1
            """;
        return (await his.QueryAsync<RecoveryAirwayRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<RecoveryNoteRow?> RecoveryNoteAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 n.Note, n.CreatedOn AS NoteDate, n.TransferredTo, dbo.fn_GetMemberName(@SetupId, n.RecoveryNurseId) AS Nurse
            FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id AND ISNULL(n.IsActive, 1) = 1
            ORDER BY n.CreatedOn DESC
            """;
        return (await his.QueryAsync<RecoveryNoteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }
}
