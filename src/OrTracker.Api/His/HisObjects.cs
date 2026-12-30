namespace OrTracker.Api.His;

/// <summary>
/// Every HIS object the app reads, for the permission check in /api/health. A test keeps this list in step with the SQL in the code.
/// </summary>
public static class HisObjects
{
    /// <summary>Scalar functions in the HIS database: EXECUTE.</summary>
    public static readonly string[] Functions =
    [
        "fn_GetMemberName",
        "fn_GetParameterDescription",
        "fn_HIS_GetClinicName",
        "fn_HIS_GetCompanyName",
        "fn_HIS_GetDoctorName",
        "fn_HIS_GetProcedureSpecialityNeedTime", // a procedure's standard OR time (the speciality's, else the procedure's)
        "fn_HIS_GetPatientName",
    ];

    /// <summary>Tables in the HIS database: SELECT.</summary>
    public static readonly string[] Tables =
    [
        "EMR_ConsentFormLog",
        "ER_ReferralDoctorDetail", // the ER module: this, and the tables marked ER
        "HIS_AdaptedMachesterSupport", // ER
        "HIS_AnestheticTechnique",
        "HIS_AnesthesiaPreInduction",
        "HIS_ApprovalMain",
        "HIS_ApprovalProcedure",
        "HIS_Doctor",
        "HIS_DoctorBlockedPatient",
        "HIS_DoctorClinic",
        "HIS_DoctorSpeciality",
        "HIS_ICD10_AM_DISEASE",
        "HIS_NursingTransfer", // ER
        "HIS_OperationalReport",
        "HIS_Patient",
        "HIS_PreOperativeCheckList",
        "HIS_PreOperativeCheckListSupport",
        "HIS_Procedure",
        "HIS_ProgNoteApptEpisodeMapping", // ER
        "HIS_ProgNoteTriageScore", // ER
        "HIS_ProgNoteVitalSign", // ER
        "HIS_RadReport",
        "HIS_ProcedureCategory",
        "His_POSTOPAnestethologistNotes",
        "His_PreAnesthesiaI",
        "His_PreAnesthesiaII",
        "INP_Admission",
        "INP_AdmissionRequest",
        "INP_AnesthesiaCarePlan",
        "INP_DischargeDiagnosis",
        "INP_DischargeMedicine",
        "INP_DischargePlanning",
        "INP_DischargeSummary",
        "INP_ERAssessment", // ER
        "INP_ERDoctorAssign", // ER
        "INP_ImplantDetail",
        "INP_IntraOpAnesthesia",
        "INP_NursesDischarge",
        "INP_NursingOperativeReport",
        "INP_OTBookingRequest",
        "INP_ORPatientCommunication",
        "INP_OTMain",
        "INP_OTMedicalStaffDetail",
        "INP_OTProcedureMapping",
        "INP_OTReservation",
        "INP_OTReservationReason",
        "INP_OTSpecimen",
        "INP_ProgNoteVitalSign",
        "INP_RecoveryRoomAirwayOxygenTherapy",
        "INP_RecoveryRoomAldreteScore",
        "INP_RecoveryRoomMedication",
        "INP_RecoveryRoomNote",
        "INP_SurgicalSafetyCheckList",
        "INP_SurgicalSiteInfection",
        "LAB_OrderDetail",
        "LAB_OrderMain",
        "LAB_ResultTextBased",
        "LAB_ResultValueBased",
        "LAB_TestMain",
        "STP_Parameter",
    ];

    /// <summary>
    /// Tables in the SENTRY database: SELECT. SEC_Member is read by fn_GetMemberName (cross-database, so it needs its own grant), and
    /// with the role tables for the signed-in user's profile.
    /// </summary>
    public static readonly string[] SentryTables = ["SEC_ConsentForm", "SEC_Member", "SEC_MemberRoleRelation", "SEC_ProjectMemberRole", "SEC_Role"];
}
