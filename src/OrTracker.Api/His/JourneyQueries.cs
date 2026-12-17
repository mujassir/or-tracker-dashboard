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
    /// <summary>The procedures' standard OR time, minutes (<see cref="ProcedureStandardTime"/>); null when HIS has none.</summary>
    public int? StandardMinutes { get; init; }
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
    public string? BookingDoctor { get; init; }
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
    /// <summary>The insurer on the request (HIS_Company); null for a cash patient.</summary>
    public int? CompanyId { get; init; }
    public string? Insurer { get; init; }
}

public sealed class AdmissionDetailRow
{
    public int AdmissionNo { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public DateTime? DischargeDate { get; init; }
    public string? AdmittingDoctor { get; init; }
    public string? PerformingDoctor { get; init; }
    // varchar in HIS (room and bed codes such as "STAY ROOM"), not numbers.
    public string? RoomId { get; init; }
    public string? BedId { get; init; }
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
    /// <summary>The item's wording and its group, from HIS_PreOperativeCheckListSupport (SrNo = LineItemID); null when HIS has none.</summary>
    public string? ItemText { get; init; }
    public string? ItemGroup { get; init; }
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
    public int ConsentId { get; init; }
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

public sealed class EvaluationRow
{
    public int? ResultCode { get; init; }
    public string? Result { get; init; }
    public string? Asa { get; init; }
    public string? Evaluator1 { get; init; }
    public DateTime? EvaluatorDate1 { get; init; }
    public string? Comment1 { get; init; }
    public string? Evaluator2 { get; init; }
    public DateTime? EvaluatorDate2 { get; init; }
    public string? Comment2 { get; init; }
    public string? Evaluator3 { get; init; }
    public DateTime? EvaluatorDate3 { get; init; }
    public string? Comment3 { get; init; }
    public bool? ConsentTaken { get; init; }
    public bool? HighRiskConsentTaken { get; init; }
    public DateTime? CreatedOn { get; init; }
    public bool FromClinic { get; init; }
    /// <summary>His_PreAnesthesiaII.IsNPOPerGuidlines: the NPO (fasting) instruction given per the guidelines.</summary>
    public bool? NpoPerGuidelines { get; init; }
}

public sealed class AnesthesiaCarePlanRow
{
    public DateTime? PlanDate { get; init; }
    public string? Plan { get; init; }
    public string? CreatedBy { get; init; }
    public string? PreMedication { get; init; }
    public string? AdministrationMethods { get; init; }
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
    public DateTime? NoteDate { get; init; }
    public string? CreatedBy { get; init; }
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
    public string? AnaesthetistNote { get; init; }
    public string? NursesNote { get; init; }
    public string? AnalgesiaPlan { get; init; }
    public string? Reassessment { get; init; }
    public int? DischargeScore { get; init; }
    /// <summary>The ward nurse who took the patient over (INP_NursingOperativeReport.WardNurseId).</summary>
    public string? WardNurse { get; init; }
}

/// <summary>One Aldrete assessment in recovery: the total of its criteria.</summary>
public sealed class AldreteRoundRow
{
    public int Round { get; init; }
    public int Total { get; init; }
    /// <summary>The assessment's score on each criterion, by ScoreTypeID (see JourneyOptions.AldreteCriteria).</summary>
    public int? Score1 { get; init; }
    public int? Score2 { get; init; }
    public int? Score3 { get; init; }
    public int? Score4 { get; init; }
    public int? Score5 { get; init; }
    public string? Time { get; init; }
    public DateTime? At { get; init; }
}

/// <summary>The latest insurance approval of the admission request (HIS_ApprovalMain).</summary>
public sealed class ApprovalRow
{
    public int ApprovalNo { get; init; }
    public int? Status { get; init; }
    public string? StatusLabel { get; init; }
    public string? Insurer { get; init; }
    public string? InsurerApprovalNo { get; init; }
    public DateTime? SubmittedOn { get; init; }
    public DateTime? DecidedOn { get; init; }
    public DateTime? ValidTo { get; init; }
    public double? RequestedAmount { get; init; }
    public double? ApprovedAmount { get; init; }
    public string? Remarks { get; init; }
}

/// <summary>A radiology report of the patient before surgery (HIS_RadReport).</summary>
public sealed class RadReportRow
{
    public string? Study { get; init; }
    public DateTime? StudyOn { get; init; }
    public DateTime? ReportedOn { get; init; }
    public string? Findings { get; init; }
    public bool Reported { get; init; }
}

/// <summary>The anaesthesia-clinic appointment: the OTID 999 reservation of the admission request.</summary>
public sealed class AppointmentRow
{
    public DateTime? Date { get; init; }
    public string? TimeStart { get; init; }
    public string? Anaesthetist { get; init; }
    public DateTime? BookedOn { get; init; }
    public string? BookedBy { get; init; }
}

/// <summary>
/// The pre-op antibiotic, as the surgical site infection form records it (INP_SurgicalSiteInfection): whether one was given, which, and when.
/// </summary>
public sealed class AntibioticRow
{
    /// <summary>True: given (PreOpAntibioticYes); false: not given (PreOpAntibioticNo); null: neither ticked.</summary>
    public bool? Given { get; init; }
    public string? Antibiotic { get; init; }
    /// <summary>When it was given. HIS may keep the time alone (on 1900-01-01) or the date alone (00:00).</summary>
    public DateTime? GivenAt { get; init; }
    public DateTime? RecordedOn { get; init; }
    public string? RecordedBy { get; init; }
}

/// <summary>The anaesthetist's pre-induction record (HIS_AnesthesiaPreInduction): the room times and the checks before induction.</summary>
public sealed class PreInductionRow
{
    public DateTime? RoomIn { get; init; }
    public DateTime? RoomOut { get; init; }
    public DateTime? AnaesthesiaStart { get; init; }
    public DateTime? AnaesthesiaEnd { get; init; }
    public DateTime? SurgeryStart { get; init; }
    public DateTime? SurgeryEnd { get; init; }
    public bool? Reassessed { get; init; }
    public bool? ChartReviewed { get; init; }
    public bool? ConsentSigned { get; init; }
    public bool? Npo { get; init; }
    public string? NpoSince { get; init; }
    public bool? FullStomach { get; init; }
    public int? Pulse { get; init; }
    public int? Systolic { get; init; }
    public int? Diastolic { get; init; }
    public double? Spo2 { get; init; }
    public string? Temperature { get; init; }
    public string? Condition { get; init; }
    public string? Complications { get; init; }
    public string? Remarks { get; init; }
    public string? Anaesthetist { get; init; }
    public DateTime? CreatedOn { get; init; }
}

/// <summary>
/// The admission's discharge (step 11): the doctor's discharge summary (INP_DischargeSummary, the latest one HIS counts as written,
/// status 1 or 2 as fn_IsDischargeSummaryCreated reads it), the discharge plan (INP_DischargePlanning) and the nurse's discharge
/// (INP_NursesDischarge), the latest active record of each. Take-home medicines are counted only: their names are in the pharmacy
/// database, which the app does not read.
/// </summary>
public sealed class DischargeRow
{
    public int? DischargeNo { get; init; }
    public DateTime? SummaryDate { get; init; }
    public string? SummaryDoctor { get; init; }
    public DateTime? SummaryWrittenOn { get; init; }
    public DateTime? ActualDischargeDate { get; init; }
    public string? ActualDischargeBy { get; init; }
    public string? FinalDiagnosis { get; init; }
    public string? ConditionOnDischarge { get; init; }
    public string? SignificantFindings { get; init; }
    public string? Instructions { get; init; }
    public string? FollowUpPlan { get; init; }
    public string? Remarks { get; init; }
    public int? DaysStayed { get; init; }
    public int? DispositionCode { get; init; }
    public string? Disposition { get; init; }
    public bool Died { get; init; }
    public bool AgainstAdvice { get; init; }
    public int Medicines { get; init; }
    public DateTime? ExpectedDate { get; init; }
    public string? PlannedTo { get; init; }
    public string? CarePlan { get; init; }
    public bool? PatientInformed { get; init; }
    public DateTime? PlannedOn { get; init; }
    public string? PlannedBy { get; init; }
    public DateTime? NurseConfirmedOn { get; init; }
    public string? NurseDischargeTo { get; init; }
    public bool? MedicationExplained { get; init; }
    public DateTime? FollowUpAppointment { get; init; }
    public DateTime? NurseRecordedOn { get; init; }
    public string? Nurse { get; init; }
}

/// <summary>A discharge diagnosis: the ICD code and its name (the one written on the diagnosis, else the ICD list's).</summary>
public sealed class DischargeDiagnosisRow
{
    public string? Code { get; init; }
    public string? Description { get; init; }
    public bool Primary { get; init; }
    public string? Remarks { get; init; }
}

/// <summary>
/// What the detailed journey reads from HIS (issue #4). Every query is a read-only SELECT with NOLOCK,
/// filtered by SetupID and ProjectID. The reservation must belong to the doctor's patients (<see cref="MyPatients"/>).
/// </summary>
public interface IJourneyQueries
{
    Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct);
    /// <summary>The journey's core of a surgery request with no OR reservation (ReservationId 0), if it is one of the doctor's.</summary>
    Task<JourneyCoreRow?> CoreByRequestAsync(int doctorId, int admissionRequestNo, CancellationToken ct);
    Task<AdmissionRequestDetailRow?> AdmissionRequestAsync(int admissionRequestNo, CancellationToken ct);
    Task<AdmissionDetailRow?> AdmissionAsync(int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<LabOrderRow>> LabOrdersAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<LabResultRow>> LabResultsAsync(IReadOnlyCollection<int> orderNos, CancellationToken ct);
    Task<IReadOnlyList<JourneyVitalRow>> VitalsAsync(int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<ChecklistRow>> PreOpChecklistAsync(int reservationId, CancellationToken ct);
    Task<SafetyChecklistRow?> SafetyChecklistAsync(int reservationId, CancellationToken ct);
    Task<IReadOnlyList<ConsentRow>> ConsentsAsync(int patientId, DateTime? from, DateTime? to, CancellationToken ct);
    Task<PreAnesthesiaRow?> PreAnesthesiaAsync(int admissionRequestNo, int reservationId, CancellationToken ct);
    Task<EvaluationRow?> EvaluationAsync(int admissionRequestNo, int reservationId, CancellationToken ct);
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
    Task<IReadOnlyList<AldreteRoundRow>> AldreteRoundsAsync(int reservationId, CancellationToken ct);
    Task<ApprovalRow?> ApprovalAsync(int admissionRequestNo, int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<RadReportRow>> RadiologyAsync(byte patientType, int patientId, DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<AppointmentRow?> AppointmentAsync(int admissionRequestNo, CancellationToken ct);
    Task<PreInductionRow?> PreInductionAsync(int reservationId, CancellationToken ct);
    Task<AntibioticRow?> AntibioticAsync(int reservationId, CancellationToken ct);
    Task<DischargeRow?> DischargeAsync(int admissionNo, CancellationToken ct);
    Task<IReadOnlyList<DischargeDiagnosisRow>> DischargeDiagnosesAsync(int admissionNo, CancellationToken ct);
}

public sealed class JourneyQueries(HisDb his) : IJourneyQueries
{
    public async Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct)
    {
        var procedures = SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var standard = ProcedureStandardTime.Minutes(his.Options, "o.OTReservationID", "o.PrimaryDoctorID");
        var sql = MyPatients.Cte("o.OTReservationID = @ReservationId") + $$"""

            SELECT o.OTReservationID AS ReservationId, o.AdmissionRequestNo, o.AdmissionNo, o.PatientType, o.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, o.PatientType, o.PatientID, 0, 0) AS PatientName,
                   p.FirstName, p.LastName, p.Gender, p.DateofBirth AS DateOfBirth,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.AnesthesiaStartTime AS AnesthesiaStart, o.AnesthesiaEndTime AS AnesthesiaEnd,
                   o.AnesthesiaType, o.ASA AS Asa, b.SurgeryPriority AS Priority, o.Status, ot.Description AS Theatre,
                   o.PrimaryDoctorID AS SurgeonId, d.DoctorName AS Surgeon,
                   an.DoctorID AS AnaesthetistId, an.DoctorName AS Anaesthetist,
                   {{procedures}} AS Procedures, {{standard}} AS StandardMinutes,
                   o.BookedOn, dbo.fn_GetMemberName(@SetupId, o.BookedBy, 0) AS BookedByName,
                   o.ConfirmedOn, dbo.fn_GetMemberName(@SetupId, o.ConfirmedBy, 0) AS ConfirmedByName,
                   o.RescheduledOn, dbo.fn_GetMemberName(@SetupId, o.RescheduledBy, 0) AS RescheduledByName,
                   o.ArrivedOn, o.OTBookingRequestNo AS BookingNo,
                   b.RequestDate AS BookingRequestDate, b.PlannedSurgeryDateTime AS PlannedSurgery,
                   b.AssistanceDoctorIDs AS AssistantDoctors, b.Status AS BookingStatus,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, b.DoctorID, 0, 0) AS BookingDoctor,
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

    /// <summary>
    /// A surgery request that never reached the OR (a missed opportunity): the patient, the request's latest OT booking request and the
    /// admission it led to, with no reservation (ReservationId 0, no OR date). The doctor rule is the missed opportunities page's.
    /// </summary>
    public async Task<JourneyCoreRow?> CoreByRequestAsync(int doctorId, int admissionRequestNo, CancellationToken ct)
    {
        if (admissionRequestNo <= 0) return null;
        const string sql = """
            SELECT 0 AS ReservationId, r.AdmissionRequestNo, ISNULL(a.AdmissionNo, 0) AS AdmissionNo, r.PatientType, r.PatientID AS PatientId,
                   dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, r.PatientType, r.PatientID, 0, 0) AS PatientName,
                   p.FirstName, p.LastName, p.Gender, p.DateofBirth AS DateOfBirth,
                   CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 THEN 1 ELSE b.SurgeryPriority END AS Priority, 0 AS Status,
                   r.DoctorID AS SurgeonId, dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS Surgeon,
                   b.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.PlannedSurgeryDateTime AS PlannedSurgery,
                   b.AssistanceDoctorIDs AS AssistantDoctors, b.Status AS BookingStatus,
                   CASE WHEN b.DoctorID IS NOT NULL THEN dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, b.DoctorID, 0, 0) END AS BookingDoctor
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = r.SetupID AND p.ProjectID = r.ProjectID AND p.PatientType = r.PatientType AND p.PatientID = r.PatientID
            OUTER APPLY (
                SELECT TOP 1 b.OTBookingRequestNo, b.RequestDate, b.Status, b.PlannedSurgeryDateTime, b.SurgeryPriority, b.DoctorID, b.AssistanceDoctorIDs
                FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                WHERE b.SetupID = r.SetupID AND b.ProjectID = r.ProjectID AND b.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY CASE WHEN ISNULL(b.Status, 0) = 4 THEN 1 ELSE 0 END, b.RequestDate DESC, b.OTBookingRequestNo DESC
            ) b
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo, a.AdmittingDoctorID, a.PerformingDoctorID
                FROM dbo.INP_Admission a WITH (NOLOCK)
                WHERE a.SetupID = r.SetupID AND a.ProjectID = r.ProjectID AND a.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY a.AdmissionDate DESC
            ) a
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.AdmissionRequestNo = @No
              AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId OR b.DoctorID = @DoctorId
                   OR a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId)
              AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                               WHERE bp.SetupID = r.SetupID AND bp.ProjectID = r.ProjectID AND bp.DoctorID = @DoctorId
                                 AND bp.PatientType = r.PatientType AND bp.PatientID = r.PatientID AND ISNULL(bp.Status, 1) = 1)
            """;
        return (await his.QueryAsync<JourneyCoreRow>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId, No = admissionRequestNo }, ct))
            .FirstOrDefault();
    }

    public async Task<AdmissionRequestDetailRow?> AdmissionRequestAsync(int admissionRequestNo, CancellationToken ct)
    {
        if (admissionRequestNo <= 0) return null;
        const string sql = """
            SELECT r.AdmissionRequestNo, r.AdmissionRequestDate AS RequestDate, r.ExpectedAdmissionDate AS ExpectedAdmission,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0) AS RequestingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.AdmittingDoctorID, 0, 0) AS AdmittingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.ReferringDoctorID, 0, 0) AS ReferringDoctor,
                   r.Diagnosis, r.PlanofCare AS PlanOfCare, r.MainLineOfTreatement AS MainLineOfTreatment,
                   r.PreOperativeOrders AS PreOpOrders, r.OtherRiskFactors AS RiskFactors,
                   r.PastMedicalHistory, r.PastSurgicalHistory, r.EstimatedCost,
                   CAST(CASE WHEN r.EmergencyAdmissionReq = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.TypeOfAdmission, NULLIF(r.CompanyID, 0) AS CompanyId,
                   CASE WHEN r.CompanyID > 0 THEN NULLIF(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, r.CompanyID, 0, 0), '') END AS Insurer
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
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, a.AdmittingDoctorID, 0, 0) AS AdmittingDoctor,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, a.PerformingDoctorID, 0, 0) AS PerformingDoctor,
                   NULLIF(LTRIM(RTRIM(a.RoomID)), '') AS RoomId, NULLIF(LTRIM(RTRIM(a.BedID)), '') AS BedId,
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
            SELECT om.OrderNo, om.OrderDate, dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, om.DoctorId, 0, 0) AS OrderingDoctor, om.Status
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
                   dbo.fn_GetMemberName(@SetupId, od.SampleCollectedBy, 0) AS CollectedBy,
                   COALESCE(od.SampleReceivedOn, rv.SampleReceivedOn) AS ReceivedOn,
                   dbo.fn_GetMemberName(@SetupId, od.SampleReceivedBy, 0) AS ReceivedBy,
                   rv.ResultedOn, dbo.fn_GetMemberName(@SetupId, rv.ResultedBy, 0) AS ResultedBy,
                   rv.VerifiedOn, dbo.fn_GetMemberName(@SetupId, rv.VerifiedBy, 0) AS VerifiedBy
            FROM dbo.LAB_OrderDetail od WITH (NOLOCK)
            LEFT JOIN dbo.LAB_TestMain t WITH (NOLOCK) ON t.SetupID = od.SetupID AND t.ProjectID = od.ProjectID AND t.TestID = od.TestID
            LEFT JOIN dbo.LAB_ResultValueBased rv WITH (NOLOCK)
              ON rv.SetupID = od.SetupID AND rv.ProjectID = od.ProjectID AND rv.OrderNo = od.OrderNo AND rv.OrderLineItemNo = od.LineItemNo
            WHERE od.SetupID = @SetupId AND od.ProjectID = @ProjectId AND od.OrderNo IN @OrderNos
              -- A test with a text result (histopathology) is listed once, below; not also here as an empty value row.
              AND NOT EXISTS (SELECT 1 FROM dbo.LAB_ResultTextBased tx WITH (NOLOCK)
                              WHERE tx.SetupID = od.SetupID AND tx.ProjectID = od.ProjectID AND tx.OrderNo = od.OrderNo AND tx.OrderLineItemNo = od.LineItemNo)
            UNION ALL
            SELECT od.OrderNo, od.LineItemNo, od.TestID, t.TestCode, t.Description,
                   CAST(NULL AS nvarchar(100)), CAST(NULL AS varchar(20)), CAST(NULL AS varchar(30)),
                   CAST(NULL AS char(1)), CAST(NULL AS char(1)), CAST(tb.ResultData AS nvarchar(max)),
                   od.SampleCollectedOn, dbo.fn_GetMemberName(@SetupId, od.SampleCollectedBy, 0),
                   od.SampleReceivedOn, dbo.fn_GetMemberName(@SetupId, od.SampleReceivedBy, 0),
                   tb.ResultedOn, dbo.fn_GetMemberName(@SetupId, tb.ResultedBy, 0),
                   tb.VerifiedOn, dbo.fn_GetMemberName(@SetupId, tb.VerifiedBy, 0)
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
                   dbo.fn_GetMemberName(@SetupId, v.CreatedBy, 0) AS Nurse
            FROM dbo.INP_ProgNoteVitalSign v WITH (NOLOCK)
            WHERE v.SetupID = @SetupId AND v.ProjectID = @ProjectId AND v.AdmissionNo = @AdmissionNo
            ORDER BY v.VitalSignDate, v.LineItemNo
            """;
        return his.QueryAsync<JourneyVitalRow>(sql, new { his.SetupId, his.ProjectId, AdmissionNo = admissionNo }, ct);
    }

    public Task<IReadOnlyList<ChecklistRow>> PreOpChecklistAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT c.LineItemID AS LineItemId, s.CheckList AS ItemText, s.CheckListHeader AS ItemGroup, c.Comments, CAST(c.IsYes AS bit) AS IsYes,
                   c.EndorsedOn, dbo.fn_GetMemberName(@SetupId, c.EndorsedBy, 0) AS EndorsedBy,
                   c.ReceivedOn, dbo.fn_GetMemberName(@SetupId, c.ReceivedBy, 0) AS ReceivedBy
            FROM dbo.HIS_PreOperativeCheckList c WITH (NOLOCK)
            -- The item's wording, as the HIS screen shows it (the support table has no setup columns; one row per item number).
            OUTER APPLY (SELECT TOP 1 x.CheckList, x.CheckListHeader FROM dbo.HIS_PreOperativeCheckListSupport x WITH (NOLOCK)
                         WHERE x.SrNo = c.LineItemID ORDER BY x.OperativeCheckListType) s
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.OTReservationID = @Id AND ISNULL(c.IsActive, 1) = 1
            ORDER BY c.LineItemID
            """;
        return his.QueryAsync<ChecklistRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<SafetyChecklistRow?> SafetyChecklistAsync(int reservationId, CancellationToken ct)
    {
        // One row per checklist item; the verify columns carry the sign-off. The surgeon and the anaesthetist may sign on different
        // rows: each one's latest sign-off, from whichever row has it (as the patient list reads them).
        const string sql = """
            SELECT d.DoctorVerifyOn, dbo.fn_GetMemberName(@SetupId, d.DoctorVerifyBy, 0) AS DoctorVerifyBy,
                   a.AnesthtistVerifyOn AS AnaesthetistVerifyOn, dbo.fn_GetMemberName(@SetupId, a.AnesthtistVerifyBy, 0) AS AnaesthetistVerifyBy
            FROM (SELECT 1 AS One) x
            OUTER APPLY (SELECT TOP 1 s.DoctorVerifyOn, s.DoctorVerifyBy FROM dbo.INP_SurgicalSafetyCheckList s WITH (NOLOCK)
                          WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.OTReservationID = @Id AND s.DoctorVerifyOn IS NOT NULL
                          ORDER BY s.DoctorVerifyOn DESC) d
            OUTER APPLY (SELECT TOP 1 s.AnesthtistVerifyOn, s.AnesthtistVerifyBy FROM dbo.INP_SurgicalSafetyCheckList s WITH (NOLOCK)
                          WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.OTReservationID = @Id AND s.AnesthtistVerifyOn IS NOT NULL
                          ORDER BY s.AnesthtistVerifyOn DESC) a
            WHERE d.DoctorVerifyOn IS NOT NULL OR a.AnesthtistVerifyOn IS NOT NULL
            """;
        return (await his.QueryAsync<SafetyChecklistRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<ConsentRow>> ConsentsAsync(int patientId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        // EMR_ConsentFormLog has no admission link: take the patient's consents in the window around the surgery.
        // Status 2 = signed (EMR_SignConsentDetail sets it with EditedBy/EditedOn). Names as HIS reads them: SENTRY SEC_ConsentForm by ConsentID.
        const string sql = """
            SELECT c.ConsentID AS ConsentId, COALESCE(cf.ConsentName, c.ConsentType, 'Consent ' + CAST(c.ConsentID AS varchar(10))) AS ConsentName,
                   CASE WHEN c.Status = 2 THEN COALESCE(c.EditedOn, c.CreatedOn) END AS SignedOn,
                   CASE WHEN c.Status = 2 THEN dbo.fn_GetMemberName(@SetupId, COALESCE(c.EditedBy, c.CreatedBy), 0) END AS SignedBy
            FROM dbo.EMR_ConsentFormLog c WITH (NOLOCK)
            OUTER APPLY (SELECT TOP 1 f.ConsentName FROM SENTRY.dbo.SEC_ConsentForm f WITH (NOLOCK) WHERE f.ConsentID = c.ConsentID) cf
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.PatientID = @PatientId
              AND (@From IS NULL OR c.CreatedOn >= @From) AND (@To IS NULL OR c.CreatedOn < @To)
            ORDER BY c.CreatedOn
            """;
        return his.QueryAsync<ConsentRow>(sql, new { his.SetupId, his.ProjectId, PatientId = patientId, From = from, To = to }, ct);
    }

    /// <summary>
    /// The anaesthesia forms of the surgery: on the surgery's reservation, or (as HIS keeps them) on the anaesthesia-clinic
    /// reservation (OTID 999) of the same admission request. The clinic one wins, as in INP_GetORJourneySummary.
    /// </summary>
    private const string AnaesthesiaReservations = """
        FROM dbo.INP_OTReservation o WITH (NOLOCK)
        JOIN {0} x WITH (NOLOCK) ON x.SetupID = o.SetupID AND x.ProjectID = o.ProjectID AND x.OTReservationID = o.OTReservationID
        WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
          AND (o.OTReservationID = @Id OR (o.OTID = 999 AND o.AdmissionRequestNo = @Req AND @Req > 0))
          AND ISNULL(o.Status, 0) NOT IN (4, 5) AND ISNULL(x.IsActive, 1) = 1
        ORDER BY CASE WHEN o.OTID = 999 THEN 0 ELSE 1 END, x.CreatedOn DESC
        """;

    public async Task<PreAnesthesiaRow?> PreAnesthesiaAsync(int admissionRequestNo, int reservationId, CancellationToken ct)
    {
        var sql = """
            SELECT TOP 1 x.Allergies, x.CurrentMedication, x.PreviousAnesthesia,
                   CAST(NULL AS nvarchar(200)) AS Airway, x.LabResults, x.ECG AS Ecg, x.CXR AS Cxr, x.Echo,
                   CAST(NULL AS nvarchar(max)) AS Part2Notes, CAST(NULL AS nvarchar(max)) AS Part3Notes
            """ + "\n" + string.Format(AnaesthesiaReservations, "dbo.His_PreAnesthesiaI");
        return (await his.QueryAsync<PreAnesthesiaRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId, Req = admissionRequestNo }, ct)).FirstOrDefault();
    }

    /// <summary>The anaesthesia evaluation (His_PreAnesthesiaII). The result's label is HIS parameter group 1, type 143.</summary>
    public async Task<EvaluationRow?> EvaluationAsync(int admissionRequestNo, int reservationId, CancellationToken ct)
    {
        var sql = """
            SELECT TOP 1 x.EvaluationResult AS ResultCode,
                   NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, x.EvaluationResult, 0, 1), '') AS Result,
                   NULLIF(x.ASAPhysicalStatus, '') AS Asa,
                   NULLIF(x.Evalutor, '') AS Evaluator1, x.EvaluatorDate1, NULLIF(x.EvaluatorComment1, '') AS Comment1,
                   NULLIF(x.Evaluator2, '') AS Evaluator2, x.EvaluatorDate2, NULLIF(x.EvaluatorComment2, '') AS Comment2,
                   NULLIF(x.Evalutor3, '') AS Evaluator3, x.EvaluatorDate3, NULLIF(x.EvaluatorComment3, '') AS Comment3,
                   x.AnesthesiaConsentFormTaken AS ConsentTaken, x.HighRiskConsentFormTaken AS HighRiskConsentTaken,
                   x.CreatedOn, CAST(CASE WHEN o.OTID = 999 THEN 1 ELSE 0 END AS bit) AS FromClinic,
                   x.IsNPOPerGuidlines AS NpoPerGuidelines
            """ + "\n" + string.Format(AnaesthesiaReservations, "dbo.His_PreAnesthesiaII");
        return (await his.QueryAsync<EvaluationRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId, Req = admissionRequestNo }, ct)).FirstOrDefault();
    }

    public async Task<AnesthesiaCarePlanRow?> CarePlanAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1
                   DATEADD(minute, ISNULL(DATEDIFF(minute, 0, TRY_CONVERT(time, NULLIF(LTRIM(c.AnesthesiaCarePlanTime), ''))), 0),
                           CAST(c.AnesthesiaCarePlanDate AS datetime)) AS PlanDate,
                   c.AnesthesiaPlan AS [Plan], dbo.fn_GetMemberName(@SetupId, c.CreatedBy, 0) AS CreatedBy,
                   NULLIF(LTRIM(RTRIM(c.PreAnesthesiaMedication)), '') AS PreMedication,
                   NULLIF(LTRIM(RTRIM(c.AdministrationMethods)), '') AS AdministrationMethods
            FROM dbo.INP_AnesthesiaCarePlan c WITH (NOLOCK)
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.OTReservationID = @Id
            ORDER BY c.AnesthesiaCarePlanDate DESC, c.AnesthesiaCarePlanTime DESC, c.LineItemNo DESC
            """;
        return (await his.QueryAsync<AnesthesiaCarePlanRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<AnestheticTechniqueRow?> TechniqueAsync(int reservationId, CancellationToken ct)
    {
        // HIS keeps the technique as tick boxes; list the ticked ones (plus the free-text regional block).
        const string sql = """
            SELECT TOP 1
                   NULLIF(STUFF(
                       CASE WHEN t.IsGa = 1 THEN ', General' ELSE '' END
                     + CASE WHEN t.IsTiva = 1 THEN ', TIVA' ELSE '' END
                     + CASE WHEN t.IsSedatioin = 1 THEN ', Sedation' ELSE '' END
                     + CASE WHEN t.IsSAB = 1 OR t.IsSpinal = 1 THEN ', Spinal' ELSE '' END
                     + CASE WHEN t.IsEpidural = 1 THEN ', Epidural' ELSE '' END
                     + CASE WHEN t.IsCSE = 1 THEN ', Combined spinal-epidural' ELSE '' END
                     + CASE WHEN t.IsCaudal = 1 THEN ', Caudal' ELSE '' END
                     + CASE WHEN t.IsBier = 1 THEN ', Bier block' ELSE '' END
                     + CASE WHEN t.IsAxillary = 1 OR t.IsInterscalene = 1 OR t.IsSupraclavicular = 1 OR t.IsGemoral = 1
                                 OR t.IsAnkle = 1 OR t.IsWristBlock = 1 THEN ', Nerve block' ELSE '' END
                     + CASE WHEN NULLIF(LTRIM(t.RegionalAnesthesia), '') IS NOT NULL THEN ', ' + t.RegionalAnesthesia ELSE '' END
                     + CASE WHEN NULLIF(LTRIM(t.Block), '') IS NOT NULL THEN ', ' + t.Block ELSE '' END,
                     1, 2, ''), '') AS Technique,
                   NULLIF(t.LocalAnaesthetic, '') AS LocalAnaesthetic, NULLIF(t.Narcotic, '') AS Narcotic, NULLIF(t.Additive, '') AS Additive
            FROM dbo.HIS_AnestheticTechnique t WITH (NOLOCK)
            WHERE t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.OTReservationID = @Id AND ISNULL(t.IsActive, 1) = 1
            ORDER BY t.CreatedOn DESC
            """;
        return (await his.QueryAsync<AnestheticTechniqueRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<IntraOpReadingRow>> IntraOpReadingsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT r.[Time], r.ReadingType, r.ReadingValue, r.Unit
            FROM dbo.INP_IntraOpAnesthesia r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.OTReservationID = @Id
            ORDER BY r.[Time], r.LineItemNo
            """;
        return his.QueryAsync<IntraOpReadingRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<PostOpAnesthNoteRow?> PostOpAnesthNotesAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 n.AnestethologistNotes AS Notes, n.CreatedOn AS NoteDate, dbo.fn_GetMemberName(@SetupId, n.CreatedBy, 0) AS CreatedBy
            FROM dbo.His_POSTOPAnestethologistNotes n WITH (NOLOCK)
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id AND ISNULL(n.IsActive, 1) = 1
            ORDER BY n.CreatedOn DESC
            """;
        return (await his.QueryAsync<PostOpAnesthNoteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<OperativeReportRow?> OperativeReportAsync(int reservationId, CancellationToken ct)
    {
        // Wound class and counts come from the nursing operative report.
        const string sql = """
            SELECT TOP 1 r.PreOpDiagnosis, r.PostOpDiagnosis, r.Surgeon, r.Assistant, r.Anasthetist AS Anaesthetist,
                   r.Operation, r.Inasion AS Incision, r.Finding, r.SurgeryProcedure AS [Procedure],
                   r.PostOpInstruction, r.ComplicationDetail AS Complications, r.BloodLossDetail AS BloodLoss,
                   r.BloodTransfusedDetail AS BloodTransfused,
                   COALESCE(NULLIF(r.ScrubNurse, ''), dbo.fn_GetMemberName(@SetupId, n.ScrubNurseID, 0)) AS ScrubNurse,
                   COALESCE(NULLIF(r.CirculatingNurse, ''), dbo.fn_GetMemberName(@SetupId, n.CirculatingNurseID, 0)) AS CirculatingNurse,
                   CAST(n.WoundClass AS varchar(3)) AS WoundClass,
                   CASE WHEN n.OTReservationID IS NULL THEN NULL
                        WHEN n.IsSpongesCorrectFirst = 1 AND n.IsSpongesCorrectSecond = 1 AND n.IsSpongesCorrectThird = 1 THEN 'Correct'
                        ELSE 'Not confirmed' END AS SpongeCount,
                   CASE WHEN n.OTReservationID IS NULL OR n.IsNeedlesCorrectFirst IS NULL THEN NULL
                        WHEN n.IsNeedlesCorrectFirst = 1 AND n.IsNeedlesCorrectSecond = 1 AND n.IsNeedlesCorrectThird = 1 THEN 'Correct'
                        ELSE 'Not confirmed' END AS NeedleCount,
                   r.CreatedOn AS NoteDate, dbo.fn_GetMemberName(@SetupId, r.CreatedBy, 0) AS CreatedBy
            FROM dbo.HIS_OperationalReport r WITH (NOLOCK)
            LEFT JOIN dbo.INP_NursingOperativeReport n WITH (NOLOCK)
              ON n.SetupID = r.SetupID AND n.ProjectID = r.ProjectID AND n.OTReservationID = r.ReservationNo
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.ReservationNo = @Id AND ISNULL(r.IsActive, 1) = 1
            ORDER BY r.CreatedOn DESC
            """;
        return (await his.QueryAsync<OperativeReportRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<NursingOpReportRow?> NursingReportAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 NULLIF(n.Comments, '') AS Notes,
                   dbo.fn_GetMemberName(@SetupId, n.ScrubNurseID, 0) AS ScrubNurse,
                   dbo.fn_GetMemberName(@SetupId, n.CirculatingNurseID, 0) AS CirculatingNurse
            FROM dbo.INP_NursingOperativeReport n WITH (NOLOCK)
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id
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
            SELECT i.Description, NULLIF(i.Barcode, '') AS LotNumber, i.Quantity
            FROM dbo.INP_ImplantDetail i WITH (NOLOCK)
            WHERE i.SetupID = @SetupId AND i.ProjectID = @ProjectId AND i.OTReservationID = @Id
            ORDER BY i.LineItemNo
            """;
        return his.QueryAsync<ImplantRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public Task<IReadOnlyList<TeamMemberRow>> TeamAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT t.MedicalStaffID AS MedicalStaffId, t.MedicalStaffType,
                   COALESCE(d.DoctorName, dbo.fn_GetMemberName(@SetupId, t.MedicalStaffID, 0)) AS Name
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
        // One row per criterion (ScoreTypeID) per assessment (LineItemNo). Prefer the discharge score on the recovery note,
        // else the total of the latest assessment.
        const string sql = """
            SELECT TOP 1 COALESCE(rn.DischargeAldreteScore, x.Total) AS Score,
                   COALESCE(CASE WHEN rn.DischargeAldreteScore IS NOT NULL THEN rn.CreatedOn END, x.CreatedOn) AS ScoreDate,
                   dbo.fn_GetMemberName(@SetupId, COALESCE(nr.RecoveryNurseId, x.CreatedBy), 0) AS Nurse
            FROM (
                SELECT a.LineItemNo, SUM(CAST(a.Score AS int)) AS Total, MAX(a.CreatedOn) AS CreatedOn, MAX(a.CreatedBy) AS CreatedBy
                FROM dbo.INP_RecoveryRoomAldreteScore a WITH (NOLOCK)
                WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID = @Id
                GROUP BY a.LineItemNo
            ) x
            FULL JOIN (
                SELECT TOP 1 n.DischargeAldreteScore, n.CreatedOn FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
                WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id AND n.DischargeAldreteScore IS NOT NULL
                ORDER BY n.CreatedOn DESC
            ) rn ON 1 = 1
            OUTER APPLY (
                SELECT TOP 1 r.RecoveryNurseId FROM dbo.INP_NursingOperativeReport r WITH (NOLOCK)
                WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.OTReservationID = @Id
            ) nr
            ORDER BY x.LineItemNo DESC
            """;
        return (await his.QueryAsync<AldreteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<RecoveryMedRow>> RecoveryMedsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT m.Medication, m.Dosage, CAST(m.Route AS varchar(3)) AS Route, m.MedicationDateTime AS GivenAt
            FROM dbo.INP_RecoveryRoomMedication m WITH (NOLOCK)
            WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.OTReservationID = @Id
            ORDER BY m.MedicationDateTime, m.LineItemNo
            """;
        return his.QueryAsync<RecoveryMedRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    public async Task<RecoveryAirwayRow?> RecoveryAirwayAsync(int reservationId, CancellationToken ct)
    {
        // HIS stores airway type and oxygen route as codes; their labels are not in the HIS schema, so show the codes and times.
        const string sql = """
            SELECT TOP 1
                   CASE WHEN a.AirwayTypeID IS NULL AND a.AirwayIn IS NULL THEN NULL ELSE
                        'Type ' + ISNULL(CAST(a.AirwayTypeID AS varchar(3)), '?')
                        + ISNULL(', in ' + NULLIF(a.AirwayIn, ''), '') + ISNULL(', out ' + NULLIF(a.AirwayOut, ''), '') END AS Airway,
                   CASE WHEN a.OxygenTherapyRouteID IS NULL AND a.LMin IS NULL THEN NULL ELSE
                        ISNULL(CAST(a.LMin AS varchar(3)) + ' L/min', 'O2')
                        + ISNULL(', route ' + CAST(a.OxygenTherapyRouteID AS varchar(3)), '') + ISNULL(', off ' + NULLIF(a.[Off], ''), '') END AS Oxygen
            FROM dbo.INP_RecoveryRoomAirwayOxygenTherapy a WITH (NOLOCK)
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID = @Id
            ORDER BY a.LineItemNo DESC
            """;
        return (await his.QueryAsync<RecoveryAirwayRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<RecoveryNoteRow?> RecoveryNoteAsync(int reservationId, CancellationToken ct)
    {
        // Where the patient went is ticked on the nursing operative report.
        const string sql = """
            SELECT TOP 1 COALESCE(NULLIF(n.NursesNote, ''), n.AnesthesiologistNote) AS Note, n.CreatedOn AS NoteDate,
                   NULLIF(STUFF(CASE WHEN r.Transferred_Room = 1 THEN ', Room' ELSE '' END
                              + CASE WHEN r.Transferred_Ward = 1 THEN ', Ward' ELSE '' END
                              + CASE WHEN r.Transferred_Other = 1 THEN ', Other' ELSE '' END, 1, 2, ''), '') AS TransferredTo,
                   dbo.fn_GetMemberName(@SetupId, COALESCE(r.RecoveryNurseId, n.CreatedBy), 0) AS Nurse,
                   NULLIF(n.AnesthesiologistNote, '') AS AnaesthetistNote, NULLIF(n.NursesNote, '') AS NursesNote,
                   NULLIF(n.PostOperativeAnalgesiaPlan, '') AS AnalgesiaPlan, NULLIF(n.AnesthesiologistReAssessment, '') AS Reassessment,
                   CAST(n.DischargeAldreteScore AS int) AS DischargeScore,
                   CASE WHEN r.WardNurseId > 0 THEN dbo.fn_GetMemberName(@SetupId, r.WardNurseId, 0) END AS WardNurse
            FROM dbo.INP_RecoveryRoomNote n WITH (NOLOCK)
            LEFT JOIN dbo.INP_NursingOperativeReport r WITH (NOLOCK)
              ON r.SetupID = n.SetupID AND r.ProjectID = n.ProjectID AND r.OTReservationID = n.OTReservationID
            WHERE n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = @Id
            ORDER BY n.CreatedOn DESC
            """;
        return (await his.QueryAsync<RecoveryNoteRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public Task<IReadOnlyList<AldreteRoundRow>> AldreteRoundsAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT a.LineItemNo AS [Round], SUM(CAST(a.Score AS int)) AS Total, MAX(a.[Time]) AS [Time], MAX(a.CreatedOn) AS [At],
                   MAX(CASE WHEN a.ScoreTypeID = 1 THEN CAST(a.Score AS int) END) AS Score1,
                   MAX(CASE WHEN a.ScoreTypeID = 2 THEN CAST(a.Score AS int) END) AS Score2,
                   MAX(CASE WHEN a.ScoreTypeID = 3 THEN CAST(a.Score AS int) END) AS Score3,
                   MAX(CASE WHEN a.ScoreTypeID = 4 THEN CAST(a.Score AS int) END) AS Score4,
                   MAX(CASE WHEN a.ScoreTypeID = 5 THEN CAST(a.Score AS int) END) AS Score5
            FROM dbo.INP_RecoveryRoomAldreteScore a WITH (NOLOCK)
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.OTReservationID = @Id
            GROUP BY a.LineItemNo
            ORDER BY a.LineItemNo
            """;
        return his.QueryAsync<AldreteRoundRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct);
    }

    /// <summary>
    /// The latest insurance approval of the surgery (of the request or of its admission, <see cref="ApprovalLink"/>), as the planning board
    /// reads it. Its status label is HIS parameter group 4, type 2.
    /// </summary>
    public async Task<ApprovalRow?> ApprovalAsync(int admissionRequestNo, int admissionNo, CancellationToken ct)
    {
        if (admissionRequestNo <= 0 && admissionNo <= 0) return null;
        var sql = $$"""
            SELECT TOP 1 am.ApprovalNo, am.Status,
                   NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, am.Status, 0, 0), '') AS StatusLabel,
                   NULLIF(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, am.CompanyID, 0, 0), '') AS Insurer,
                   NULLIF(LTRIM(RTRIM(am.CompanyApprovalNo)), '') AS InsurerApprovalNo,
                   COALESCE(am.SubmitOn, am.ApprovalDate) AS SubmittedOn, COALESCE(am.ReceiptOn, am.FeedbackStatusOn) AS DecidedOn,
                   COALESCE(am.ValidTo, am.ExpiryDate) AS ValidTo, am.RequestedAmount, am.ActualApprovedAmount AS ApprovedAmount,
                   NULLIF(LTRIM(RTRIM(COALESCE(NULLIF(am.EApprovalRemarks, ''), NULLIF(am.Remarks1, ''), am.Remarks2))), '') AS Remarks
            FROM dbo.HIS_ApprovalMain am WITH (NOLOCK)
            OUTER APPLY (SELECT TOP 1 ad.ApprovalNo FROM dbo.INP_Admission ad WITH (NOLOCK)
                          WHERE ad.SetupID = @SetupId AND ad.ProjectID = @ProjectId AND ad.AdmissionNo = @AdmissionNo AND @AdmissionNo > 0) ad
            WHERE am.SetupID = @SetupId AND am.ProjectID = @ProjectId
              AND {{ApprovalLink.Sql("am", "@No", "@AdmissionNo", "ad.ApprovalNo")}}
            ORDER BY am.ApprovalDate DESC, am.ApprovalNo DESC
            """;
        return (await his.QueryAsync<ApprovalRow>(sql, new { his.SetupId, his.ProjectId, No = admissionRequestNo, AdmissionNo = admissionNo }, ct)).FirstOrDefault();
    }

    /// <summary>
    /// The patient's radiology in the window before surgery. HIS_RadReport links to the invoice, not the admission: take the
    /// patient's studies in the window. Reported when the report or findings are written.
    /// </summary>
    public Task<IReadOnlyList<RadReportRow>> RadiologyAsync(byte patientType, int patientId, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT COALESCE(NULLIF(pr.ProcedureName, ''), rr.ProcedureID) AS Study,
                   COALESCE(rr.StudyConductedOn, rr.CreatedOn) AS StudyOn,
                   CASE WHEN NULLIF(LTRIM(rr.ResultFindings), '') IS NOT NULL OR DATALENGTH(rr.ReportData) > 0 THEN COALESCE(rr.EditedOn, rr.CreatedOn) END AS ReportedOn,
                   NULLIF(LTRIM(RTRIM(rr.ResultFindings)), '') AS Findings,
                   CAST(CASE WHEN NULLIF(LTRIM(rr.ResultFindings), '') IS NOT NULL OR DATALENGTH(rr.ReportData) > 0 THEN 1 ELSE 0 END AS bit) AS Reported
            FROM dbo.HIS_RadReport rr WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Procedure pr WITH (NOLOCK) ON pr.SetupID = rr.SetupID AND pr.ProjectID = rr.ProjectID AND pr.ProcedureID = rr.ProcedureID
            WHERE rr.SetupID = @SetupId AND rr.ProjectID = @ProjectId AND rr.PatientType = @PatientType AND rr.PatientID = @PatientId
              AND COALESCE(rr.StudyConductedOn, rr.CreatedOn) >= @From AND COALESCE(rr.StudyConductedOn, rr.CreatedOn) < @To
            ORDER BY COALESCE(rr.StudyConductedOn, rr.CreatedOn)
            """;
        return his.QueryAsync<RadReportRow>(sql, new { his.SetupId, his.ProjectId, PatientType = patientType, PatientId = patientId, From = from, To = toExclusive }, ct);
    }

    public async Task<AppointmentRow?> AppointmentAsync(int admissionRequestNo, CancellationToken ct)
    {
        if (admissionRequestNo <= 0) return null;
        const string sql = """
            SELECT TOP 1 o.OperationDate AS [Date], NULLIF(LTRIM(o.TimeStart), '') AS TimeStart,
                   d.DoctorName AS Anaesthetist, o.BookedOn, dbo.fn_GetMemberName(@SetupId, o.BookedBy, 0) AS BookedBy
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND o.OTID = 999 AND o.AdmissionRequestNo = @No
              AND ISNULL(o.Status, 0) NOT IN (4, 5)
            ORDER BY o.OperationDate DESC, o.OTReservationID DESC
            """;
        return (await his.QueryAsync<AppointmentRow>(sql, new { his.SetupId, his.ProjectId, No = admissionRequestNo }, ct)).FirstOrDefault();
    }

    /// <summary>The pre-op antibiotic of the reservation: the latest surgical site infection form recorded for it.</summary>
    public async Task<AntibioticRow?> AntibioticAsync(int reservationId, CancellationToken ct)
    {
        if (reservationId <= 0) return null;
        const string sql = """
            SELECT TOP 1
                   CAST(CASE WHEN s.PreOpAntibioticYes = 1 THEN 1 WHEN s.PreOpAntibioticNo = 1 THEN 0 END AS bit) AS Given,
                   NULLIF(LTRIM(RTRIM(s.Antibiotic)), '') AS Antibiotic, s.PreOpAntibioticTime AS GivenAt,
                   COALESCE(s.EditedOn, s.CreatedOn) AS RecordedOn,
                   NULLIF(dbo.fn_GetMemberName(@SetupId, COALESCE(s.EditedBy, s.CreatedBy), 0), '') AS RecordedBy
            FROM dbo.INP_SurgicalSiteInfection s WITH (NOLOCK)
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.OTReservationID = @Id
            ORDER BY s.TransactionDate DESC, s.TransactionNo DESC
            """;
        return (await his.QueryAsync<AntibioticRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    public async Task<PreInductionRow?> PreInductionAsync(int reservationId, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1 p.RoomInTime AS RoomIn, p.RoomOutTime AS RoomOut, p.AnesthesiaStartTime AS AnaesthesiaStart, p.AnesthesiaEndTime AS AnaesthesiaEnd,
                   p.SurgeryStartTime AS SurgeryStart, p.SurgeryEndTime AS SurgeryEnd,
                   p.IsPatientReassessedpriortoanesthesia AS Reassessed, p.IsChartReviewed AS ChartReviewed, p.IsConsentSigned AS ConsentSigned,
                   p.IsNPO AS Npo, NULLIF(LTRIM(RTRIM(p.IsNPOsince)), '') AS NpoSince, p.IsFullStomach AS FullStomach,
                   p.Pulse, p.BPH AS Systolic, p.BPL AS Diastolic, p.SpO2 AS Spo2, NULLIF(LTRIM(p.[Temp]), '') AS Temperature,
                   NULLIF(p.AnaesthesiaCondition, '') AS Condition, NULLIF(p.AnaesthesiaComplications, '') AS Complications,
                   NULLIF(p.Remarks, '') AS Remarks,
                   COALESCE(NULLIF(LTRIM(p.Anesthetist), ''), d.DoctorName) AS Anaesthetist, p.CreatedOn
            FROM dbo.HIS_AnesthesiaPreInduction p WITH (NOLOCK)
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = p.SetupID AND d.ProjectID = p.ProjectID AND d.DoctorID = p.AnesthetistID
            WHERE p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND p.OTReservationID = @Id AND ISNULL(p.IsActive, 1) = 1
            ORDER BY p.CreatedOn DESC
            """;
        return (await his.QueryAsync<PreInductionRow>(sql, new { his.SetupId, his.ProjectId, Id = reservationId }, ct)).FirstOrDefault();
    }

    /// <summary>The discharge summary, plan and nurse's discharge of the admission; null when HIS has none of them.</summary>
    public async Task<DischargeRow?> DischargeAsync(int admissionNo, CancellationToken ct)
    {
        if (admissionNo <= 0) return null;
        const string sql = """
            SELECT ds.DischargeNo, ds.DischargeDate AS SummaryDate,
                   dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, ds.DoctorID, 0, 0) AS SummaryDoctor, ds.CreatedOn AS SummaryWrittenOn,
                   ds.ActualDischargeDate, NULLIF(dbo.fn_GetMemberName(@SetupId, ds.ActualDischargeby, 0), '') AS ActualDischargeBy,
                   ds.FinalDiagnosis, ds.ConditionOnDischarge, ds.SignificantFindings, ds.DischargeInstructions AS Instructions,
                   ds.FollowupPlan AS FollowUpPlan, ds.Remarks, ds.DaysStayed,
                   CAST(ds.DischargeDisposition AS int) AS DispositionCode,
                   CASE WHEN ds.DischargeDisposition > 0 THEN NULLIF(dbo.fn_GetParameterDescription(@SetupId, 7, 414, ds.DischargeDisposition, 0, 1), '') END AS Disposition,
                   CAST(ISNULL(ds.IsPatientDied, 0) AS bit) AS Died, CAST(ISNULL(ds.LAMA, 0) AS bit) AS AgainstAdvice,
                   ISNULL(med.N, 0) AS Medicines,
                   pl.ExpectedDate, pl.DischargeTo AS PlannedTo, pl.CarePlan, pl.InformedPatient AS PatientInformed,
                   pl.CreatedOn AS PlannedOn, NULLIF(dbo.fn_GetMemberName(@SetupId, pl.CreatedBy, 0), '') AS PlannedBy,
                   nd.ConfirmedDate AS NurseConfirmedOn, nd.DischargeTo AS NurseDischargeTo, nd.MedicationExplained,
                   nd.AppointmentDate AS FollowUpAppointment, nd.CreatedOn AS NurseRecordedOn,
                   NULLIF(dbo.fn_GetMemberName(@SetupId, nd.CreatedBy, 0), '') AS Nurse
            FROM (SELECT 1 AS One) one
            OUTER APPLY (SELECT TOP 1 * FROM dbo.INP_DischargeSummary x WITH (NOLOCK)
                         WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND x.AdmissionNo = @No AND x.Status IN (1, 2)
                         ORDER BY x.DischargeNo DESC) ds
            OUTER APPLY (SELECT COUNT(*) AS N FROM dbo.INP_DischargeMedicine m WITH (NOLOCK)
                         WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.DischargeNo = ds.DischargeNo AND ISNULL(m.Status, 0) <> 4) med
            OUTER APPLY (SELECT TOP 1 * FROM dbo.INP_DischargePlanning x WITH (NOLOCK)
                         WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND x.AdmissionNo = @No AND ISNULL(x.IsActive, 1) = 1
                         ORDER BY x.LineItemNo DESC) pl
            OUTER APPLY (SELECT TOP 1 * FROM dbo.INP_NursesDischarge x WITH (NOLOCK)
                         WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND x.AdmissionNo = @No AND ISNULL(x.IsActive, 1) = 1
                         ORDER BY x.LineItemNo DESC) nd
            WHERE ds.DischargeNo IS NOT NULL OR pl.AdmissionNo IS NOT NULL OR nd.AdmissionNo IS NOT NULL
            """;
        return (await his.QueryAsync<DischargeRow>(sql, new { his.SetupId, his.ProjectId, No = admissionNo }, ct)).FirstOrDefault();
    }

    /// <summary>The diagnoses on the admission's latest written discharge summary, primary first, in HIS's order.</summary>
    public Task<IReadOnlyList<DischargeDiagnosisRow>> DischargeDiagnosesAsync(int admissionNo, CancellationToken ct)
    {
        if (admissionNo <= 0) return Task.FromResult<IReadOnlyList<DischargeDiagnosisRow>>([]);
        const string sql = """
            SELECT NULLIF(LTRIM(RTRIM(d.CodeID)), '') AS Code,
                   COALESCE(NULLIF(LTRIM(RTRIM(d.DiagnosisDescription)), ''), icd.Ascii_Desc) AS Description,
                   CAST(ISNULL(d.IsPrimaryDiagnosis, 0) AS bit) AS [Primary], NULLIF(d.Remarks, '') AS Remarks
            FROM dbo.INP_DischargeDiagnosis d WITH (NOLOCK)
            LEFT JOIN dbo.HIS_ICD10_AM_DISEASE icd WITH (NOLOCK) ON icd.SetupID = d.SetupID AND icd.Code_Id = d.CodeID
            WHERE d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.AdmissionNo = @No AND ISNULL(d.IsActive, 1) = 1
              AND d.DischargeNo = (SELECT MAX(x.DischargeNo) FROM dbo.INP_DischargeSummary x WITH (NOLOCK)
                                   WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND x.AdmissionNo = @No AND x.Status IN (1, 2))
            ORDER BY CASE WHEN d.IsPrimaryDiagnosis = 1 THEN 0 ELSE 1 END, d.Sequence
            """;
        return his.QueryAsync<DischargeDiagnosisRow>(sql, new { his.SetupId, his.ProjectId, No = admissionNo }, ct);
    }
}
