namespace OrTracker.Api.His;

/// <summary>
/// "My patients" (issue #2): the OR reservations of a doctor's patients. A patient is the doctor's when the doctor is the requesting
/// doctor, the admitting doctor, the primary surgeon, the booking doctor, or on the OR team of the reservation.
/// Patients the doctor has blocked (HIS_DoctorBlockedPatient) are left out, and so are anaesthesia-clinic reservations (OTID 999).
/// One place for the rule, so every screen applies it the same way.
///
/// To confirm in the HIS probe: whether INP_OTMedicalStaffDetail.MedicalStaffID holds a DoctorID (as here) or a SENTRY MemberID.
/// </summary>
public static class MyPatients
{
    /// <summary>
    /// A CTE called "mine" with the OTReservationID of each of the doctor's reservations that satisfy <paramref name="dateFilter"/>,
    /// a condition on the reservation "o". Parameters: @SetupId, @ProjectId, @DoctorId, and whatever the filter uses.
    /// </summary>
    public static string Cte(string dateFilter) => $"""
        WITH mine AS (
            SELECT o.OTReservationID
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND ({dateFilter})
              AND ISNULL(o.OTID, 0) <> 999 -- the anaesthesia-clinic booking of a surgery, not a surgery itself
              AND (o.PrimaryDoctorID = @DoctorId OR o.DoctorID = @DoctorId
                   OR EXISTS (SELECT 1 FROM dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
                               WHERE t.SetupID = o.SetupID AND t.ProjectID = o.ProjectID AND t.OTReservationID = o.OTReservationID
                                 AND t.MedicalStaffID = @DoctorId AND ISNULL(t.IsActive, 1) = 1)
                   OR EXISTS (SELECT 1 FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
                               WHERE r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
                                 AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId))
                   OR EXISTS (SELECT 1 FROM dbo.INP_Admission a WITH (NOLOCK)
                               WHERE a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
                                 AND (a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId)))
              AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient b WITH (NOLOCK)
                               WHERE b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.DoctorID = @DoctorId
                                 AND b.PatientType = o.PatientType AND b.PatientID = o.PatientID AND ISNULL(b.Status, 1) = 1)
        )
        """;

    /// <summary>The same rule for an OR booking request "b" that has no reservation yet (a condition to use in a WHERE).</summary>
    public const string BookingCondition = """
        (b.DoctorID = @DoctorId
         OR EXISTS (SELECT 1 FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
                     WHERE r.SetupID = b.SetupID AND r.ProjectID = b.ProjectID AND r.AdmissionRequestNo = b.AdmissionRequestNo
                       AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId)))
        AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                         WHERE bp.SetupID = b.SetupID AND bp.ProjectID = b.ProjectID AND bp.DoctorID = @DoctorId
                           AND bp.PatientType = b.PatientType AND bp.PatientID = b.PatientID AND ISNULL(bp.Status, 1) = 1)
        """;
}
