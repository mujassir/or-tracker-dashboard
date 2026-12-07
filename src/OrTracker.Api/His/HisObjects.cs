namespace OrTracker.Api.His;

/// <summary>
/// Every HIS object the app reads, for the read-only login's grants (scripts/his-readonly-grants.sql) and the permission check
/// in /api/health. A test keeps this list in step with the SQL in the code.
/// </summary>
public static class HisObjects
{
    /// <summary>Scalar functions in the HIS database: EXECUTE. fn_HIS_GetProcedureName is called by fn_INP_GetOTProceduresDescription.</summary>
    public static readonly string[] Functions =
    [
        "fn_GetMemberName",
        "fn_GetParameterDescription",
        "fn_GetSpecialityName",
        "fn_HIS_GetClinicName",
        "fn_HIS_GetDoctorName",
        "fn_HIS_GetPatientName",
        "fn_HIS_GetProcedureName",
        "fn_INP_GetOTProceduresDescription",
    ];

    /// <summary>Tables in the HIS database: SELECT.</summary>
    public static readonly string[] Tables =
    [
        "EMR_ConsentFormLog",
        "HIS_AnestheticTechnique",
        "HIS_Doctor",
        "HIS_DoctorBlockedPatient",
        "HIS_DoctorClinic",
        "HIS_DoctorSpeciality",
        "HIS_OperationalReport",
        "HIS_Patient",
        "HIS_PreOperativeCheckList",
        "HIS_Procedure",
        "His_POSTOPAnestethologistNotes",
        "His_PreAnesthesiaI",
        "His_PreAnesthesiaII",
        "INP_Admission",
        "INP_AdmissionRequest",
        "INP_AnesthesiaCarePlan",
        "INP_ImplantDetail",
        "INP_IntraOpAnesthesia",
        "INP_NursingOperativeReport",
        "INP_OTBookingRequest",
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
        "LAB_OrderDetail",
        "LAB_OrderMain",
        "LAB_ResultTextBased",
        "LAB_ResultValueBased",
        "LAB_TestMain",
        "STP_Parameter",
    ];

    /// <summary>Tables in the SENTRY database: SELECT. SEC_Member is read by fn_GetMemberName (cross-database, so it needs its own grant).</summary>
    public static readonly string[] SentryTables = ["SEC_ConsentForm", "SEC_Member"];
}
