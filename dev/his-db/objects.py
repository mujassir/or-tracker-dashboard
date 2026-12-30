"""
The HIS objects the OR Tracker reads (issue #1, "Data access"). The dev database gets exactly these, as HIS defines them,
plus every table, function and view they use (found by build.py).
"""

# Stored procedures the app calls (read-only).
PROCEDURES = [
    # Doctor list and dashboard (#1, #2)
    "HIS_GetDoctorsBySpeciality",
    "HIS_GetDoctorInPatientSummary",
    "HIS_GetDoctorInPatientActivty",
    "INP_GetOTReservations",
    "INP_RPT_OTReservationList",
    # Patient and admission (#3, #4)
    "HIS_GetPatientInfo",
    "SP_GetPatientBasicInfo",
    "HIS_GetAllAdmissionRequest",
    "INP_PatientAdmissionRequestList",
    "RPT_GetPatientAdmissionInformation",
    "GetINPAdmissionDetails",
    # Journey (#4)
    "INP_GetORJourneySummary",
    "Get_LabOrdersByAdmissionNo",
    "INP_GetLabResultsForAdmission",
    "HIS_GetPatientLabResults",
    "INP_GetVitalSigns",
    "HIS_GetVitalSignsByPatient",
    "RPT_NursingOperativeReport",
    "RPT_GetOperationalProcedure",
    "Get_SurgicalSiteCheckListDetailByAdmissionNo",
    "HIS_GetProgNoteVitalSignForRecoveryRoomAssessment",
]

# Functions the app calls in its own queries.
FUNCTIONS = [
    "fn_HIS_GetPatientName",
    "fn_HIS_GetClinicName",
    "fn_HIS_GetDoctorName",
    "fn_GetSpecialityName",
    "fn_INP_GetOTProceduresDescription",
    "fn_GetMemberName",
    "fn_GetDoctorIDByMemberID",
    "fn_GetParameterDescription",
    "fn_HIS_GetCompanyName",
    "fn_INP_GetAllImplants",
    "fn_INP_GetMedicationsUsedInOR",
    "fn_IsOTReservationDone",
    "fn_IsSurgeryDone",
    "fn_LAB_GetSpecimenNameofTest",
    # A procedure's standard (needed) OR time: the speciality's, else the procedure's (HIS_DoctorSpecialityProcedureMapping, HIS_Procedure)
    "fn_HIS_GetProcedureSpecialityNeedTime",
]

# Tables the app reads with its own SQL (where no procedure exists).
TABLES = [
    "INP_AdmissionRequest", "INP_Admission", "HIS_Patient",
    "HIS_Doctor", "HIS_DoctorSpeciality", "HIS_DoctorClinic", "HIS_DoctorBlockedPatient", "HIS_Clinic", "STP_Parameter", "HIS_Employee",
    "INP_OTBookingRequest", "INP_ORPatientCommunication", "INP_OTReservation", "INP_OTProcedureMapping", "INP_OTMedicalStaffDetail", "INP_OTMain",
    "INP_OTSpecimen", "INP_ImplantDetail", "INP_OTReservationReason", "INP_OTReservationReasonLog", "HIS_Procedure", "HIS_ProcedureCategory",
    "His_PreAnesthesiaI", "His_PreAnesthesiaII", "His_PreAnesthesiaIII", "INP_AnesthesiaCarePlan", "HIS_AnestheticTechnique",
    "INP_IntraOpAnesthesia", "His_POSTOPAnestethologistNotes",
    "HIS_PreOperativeCheckList", "HIS_PreOperativeCheckListSupport", "INP_SurgicalSafetyCheckList", "EMR_ConsentFormLog",
    "INP_SurgicalSiteInfection",
    "HIS_OperationalReport", "INP_NursingOperativeReport",
    "INP_RecoveryRoomAldreteScore", "INP_RecoveryRoomMedication", "INP_RecoveryRoomAirwayOxygenTherapy", "INP_RecoveryRoomNote",
    "INP_ProgNoteVitalSign", "HIS_ProgNoteVitalSign",
    "LAB_OrderMain", "LAB_OrderDetail", "LAB_ResultValueBased", "LAB_ResultTextBased", "LAB_TestMain",
    "HIS_Company", "HIS_ApprovalMain", "HIS_ApprovalProcedure",
    # SME OR flow (#7): room times, NPO and pre-induction checks; pre-op radiology
    "HIS_AnesthesiaPreInduction", "HIS_RadReport",
    # Discharge (journey step 11)
    "INP_DischargeSummary", "INP_DischargeDiagnosis", "INP_DischargeMedicine", "INP_DischargePlanning", "INP_NursesDischarge",
    "HIS_ICD10_AM_DISEASE",
]

# The ER module's tables, apart from the rest: they go in their own scripts (50-er-schema.sql, 60-er-seed.sql), which are also added to
# a dev database made before the ER module.
ER_TABLES = [
    "INP_ERAssessment", "INP_ERDoctorAssign", "ER_ReferralDoctorDetail", "HIS_ProgNoteTriageScore", "HIS_AdaptedMachesterSupport",
    "HIS_ProgNoteApptEpisodeMapping", "HIS_NursingTransfer",
]
