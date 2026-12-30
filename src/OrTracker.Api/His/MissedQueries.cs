namespace OrTracker.Api.His;

/// <summary>A surgery request that never led to surgery, with what HIS has on how far it got.</summary>
public sealed class MissedRow
{
    public int AdmissionRequestNo { get; init; }
    public DateTime RequestDate { get; init; }
    public int? RequestStatus { get; init; }
    /// <summary>The doctors with a part in the request (the doctor rule): requesting and admitting, booking, surgeon and reservation doctor, admission's.</summary>
    public int? RequestDoctorId { get; init; }
    public int? RequestAdmittingId { get; init; }
    public int? BookingDoctorId { get; init; }
    public int? SurgeonId { get; init; }
    public int? ReservationDoctorId { get; init; }
    public int? AdmittingDoctorId { get; init; }
    public int? PerformingDoctorId { get; init; }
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

/// <summary>A patient a doctor is blocked from (HIS_DoctorBlockedPatient): the doctor's lists leave the patient out.</summary>
public sealed class BlockedRow
{
    public int DoctorId { get; init; }
    public byte PatientType { get; init; }
    public int PatientId { get; init; }
}

/// <summary>An active doctor (not a HIS dummy doctor), with the specialty as the Doctors page reads it.</summary>
public sealed class MissedDoctorRow
{
    public int DoctorId { get; init; }
    public string DoctorName { get; init; } = "";
    public string? Specialty { get; init; }
}

public interface IMissedQueries
{
    /// <summary>The doctor's missed opportunities; with no doctor, every doctor's (without the display-only columns, names and procedures).</summary>
    Task<IReadOnlyList<MissedRow>> CasesAsync(int? doctorId, DateTime from, DateTime toExclusive, DateTime today, IReadOnlyCollection<string> surgicalTypes,
        CancellationToken ct);
    /// <summary>The contacts of the requests; without names, Coordinator is null (a HIS function per contact, not needed to count them).</summary>
    Task<IReadOnlyList<ContactRow>> ContactsAsync(IReadOnlyCollection<int> admissionRequestNos, bool names, CancellationToken ct);
    Task<IReadOnlyList<BlockedRow>> BlockedAsync(CancellationToken ct);
    Task<IReadOnlyList<MissedDoctorRow>> DoctorsAsync(IReadOnlyCollection<int> doctorIds, CancellationToken ct);
}

/// <summary>
/// Missed opportunities: the doctor's surgical admission requests made from <c>from</c> to before <c>toExclusive</c> that never led to
/// surgery and have nothing ahead of them. Surgical: TypeOfAdmission is one of the surgical types, or the request has an OR booking
/// request or reservation. Not operated: no surgery reservation of the request or of its admission shows a
/// surgery (<see cref="OperatedIdsSql"/>). Nothing ahead: no live OR
/// reservation or booking request with a date from today on, and the patient is not in hospital on the request's admission.
/// Cancelled requests are included (the page shows them apart). The doctor rule is the planning board's.
/// </summary>
public sealed class MissedQueries(HisDb his) : IMissedQueries
{
    /// <summary>The most requests one query of the all-doctors summary reads (one doctor's page reads 500).</summary>
    public const int AllDoctorsLimit = 20000;
    /// <summary>A query of the all-doctors summary (one slice of the period) may take this long at least: it reads every doctor's requests.</summary>
    public const int AllDoctorsTimeoutSeconds = 120;

    public Task<IReadOnlyList<MissedRow>> CasesAsync(int? doctorId, DateTime from, DateTime toExclusive, DateTime today,
        IReadOnlyCollection<string> surgicalTypes, CancellationToken ct)
    {
        // Every doctor's (the Missed by doctor summary): only what places and counts a request, none of HIS's name functions per row.
        var all = doctorId is null;
        string Show(string expr) => all ? "NULL" : expr;
        var procedures = all ? "CAST(NULL AS nvarchar(max))" : SurgicalProcedures.Lines(his.Options, "o.OTReservationID");
        var doctorRule = all ? "" : """
              -- The doctor's (the planning board's rule).
              AND (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId OR b.DoctorID = @DoctorId
                   OR o.PrimaryDoctorID = @DoctorId OR o.DoctorID = @DoctorId
                   OR a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId)
              AND NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                               WHERE bp.SetupID = @SetupId AND bp.ProjectID = @ProjectId AND bp.DoctorID = @DoctorId
                                 AND bp.PatientType = r.PatientType AND bp.PatientID = r.PatientID AND ISNULL(bp.Status, 1) = 1)
            """;
        // One doctor's: once the requests' bookings, reservations and admissions are read, only the requests the doctor may have a part
        // in are kept (a booking, reservation or admission of theirs among any of the request's; the last SELECT's doctor rule picks
        // among them), so the reads after (the surgery checks, approvals, evaluations) cover the doctor's requests only.
        var narrow = all ? "" : """

            DELETE r FROM #r r
            WHERE NOT (r.DoctorID = @DoctorId OR r.AdmittingDoctorID = @DoctorId
               OR EXISTS (SELECT 1 FROM #b b WHERE b.AdmissionRequestNo = r.AdmissionRequestNo AND b.DoctorID = @DoctorId)
               OR EXISTS (SELECT 1 FROM #o o WHERE o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999
                                                AND (o.PrimaryDoctorID = @DoctorId OR o.DoctorID = @DoctorId))
               OR EXISTS (SELECT 1 FROM #a a WHERE (a.AdmittingDoctorID = @DoctorId OR a.PerformingDoctorID = @DoctorId)
                             AND (a.AdmissionRequestNo = r.AdmissionRequestNo
                                  OR EXISTS (SELECT 1 FROM #o o WHERE o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999
                                                                   AND o.AdmissionNo > 0 AND o.AdmissionNo = a.AdmissionNo))));
            DELETE b FROM #b b WHERE NOT EXISTS (SELECT 1 FROM #r r WHERE r.AdmissionRequestNo = b.AdmissionRequestNo);
            DELETE o FROM #o o WHERE NOT EXISTS (SELECT 1 FROM #r r WHERE r.AdmissionRequestNo = o.AdmissionRequestNo);
            DELETE a FROM #a a
            WHERE NOT EXISTS (SELECT 1 FROM #r r WHERE r.AdmissionRequestNo = a.AdmissionRequestNo)
              AND NOT EXISTS (SELECT 1 FROM #o o WHERE ISNULL(o.OTID, 0) <> 999 AND o.AdmissionNo > 0 AND o.AdmissionNo = a.AdmissionNo);
            """;
        // In steps, so each large HIS table is read once for all the period's requests, joined on the period's keys, never looked up
        // once per request (on a real HIS a per-request lookup scans the table, and the single query ran past its timeout): the
        // period's requests first (#r), then their OT bookings, OR reservations, admissions, approvals and anaesthesia evaluations, and
        // the reservations that show a surgery. The last SELECT places each request on these small tables, by the same rules as before.
        var sql = $$"""
            SET NOCOUNT ON;

            SELECT r.SetupID, r.ProjectID, r.AdmissionRequestNo, r.AdmissionRequestDate, r.Status, r.PatientType, r.PatientID, r.DoctorID,
                   r.AdmittingDoctorID, r.Diagnosis, r.EmergencyAdmissionReq, r.CompanyID, r.TypeOfAdmission
            INTO #r
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId
              AND r.AdmissionRequestDate >= @From AND r.AdmissionRequestDate < @ToExclusive;
            CREATE CLUSTERED INDEX ix ON #r (AdmissionRequestNo);

            -- The requests' OT booking requests.
            SELECT b.AdmissionRequestNo, b.OTBookingRequestNo, b.RequestDate, b.Status, b.PlannedSurgeryDateTime, b.SurgeryPriority, b.DoctorID
            INTO #b
            FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
            JOIN #r r ON b.AdmissionRequestNo = r.AdmissionRequestNo
            WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId;
            CREATE CLUSTERED INDEX ix ON #b (AdmissionRequestNo);

            -- The requests' OR reservations: surgery and anaesthesia clinic (OTID 999).
            SELECT o.OTReservationID, o.OTID, o.AdmissionRequestNo, o.AdmissionNo, o.OperationDate, o.TimeStart, o.Status, o.PrimaryDoctorID,
                   o.DoctorID, o.ConfirmedOn, o.ActualSugeryStartTime, o.ActualSurgeryEndTime
            INTO #o
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN #r r ON o.AdmissionRequestNo = r.AdmissionRequestNo
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId;
            CREATE CLUSTERED INDEX ix ON #o (AdmissionRequestNo);

            -- Only requests the page could show go on (the last SELECT's own rules, on what is read by now): surgical ones with no live
            -- booking or reservation ahead. The reads below then look for these alone.
            DELETE r FROM #r r
            WHERE (ISNULL(r.TypeOfAdmission, '') NOT IN @Types
                   AND NOT EXISTS (SELECT 1 FROM #b b WHERE b.AdmissionRequestNo = r.AdmissionRequestNo)
                   AND NOT EXISTS (SELECT 1 FROM #o o WHERE o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999))
               OR EXISTS (SELECT 1 FROM #o x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo
                             AND ISNULL(x.OTID, 0) <> 999 AND ISNULL(x.Status, 0) NOT IN (4, 5) AND x.OperationDate >= @Today)
               OR EXISTS (SELECT 1 FROM #b x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(x.Status, 0) <> 4 AND x.PlannedSurgeryDateTime >= @Today);
            DELETE b FROM #b b WHERE NOT EXISTS (SELECT 1 FROM #r r WHERE r.AdmissionRequestNo = b.AdmissionRequestNo);
            DELETE o FROM #o o WHERE NOT EXISTS (SELECT 1 FROM #r r WHERE r.AdmissionRequestNo = o.AdmissionRequestNo);

            -- Admissions: of the request, or of a surgery reservation's admission.
            SELECT a.AdmissionNo, a.AdmissionRequestNo, a.AdmissionDate, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID, a.ApprovalNo
            INTO #a
            FROM dbo.INP_Admission a WITH (NOLOCK)
            JOIN #r r ON a.AdmissionRequestNo = r.AdmissionRequestNo
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId
            UNION ALL
            SELECT a.AdmissionNo, a.AdmissionRequestNo, a.AdmissionDate, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID, a.ApprovalNo
            FROM dbo.INP_Admission a WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionNo FROM #o WHERE ISNULL(OTID, 0) <> 999 AND AdmissionNo > 0) k ON a.AdmissionNo = k.AdmissionNo
            WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId;
            CREATE CLUSTERED INDEX ix ON #a (AdmissionRequestNo);
            CREATE INDEX ix2 ON #a (AdmissionNo);
            {{narrow}}
            -- Surgery reservations that could show the request was operated on: the request's, and any under its admissions.
            SELECT o.OTReservationID, o.AdmissionRequestNo, o.AdmissionNo, o.ActualSugeryStartTime, o.ActualSurgeryEndTime
            INTO #x
            FROM #o o WHERE ISNULL(o.OTID, 0) <> 999
            UNION ALL
            SELECT x.OTReservationID, x.AdmissionRequestNo, x.AdmissionNo, x.ActualSugeryStartTime, x.ActualSurgeryEndTime
            FROM dbo.INP_OTReservation x WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionNo FROM #a WHERE AdmissionNo > 0) k ON x.AdmissionNo = k.AdmissionNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId AND ISNULL(x.OTID, 0) <> 999;
            CREATE CLUSTERED INDEX ix ON #x (OTReservationID);

            -- Of those, the ones operated on.
            {{OperatedIdsSql("#x")}}
            -- Their requests and admissions, each apart, so the last SELECT looks a request up by either instead of reading them all.
            SELECT DISTINCT x.AdmissionRequestNo INTO #opr FROM #x x JOIN #op op ON op.OTReservationID = x.OTReservationID WHERE x.AdmissionRequestNo IS NOT NULL;
            CREATE CLUSTERED INDEX ix ON #opr (AdmissionRequestNo);
            SELECT DISTINCT x.AdmissionNo INTO #opa FROM #x x JOIN #op op ON op.OTReservationID = x.OTReservationID WHERE x.AdmissionNo > 0;
            CREATE CLUSTERED INDEX ix ON #opa (AdmissionNo);

            -- Approvals: of the request, the admission's own, or naming the admission (ApprovalLink). HIS_ApprovalMain holds every approval of
            -- the hospital, and HIS keys it by ApprovalNo only. Where the hospital has indexes on both the request and the admission, each is
            -- looked up; where not, both are found in one read of the table, not one each.
            SELECT DISTINCT AdmissionRequestNo INTO #kr FROM #r WHERE AdmissionRequestNo > 0;
            SELECT DISTINCT AdmissionNo INTO #ka FROM #a WHERE AdmissionNo > 0;
            SELECT am.ApprovalNo, am.AdmissionRequestNo, am.AdmissionNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn,
                   am.FeedbackStatusOn, am.EApprovalRemarks, am.Remarks1, am.Remarks2
            INTO #am
            FROM dbo.HIS_ApprovalMain am WITH (NOLOCK)
            JOIN (SELECT DISTINCT ApprovalNo FROM #a WHERE ApprovalNo > 0) k ON am.ApprovalNo = k.ApprovalNo
            WHERE am.SetupID = @SetupId AND am.ProjectID = @ProjectId;
            IF (SELECT COUNT(DISTINCT c.name) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                 WHERE ic.object_id = OBJECT_ID('dbo.HIS_ApprovalMain') AND c.name IN ('AdmissionRequestNo', 'AdmissionNo')
                   AND ic.key_ordinal BETWEEN 1 AND 3
                   AND NOT EXISTS (SELECT 1 FROM sys.index_columns b JOIN sys.columns bc ON bc.object_id = b.object_id AND bc.column_id = b.column_id
                                    WHERE b.object_id = ic.object_id AND b.index_id = ic.index_id AND b.key_ordinal BETWEEN 1 AND ic.key_ordinal - 1
                                      AND bc.name NOT IN ('SetupID', 'ProjectID'))) = 2
                INSERT #am
                SELECT am.ApprovalNo, am.AdmissionRequestNo, am.AdmissionNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn,
                       am.FeedbackStatusOn, am.EApprovalRemarks, am.Remarks1, am.Remarks2
                FROM #kr k JOIN dbo.HIS_ApprovalMain am WITH (NOLOCK) ON am.AdmissionRequestNo = k.AdmissionRequestNo
                WHERE am.SetupID = @SetupId AND am.ProjectID = @ProjectId
                UNION ALL
                SELECT am.ApprovalNo, am.AdmissionRequestNo, am.AdmissionNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn,
                       am.FeedbackStatusOn, am.EApprovalRemarks, am.Remarks1, am.Remarks2
                FROM #ka k JOIN dbo.HIS_ApprovalMain am WITH (NOLOCK) ON am.AdmissionNo = k.AdmissionNo
                WHERE am.SetupID = @SetupId AND am.ProjectID = @ProjectId;
            ELSE
                INSERT #am
                SELECT am.ApprovalNo, am.AdmissionRequestNo, am.AdmissionNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn,
                       am.FeedbackStatusOn, am.EApprovalRemarks, am.Remarks1, am.Remarks2
                FROM dbo.HIS_ApprovalMain am WITH (NOLOCK)
                LEFT JOIN #kr kr ON am.AdmissionRequestNo = kr.AdmissionRequestNo
                LEFT JOIN #ka ka ON am.AdmissionNo = ka.AdmissionNo
                WHERE am.SetupID = @SetupId AND am.ProjectID = @ProjectId AND (kr.AdmissionRequestNo IS NOT NULL OR ka.AdmissionNo IS NOT NULL);
            CREATE CLUSTERED INDEX ix ON #am (AdmissionRequestNo);
            CREATE INDEX ix2 ON #am (AdmissionNo);
            CREATE INDEX ix3 ON #am (ApprovalNo);
            -- Each status named once (a HIS function), not once per request.
            SELECT s.Status, NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, s.Status, 0, 0), '') AS Label
            INTO #st FROM (SELECT DISTINCT Status FROM #am WHERE Status IS NOT NULL) s;

            -- Anaesthesia evaluations on the requests' live reservations.
            SELECT o2.AdmissionRequestNo, o2.OTID, e.EvaluationResult, e.EvaluatorDate1, e.CreatedOn
            INTO #ev
            FROM #o o2
            JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK) ON e.OTReservationID = o2.OTReservationID
            WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND ISNULL(o2.Status, 0) NOT IN (4, 5) AND ISNULL(e.IsActive, 1) = 1;
            CREATE CLUSTERED INDEX ix ON #ev (AdmissionRequestNo);

            SELECT TOP {{(all ? AllDoctorsLimit : 500)}}
                   r.AdmissionRequestNo, r.AdmissionRequestDate AS RequestDate, r.Status AS RequestStatus, r.PatientType, r.PatientID AS PatientId,
                   r.DoctorID AS RequestDoctorId, r.AdmittingDoctorID AS RequestAdmittingId, b.DoctorID AS BookingDoctorId,
                   o.PrimaryDoctorID AS SurgeonId, o.DoctorID AS ReservationDoctorId, a.AdmittingDoctorID AS AdmittingDoctorId,
                   a.PerformingDoctorID AS PerformingDoctorId,
                   {{Show("dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, r.PatientType, r.PatientID, 0, 0)")}} AS PatientName,
                   {{(all ? "CAST(NULL AS tinyint) AS Gender, CAST(NULL AS datetime) AS DateOfBirth, NULL AS Mobile"
                       : "p.Gender, p.DateofBirth AS DateOfBirth, NULLIF(LTRIM(RTRIM(p.MobileNumber)), '') AS Mobile")}},
                   {{Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, r.DoctorID, 0, 0)")}} AS RequestingDoctor,
                   NULLIF(LTRIM(RTRIM(r.Diagnosis)), '') AS Diagnosis,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)) AS CompanyId,
                   {{Show("NULLIF(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, COALESCE(NULLIF(am.CompanyID, 0), NULLIF(r.CompanyID, 0)), 0, 0), '')")}} AS Insurer,
                   b.OTBookingRequestNo AS BookingNo, b.RequestDate AS BookingRequestDate, b.Status AS BookingStatus, b.PlannedSurgeryDateTime AS PlannedSurgery,
                   o.OTReservationID AS ReservationId, o.OperationDate, o.Status AS ReservationStatus, o.ConfirmedOn,
                   a.AdmissionDate, ev.ResultCode AS EvalResultCode, ev.Result AS EvalResult, ev.EvalOn,
                   ap.OperationDate AS AppointmentDate, NULLIF(LTRIM(ap.TimeStart), '') AS AppointmentTime,
                   CASE WHEN o.OTReservationID IS NOT NULL THEN {{procedures}} END AS Procedures,
                   ISNULL(a.AdmissionNo, 0) AS AdmissionNo, a.DischargeDate,
                   am.ApprovalNo, am.Status AS ApprovalStatus,
                   st.Label AS ApprovalStatusLabel,
                   COALESCE(am.SubmitOn, am.ApprovalDate) AS SubmittedOn, COALESCE(am.ReceiptOn, am.FeedbackStatusOn) AS DecidedOn,
                   NULLIF(LTRIM(RTRIM(COALESCE(NULLIF(am.EApprovalRemarks, ''), NULLIF(am.Remarks1, ''), am.Remarks2))), '') AS ApprovalRemarks
            FROM #r r
            {{(all ? "" : """
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = r.SetupID AND p.ProjectID = r.ProjectID AND p.PatientType = r.PatientType AND p.PatientID = r.PatientID
            """)}}
            -- The request's latest OR booking request (a live one before a cancelled one) and surgery reservation (a live one first).
            OUTER APPLY (
                SELECT TOP 1 b.OTBookingRequestNo, b.RequestDate, b.Status, b.PlannedSurgeryDateTime, b.SurgeryPriority, b.DoctorID
                FROM #b b WHERE b.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY CASE WHEN ISNULL(b.Status, 0) = 4 THEN 1 ELSE 0 END, b.RequestDate DESC, b.OTBookingRequestNo DESC
            ) b
            OUTER APPLY (
                SELECT TOP 1 o.OTReservationID, o.OperationDate, o.Status, o.PrimaryDoctorID, o.DoctorID, o.AdmissionNo, o.ConfirmedOn
                FROM #o o WHERE o.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(o.OTID, 0) <> 999
                ORDER BY CASE WHEN ISNULL(o.Status, 0) IN (4, 5) THEN 1 ELSE 0 END, o.OperationDate DESC, o.OTReservationID DESC
            ) o
            OUTER APPLY (
                SELECT TOP 1 a.AdmissionNo, a.AdmissionDate, a.DischargeDate, a.AdmittingDoctorID, a.PerformingDoctorID, a.ApprovalNo
                -- Two indexed lookups, not one OR: an OR here reads every admission again for every request.
                FROM (SELECT x.* FROM #a x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo
                      UNION ALL
                      SELECT x.* FROM #a x WHERE x.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0) a
                ORDER BY a.AdmissionDate DESC, a.AdmissionNo DESC
            ) a
            OUTER APPLY (
                SELECT TOP 1 am.ApprovalNo, am.ApprovalDate, am.Status, am.CompanyID, am.SubmitOn, am.ReceiptOn, am.FeedbackStatusOn,
                       am.EApprovalRemarks, am.Remarks1, am.Remarks2
                -- ApprovalLink's three ways, each an indexed lookup, for the same reason.
                FROM (SELECT x.* FROM #am x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo AND r.AdmissionRequestNo > 0
                      UNION ALL
                      SELECT x.* FROM #am x WHERE x.ApprovalNo = a.ApprovalNo AND a.ApprovalNo > 0
                      UNION ALL
                      SELECT x.* FROM #am x WHERE x.AdmissionNo = a.AdmissionNo AND a.AdmissionNo > 0) am
                ORDER BY am.ApprovalDate DESC, am.ApprovalNo DESC
            ) am
            LEFT JOIN #st st ON st.Status = am.Status
            -- The anaesthesia appointment (the anaesthesia clinic's reservation of the request) and its evaluation, as the patient list reads them.
            OUTER APPLY (
                SELECT TOP 1 ap.OperationDate, ap.TimeStart
                FROM #o ap
                WHERE ap.OTID = 999 AND ap.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(ap.Status, 0) NOT IN (4, 5)
                ORDER BY ap.OperationDate DESC, ap.OTReservationID DESC
            ) ap
            OUTER APPLY (
                SELECT TOP 1 e.EvaluationResult AS ResultCode,
                       {{Show("NULLIF(dbo.fn_GetParameterDescription(@SetupId, 1, 143, e.EvaluationResult, 0, 1), '')")}} AS Result,
                       COALESCE(e.EvaluatorDate1, e.CreatedOn) AS EvalOn
                FROM #ev e WHERE e.AdmissionRequestNo = r.AdmissionRequestNo
                ORDER BY CASE WHEN e.OTID = 999 THEN 0 ELSE 1 END, e.CreatedOn DESC
            ) ev
            WHERE (r.TypeOfAdmission IN @Types OR b.OTBookingRequestNo IS NOT NULL OR o.OTReservationID IS NOT NULL)
              -- Never operated on: no surgery reservation of the request, or of the admission it led to (HIS can reserve the OR under
              -- the admission alone), has anything HIS records only once surgery happened, whatever the reservation's status.
              AND NOT EXISTS (SELECT 1 FROM #opr x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo)
              AND NOT EXISTS (SELECT 1 FROM #opa x WHERE x.AdmissionNo = a.AdmissionNo)
              -- Nothing ahead: no live reservation or booking request dated today or later, not in hospital on it now.
              AND NOT EXISTS (SELECT 1 FROM #o x
                               WHERE x.AdmissionRequestNo = r.AdmissionRequestNo
                                 AND ISNULL(x.OTID, 0) <> 999 AND ISNULL(x.Status, 0) NOT IN (4, 5) AND x.OperationDate >= @Today)
              AND NOT EXISTS (SELECT 1 FROM #b x
                               WHERE x.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(x.Status, 0) <> 4 AND x.PlannedSurgeryDateTime >= @Today)
              AND NOT (ISNULL(a.AdmissionNo, 0) > 0 AND a.DischargeDate IS NULL)
            {{doctorRule}}
            ORDER BY r.AdmissionRequestDate DESC, r.AdmissionRequestNo DESC;
            """;
        return his.QueryAsync<MissedRow>(sql, new
        {
            his.SetupId, his.ProjectId, DoctorId = doctorId ?? 0, From = from, ToExclusive = toExclusive, Today = today.Date,
            Types = surgicalTypes.Count > 0 ? surgicalTypes : ["Surgical"],
        }, ct, timeoutSeconds: all ? Math.Max(his.Options.CommandTimeoutSeconds, AllDoctorsTimeoutSeconds) : null);
    }

    /// <summary>
    /// SQL that puts into #op the reservations of the temp table <paramref name="x"/> (OTReservationID, ActualSugeryStartTime,
    /// ActualSurgeryEndTime) that were operated on, from anything HIS records only once surgery happened, as the journey page reads it:
    /// an actual surgery start or end on the reservation, a surgery or room-out time on the pre-induction form, an operative report, a
    /// nursing operative report, or a recovery room note or Aldrete score. Each form table is joined once on the reservations, not
    /// looked up per reservation.
    /// </summary>
    public static string OperatedIdsSql(string x) => $"""
        SELECT o.OTReservationID INTO #op FROM {x} o
         WHERE {RealTime("o.ActualSugeryStartTime")} OR {RealTime("o.ActualSurgeryEndTime")}
        UNION ALL
        SELECT e.OTReservationID FROM dbo.HIS_AnesthesiaPreInduction e WITH (NOLOCK)
          JOIN (SELECT DISTINCT OTReservationID FROM {x}) k ON e.OTReservationID = k.OTReservationID
         WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND ISNULL(e.IsActive, 1) = 1
           AND ({RealClock("e.SurgeryStartTime")} OR {RealClock("e.SurgeryEndTime")} OR {RealClock("e.RoomOutTime")})
        UNION ALL
        SELECT e.ReservationNo FROM dbo.HIS_OperationalReport e WITH (NOLOCK)
          JOIN (SELECT DISTINCT OTReservationID FROM {x}) k ON e.ReservationNo = k.OTReservationID
         WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND ISNULL(e.IsActive, 1) = 1
        UNION ALL
        SELECT e.OTReservationID FROM dbo.INP_NursingOperativeReport e WITH (NOLOCK)
          JOIN (SELECT DISTINCT OTReservationID FROM {x}) k ON e.OTReservationID = k.OTReservationID
         WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId
        UNION ALL
        SELECT e.OTReservationID FROM dbo.INP_RecoveryRoomNote e WITH (NOLOCK)
          JOIN (SELECT DISTINCT OTReservationID FROM {x}) k ON e.OTReservationID = k.OTReservationID
         WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId
        UNION ALL
        SELECT e.OTReservationID FROM dbo.INP_RecoveryRoomAldreteScore e WITH (NOLOCK)
          JOIN (SELECT DISTINCT OTReservationID FROM {x}) k ON e.OTReservationID = k.OTReservationID
         WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId;
        CREATE CLUSTERED INDEX ix ON #op (OTReservationID);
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

    /// <summary>The contacts of the requests, read 1000 requests at a time (SQL Server takes at most 2100 parameters).</summary>
    public async Task<IReadOnlyList<ContactRow>> ContactsAsync(IReadOnlyCollection<int> admissionRequestNos, bool names, CancellationToken ct)
    {
        var all = new List<ContactRow>();
        foreach (var chunk in admissionRequestNos.Distinct().Chunk(1000))
            all.AddRange(await ContactsChunkAsync(chunk, names, ct));
        return all;
    }

    public async Task<IReadOnlyList<BlockedRow>> BlockedAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT bp.DoctorID AS DoctorId, bp.PatientType, bp.PatientID AS PatientId
            FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
            WHERE bp.SetupID = @SetupId AND bp.ProjectID = @ProjectId AND ISNULL(bp.Status, 1) = 1
            """;
        return await his.QueryAsync<BlockedRow>(sql, new { his.SetupId, his.ProjectId }, ct);
    }

    /// <summary>The doctors among these that the Doctors page lists (active, not a HIS dummy doctor), with their specialty.</summary>
    public async Task<IReadOnlyList<MissedDoctorRow>> DoctorsAsync(IReadOnlyCollection<int> doctorIds, CancellationToken ct)
    {
        const string sql = """
            SELECT d.DoctorID AS DoctorId, d.DoctorName,
                   (SELECT TOP 1 sp.Description
                      FROM dbo.HIS_DoctorSpeciality s WITH (NOLOCK)
                      JOIN dbo.STP_Parameter sp WITH (NOLOCK)
                        ON sp.SetupID = @SetupId AND sp.ParameterGroup = 1 AND sp.ParameterType = 10
                       AND sp.ParameterCode = s.SpecialityID AND sp.IsActive = 1
                     WHERE s.SetupID = d.SetupID AND s.ProjectID = d.ProjectID AND s.DoctorID = d.DoctorID AND s.IsActive = 1) AS Specialty
            FROM dbo.HIS_Doctor d WITH (NOLOCK)
            WHERE d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.DoctorID IN @Ids
              AND ISNULL(d.IsDoctorDummy, 0) = 0 AND d.IsActive = 1
            """;
        var all = new List<MissedDoctorRow>();
        foreach (var chunk in doctorIds.Distinct().Chunk(1000))
            all.AddRange(await his.QueryAsync<MissedDoctorRow>(sql, new { his.SetupId, his.ProjectId, Ids = chunk }, ct));
        return all;
    }

    private Task<IReadOnlyList<ContactRow>> ContactsChunkAsync(IReadOnlyCollection<int> admissionRequestNos, bool names, CancellationToken ct)
    {
        if (admissionRequestNos.Count == 0) return Task.FromResult<IReadOnlyList<ContactRow>>([]);
        var sql = $"""
            SELECT c.AdmissionRequestNo, c.LineItemNo, c.ORCommunicationDateTime AS [At], c.ORCommunicationType AS [Type],
                   {(names ? "NULLIF(dbo.fn_GetMemberName(@SetupId, c.ORCoordinatorID, 0), '')" : "NULL")} AS Coordinator,
                   NULLIF(LTRIM(RTRIM(c.ORCoordinatorNotes)), '') AS Notes, CAST(ISNULL(c.IsPatientResponsed, 0) AS bit) AS Responded,
                   NULLIF(LTRIM(RTRIM(c.PatientFeedback)), '') AS Feedback
            FROM dbo.INP_ORPatientCommunication c WITH (NOLOCK)
            WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.AdmissionRequestNo IN @Nos
            ORDER BY c.AdmissionRequestNo, c.ORCommunicationDateTime, c.LineItemNo
            """;
        return his.QueryAsync<ContactRow>(sql, new { his.SetupId, his.ProjectId, Nos = admissionRequestNos }, ct);
    }
}
