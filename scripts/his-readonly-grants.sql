-- OR Tracker: read-only access for the app's SQL login on a HIS server. Run as a DBA in SSMS.
-- 1. Replace or_tracker_ro with the app's login, HISGENX with the HIS database and SENTRY with the SENTRY database
--    of this hospital (as in the connection string and /api/health).
-- 2. Run. It grants SELECT on the tables and EXECUTE on the functions the app reads, nothing else: no write access,
--    and no EXECUTE on procedures (EXECUTE on the whole schema would also allow HIS procedures that write).
-- 3. Open /api/health in the app: missingPermissions must be empty.
-- Keep in step with src/OrTracker.Api/His/HisObjects.cs (a test checks it).

USE HISGENX;
GO
IF USER_ID('or_tracker_ro') IS NULL CREATE USER or_tracker_ro FOR LOGIN or_tracker_ro;
GO

GRANT EXECUTE ON dbo.fn_GetMemberName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_GetParameterDescription TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_GetSpecialityName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_HIS_GetClinicName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_HIS_GetDoctorName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_HIS_GetPatientName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_HIS_GetProcedureName TO or_tracker_ro;
GRANT EXECUTE ON dbo.fn_INP_GetOTProceduresDescription TO or_tracker_ro;

GRANT SELECT ON dbo.EMR_ConsentFormLog TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_AnestheticTechnique TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_Doctor TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_DoctorBlockedPatient TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_DoctorClinic TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_DoctorSpeciality TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_OperationalReport TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_Patient TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_PreOperativeCheckList TO or_tracker_ro;
GRANT SELECT ON dbo.HIS_Procedure TO or_tracker_ro;
GRANT SELECT ON dbo.His_POSTOPAnestethologistNotes TO or_tracker_ro;
GRANT SELECT ON dbo.His_PreAnesthesiaI TO or_tracker_ro;
GRANT SELECT ON dbo.His_PreAnesthesiaII TO or_tracker_ro;
GRANT SELECT ON dbo.INP_Admission TO or_tracker_ro;
GRANT SELECT ON dbo.INP_AdmissionRequest TO or_tracker_ro;
GRANT SELECT ON dbo.INP_AnesthesiaCarePlan TO or_tracker_ro;
GRANT SELECT ON dbo.INP_ImplantDetail TO or_tracker_ro;
GRANT SELECT ON dbo.INP_IntraOpAnesthesia TO or_tracker_ro;
GRANT SELECT ON dbo.INP_NursingOperativeReport TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTBookingRequest TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTMain TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTMedicalStaffDetail TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTProcedureMapping TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTReservation TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTReservationReason TO or_tracker_ro;
GRANT SELECT ON dbo.INP_OTSpecimen TO or_tracker_ro;
GRANT SELECT ON dbo.INP_ProgNoteVitalSign TO or_tracker_ro;
GRANT SELECT ON dbo.INP_RecoveryRoomAirwayOxygenTherapy TO or_tracker_ro;
GRANT SELECT ON dbo.INP_RecoveryRoomAldreteScore TO or_tracker_ro;
GRANT SELECT ON dbo.INP_RecoveryRoomMedication TO or_tracker_ro;
GRANT SELECT ON dbo.INP_RecoveryRoomNote TO or_tracker_ro;
GRANT SELECT ON dbo.INP_SurgicalSafetyCheckList TO or_tracker_ro;
GRANT SELECT ON dbo.LAB_OrderDetail TO or_tracker_ro;
GRANT SELECT ON dbo.LAB_OrderMain TO or_tracker_ro;
GRANT SELECT ON dbo.LAB_ResultTextBased TO or_tracker_ro;
GRANT SELECT ON dbo.LAB_ResultValueBased TO or_tracker_ro;
GRANT SELECT ON dbo.LAB_TestMain TO or_tracker_ro;
GRANT SELECT ON dbo.STP_Parameter TO or_tracker_ro;
GO

USE SENTRY;
GO
IF USER_ID('or_tracker_ro') IS NULL CREATE USER or_tracker_ro FOR LOGIN or_tracker_ro;
GO
GRANT SELECT ON dbo.SEC_ConsentForm TO or_tracker_ro;
GRANT SELECT ON dbo.SEC_Member TO or_tracker_ro;
GO
