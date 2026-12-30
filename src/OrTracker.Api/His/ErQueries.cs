using Microsoft.Extensions.Options;
using OrTracker.Api.Er;

namespace OrTracker.Api.His;

/// <summary>One ER visit (INP_ERAssessment) and the times HIS holds of its way to a bed. Names only when asked for.</summary>
public sealed class ErVisitRow
{
    public int AssessmentNo { get; init; }
    public int PatientType { get; init; }
    public int PatientId { get; init; }
    public string? PatientName { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Complaint { get; init; }
    public string? ErBed { get; init; }
    public int Status { get; init; }
    public DateTime CreatedOn { get; init; }
    /// <summary>HIS keeps the arrival as text (hh:mm), without its date.</summary>
    public string? ArrivalTime { get; init; }
    public DateTime? EndedOn { get; init; }
    public string? Disposition { get; init; }
    public bool AgainstAdvice { get; init; }
    public int DoctorId { get; init; }
    public string? Doctor { get; init; }
    public int? ConsultantId { get; init; }
    public DateTime? TriageOn { get; init; }
    public int? TriageLevel { get; init; }
    public string? TriageBy { get; init; }
    public DateTime? SignInOn { get; init; }
    public DateTime? EpisodeOn { get; init; }
    public int? RequestNo { get; init; }
    public DateTime? RequestOn { get; init; }
    public int? RequestDoctorId { get; init; }
    public int? AdmittingDoctorId { get; init; }
    public string? AdmittingDoctor { get; init; }
    public int? ClinicId { get; init; }
    public string? Clinic { get; init; }
    public int? CompanyId { get; init; }
    public string? Company { get; init; }
    public int? ApprovalStatus { get; init; }
    public string? ApprovalLabel { get; init; }
    public DateTime? ApprovalOn { get; init; }
    public bool HasApproval { get; init; }
    public int? AdmissionNo { get; init; }
    public DateTime? AdmittedOn { get; init; }
    public string? Room { get; init; }
    public string? Bed { get; init; }
    public DateTime? WardDate { get; init; }
    public string? WardTime { get; init; }
    public string? WardNurse { get; init; }
    public int? ReservationId { get; init; }
    public int? SurgeonId { get; init; }
    public string? Surgeon { get; init; }
    public DateTime? OrArrivedOn { get; init; }
    /// <summary>The room-in time of the anaesthesia form and the surgery's actual start: they show an OR arrival nobody entered as one.</summary>
    public DateTime? OrRoomInOn { get; init; }
    public string? OrStart { get; init; }
    /// <summary>What ties the reservation to the visit (#ox): 0 its admission request, 1 its admission, 2 booked during the visit, 3 the OR arrival itself.</summary>
    public int? OrLink { get; init; }
    /// <summary>With no reservation tied to the visit: one of the patient's around it that nothing ties to it. For the log only.</summary>
    public int? OrNearby { get; init; }
    public string? Theatre { get; init; }
    public DateTime? OperationDate { get; init; }
    public string? OperationTime { get; init; }
    /// <summary>One "code - name" a line (SurgicalProcedures.Lines).</summary>
    public string? Procedures { get; init; }
}

/// <summary>A consult asked for from the ER (ER_ReferralDoctorDetail).</summary>
public sealed class ErConsultRow
{
    public int AssessmentNo { get; init; }
    public int DoctorId { get; init; }
    public string? Doctor { get; init; }
    public int ClinicId { get; init; }
    public string? Clinic { get; init; }
    public DateTime AskedOn { get; init; }
    public DateTime? AnsweredOn { get; init; }
    /// <summary>1 pending, as HIS's own ER list counts it.</summary>
    public int Status { get; init; }
}

/// <summary>The lab tests and radiology studies of a visit: how many, how many have a result, and when.</summary>
public sealed class ErTestsRow
{
    public int AssessmentNo { get; init; }
    public int Labs { get; init; }
    public int LabsDone { get; init; }
    public int Studies { get; init; }
    public int StudiesDone { get; init; }
    public DateTime? OrderedOn { get; init; }
    public DateTime? LastResultOn { get; init; }
}

/// <summary>A doctor given a visit besides the ER doctor on it (INP_ERDoctorAssign).</summary>
public sealed class ErAssignRow
{
    public int AssessmentNo { get; init; }
    public int DoctorId { get; init; }
}

/// <summary>A visit of a patient, for finding returns.</summary>
public sealed class ErReturnRow
{
    public int AssessmentNo { get; init; }
    public DateTime CreatedOn { get; init; }
    public int PatientType { get; init; }
    public int PatientId { get; init; }
}

public sealed class ErDoctorNameRow
{
    public int DoctorId { get; init; }
    public string? Name { get; init; }
}

/// <summary>Which visits to read: those open now, those of a period (with DoctorId, only that doctor's), one, or those of a page.</summary>
public sealed record ErScope(DateTime? OpenSince = null, DateTime? From = null, DateTime? ToExclusive = null, int? AssessmentNo = null, int? DoctorId = null, IReadOnlyList<int>? AssessmentNos = null);

public interface IErQueries
{
    Task<IReadOnlyList<ErVisitRow>> VisitsAsync(ErScope scope, bool names, CancellationToken ct);
    Task<IReadOnlyList<ErConsultRow>> ConsultsAsync(ErScope scope, CancellationToken ct);
    Task<IReadOnlyList<ErTestsRow>> TestsAsync(ErScope scope, CancellationToken ct);
    Task<IReadOnlyList<ErAssignRow>> AssignedAsync(ErScope scope, CancellationToken ct);
    /// <summary>Every visit that started in the time, with no more than its patient.</summary>
    Task<IReadOnlyList<ErReturnRow>> ArrivalsAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<ErDoctorNameRow>> DoctorNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct);
    /// <summary>The patients the doctor may not see (HIS_DoctorBlockedPatient), as on the OR pages.</summary>
    Task<IReadOnlyList<int>> BlockedPatientsAsync(int doctorId, CancellationToken ct);
}

/// <summary>
/// The ER visits in HIS. Where HIS has its own reading of a figure, it is used here: the triage level (fn_GetTriageScoreByTransactionNo),
/// the pending consults (fn_GetERPendingReferralCount), the open visits (status 2) and the first doctor contact (the first episode, as in
/// INP_RPT_GetAverageTriageToDoctorTimeReport, or the doctor's wristband sign-in, whichever is first).
/// In steps, each HIS table read once for all visits, as in PatientListQueries.
/// </summary>
public sealed class ErQueries(HisDb his, IOptions<ErOptions> options, IOptions<HisOptions> hisOptions) : IErQueries
{
    private readonly ErOptions _o = options.Value;

    private static string Where(ErScope s) =>
        s.AssessmentNo is not null ? "v.AssessmentNo = @AssessmentNo"
        : s.AssessmentNos is not null ? "v.AssessmentNo IN @AssessmentNos"
        : s.OpenSince is not null ? "v.Status = @Active AND v.CreatedOn >= @OpenSince"
        : "v.CreatedOn >= @From AND v.CreatedOn < @ToExclusive" + (s.DoctorId is null ? "" : OfDoctor);

    /// <summary>ErFlow.IsOf in SQL, so HIS reads one doctor's visits of a period and not the department's; IsOf still has the last word.</summary>
    private static readonly string OfDoctor = $"""
         AND (v.DoctorID = @DoctorId OR v.ConsultantID = @DoctorId
              OR EXISTS (SELECT 1 FROM dbo.INP_ERDoctorAssign d WITH (NOLOCK)
                         WHERE d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.AssessmentNo = v.AssessmentNo AND d.DoctorID = @DoctorId AND d.IsActive = 1)
              OR EXISTS (SELECT 1 FROM dbo.ER_ReferralDoctorDetail f WITH (NOLOCK)
                         WHERE f.SetupId = @SetupId AND f.ProjectId = @ProjectId AND f.AssessmentNo = v.AssessmentNo AND f.PatientID = v.PatientID AND f.ReferralDoctor = @DoctorId
                           AND f.IsActive = 1 AND f.ReferralStatus IN ({string.Join(", ", ErFlow.ReferralGivesAccess)})))
        """;

    /// <summary>The visits asked for, as #v.</summary>
    private static string Visits(ErScope s) => $"""
        SET NOCOUNT ON;

        SELECT v.AssessmentNo, v.PatientType, v.PatientID, v.AppointmentID, v.ClinicID, v.DoctorID, NULLIF(v.ConsultantID, 0) AS ConsultantID, v.Status, v.CreatedOn, v.ArrivalTime,
               CASE WHEN v.Status <> @Active THEN COALESCE(v.DischargeTime, v.EditedOn) END AS EndedOn,
               v.ERDepartmentDisposition AS DispositionId, NULLIF(LTRIM(RTRIM(v.DischargedTo)), '') AS DischargedTo, ISNULL(v.IsDAMA, 0) AS IsDAMA, v.SignInTime,
               NULLIF(LTRIM(RTRIM(v.BedID)), '') AS BedID, LEFT(v.ChiefComplaint, 200) AS ChiefComplaint
        INTO #v
        FROM dbo.INP_ERAssessment v WITH (NOLOCK)
        WHERE v.SetupID = @SetupId AND v.ProjectID = @ProjectId AND v.Status NOT IN @Cancelled AND {Where(s)};
        CREATE UNIQUE CLUSTERED INDEX ix ON #v (AssessmentNo);
        """;

    private object Parameters(ErScope s) => new
    {
        his.SetupId, his.ProjectId, Active = _o.ActiveStatus, Cancelled = _o.Cancelled,
        s.OpenSince, s.From, s.ToExclusive, s.AssessmentNo, s.DoctorId, s.AssessmentNos, LinkHours = _o.RequestLinkHours,
    };

    public Task<IReadOnlyList<ErVisitRow>> VisitsAsync(ErScope scope, bool names, CancellationToken ct)
    {
        string Show(string expr) => names ? expr : "NULL";
        var sql = $"""
            {Visits(scope)}

            -- Triage: the latest scoring of the visit (transaction type 2 is an ER visit), its lowest level, and the first time it was scored.
            SELECT s.TransactionNumber AS AssessmentNo, s.LineItemNo, s.CreatedOn, s.CreatedBy, m.TriageLevelID, m.LevelID
            INTO #ts
            FROM dbo.HIS_ProgNoteTriageScore s WITH (NOLOCK)
            JOIN #v v ON s.TransactionNumber = v.AssessmentNo
            LEFT JOIN dbo.HIS_AdaptedMachesterSupport m WITH (NOLOCK) ON m.LevelID = s.ExampleNo
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.TransactionType = 2 AND s.IsActive = 1 AND s.IsCheck = 1;

            -- The nurse's vital signs carry a triage category too: used when there is no scoring.
            SELECT v.AssessmentNo, MIN(s.CreatedOn) AS CreatedOn, MIN(s.CreatedBy) AS CreatedBy, MIN(NULLIF(s.TriageCategory, 0)) AS TriageCategory
            INTO #vs
            FROM dbo.HIS_ProgNoteVitalSign s WITH (NOLOCK)
            JOIN #v v ON s.AppointmentNo = v.AppointmentID AND v.AppointmentID > 0 AND s.PatientID = v.PatientID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.TriageCategory > 0
            GROUP BY v.AssessmentNo;

            SELECT v.AssessmentNo, MIN(e.CreatedOn) AS CreatedOn
            INTO #ep
            FROM dbo.HIS_ProgNoteApptEpisodeMapping e WITH (NOLOCK)
            JOIN #v v ON e.AppointmentNo = v.AppointmentID AND v.AppointmentID > 0
            WHERE e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND e.EpisodeID > 0
            GROUP BY v.AssessmentNo;

            -- The admission requests of the visit: naming it or its appointment (0), an ER or emergency request made during it or soon after (1),
            -- or any other made while the patient was in the ER (2), such as a surgeon's who did not tick emergency.
            SELECT v.AssessmentNo, r.AdmissionRequestNo, r.CreatedOn, r.DoctorID, r.AdmittingDoctorID, r.AdmittingClinicID, r.ClinicID, NULLIF(r.CompanyID, 0) AS CompanyID,
                   k.Kind
            INTO #rq
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            JOIN #v v ON r.PatientID = v.PatientID AND r.PatientType = v.PatientType
            CROSS APPLY (SELECT CASE
                WHEN r.AssessmentNo = v.AssessmentNo OR (r.AppointmentNo = v.AppointmentID AND v.AppointmentID > 0) THEN 0
                WHEN (r.EmergencyAdmissionReq = 1 OR r.ClinicID = v.ClinicID) AND r.CreatedOn >= v.CreatedOn AND r.CreatedOn <= DATEADD(hour, @LinkHours, COALESCE(v.EndedOn, GETDATE())) THEN 1
                WHEN r.CreatedOn >= v.CreatedOn AND r.CreatedOn <= COALESCE(v.EndedOn, GETDATE()) THEN 2 END AS Kind) k
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.Status NOT IN (4, 5) AND k.Kind IS NOT NULL;

            -- The decision to admit: the first of the surest kind.
            SELECT x.*
            INTO #r
            FROM (SELECT q.*, ROW_NUMBER() OVER (PARTITION BY q.AssessmentNo ORDER BY q.Kind, q.CreatedOn, q.AdmissionRequestNo) AS n FROM #rq q) x
            WHERE x.n = 1;

            SELECT x.*
            INTO #a
            FROM (
                SELECT r.AssessmentNo, a.AdmissionNo, a.CreatedOn, a.AdmittingClinicID, a.AdmittingDoctorID, NULLIF(a.ApprovalNo, 0) AS ApprovalNo,
                       NULLIF(LTRIM(RTRIM(a.RoomID)), '') AS RoomID, NULLIF(LTRIM(RTRIM(a.BedID)), '') AS BedID,
                       ROW_NUMBER() OVER (PARTITION BY r.AssessmentNo ORDER BY a.CreatedOn, a.AdmissionNo) AS n
                FROM dbo.INP_Admission a WITH (NOLOCK)
                JOIN #r r ON a.AdmissionRequestNo = r.AdmissionRequestNo
                WHERE a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.Status NOT IN (4, 5)
            ) x
            WHERE x.n = 1;

            -- Approvals: of the request, the admission's own, or naming the admission (ApprovalLink).
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.ApprovalDate
            INTO #am
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN #r k ON x.AdmissionRequestNo = k.AdmissionRequestNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId
            UNION
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.ApprovalDate
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN #a k ON x.AdmissionNo = k.AdmissionNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId
            UNION
            SELECT x.ApprovalNo, x.AdmissionRequestNo, x.AdmissionNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn, x.ApprovalDate
            FROM dbo.HIS_ApprovalMain x WITH (NOLOCK)
            JOIN #a k ON x.ApprovalNo = k.ApprovalNo
            WHERE x.SetupID = @SetupId AND x.ProjectID = @ProjectId;

            -- The patient's surgeries tied to the visit, for the OR journey (the anaesthesia clinic, OTID 999, is not one): by any of its admission requests (0) or its
            -- admission (1), booked during the visit for the days right after (2), or the patient arrived in the OR out of the visit (3). 9: around the visit, but nothing ties it.
            SELECT v.AssessmentNo, o.OTReservationID, o.PrimaryDoctorID, o.ArrivedOn, o.OTID, o.OperationDate, o.TimeStart, o.ActualSugeryStartTime, k.Kind,
                   ROW_NUMBER() OVER (PARTITION BY v.AssessmentNo ORDER BY k.Kind, o.OperationDate, o.OTReservationID) AS n
            INTO #ox
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN #v v ON o.PatientID = v.PatientID AND o.PatientType = v.PatientType
            CROSS APPLY (SELECT DATEADD(hour, @LinkHours, COALESCE(v.EndedOn, GETDATE())) AS Until) u
            CROSS APPLY (SELECT CASE
                WHEN EXISTS (SELECT 1 FROM #rq q WHERE q.AssessmentNo = v.AssessmentNo AND q.AdmissionRequestNo = o.AdmissionRequestNo) THEN 0
                WHEN EXISTS (SELECT 1 FROM #a a WHERE a.AssessmentNo = v.AssessmentNo AND a.AdmissionNo = o.AdmissionNo) THEN 1
                WHEN COALESCE(o.BookedOn, o.CreatedOn) >= v.CreatedOn AND COALESCE(o.BookedOn, o.CreatedOn) <= u.Until
                     AND o.OperationDate >= CAST(v.CreatedOn AS date) AND o.OperationDate <= DATEADD(day, 2, u.Until) THEN 2
                WHEN o.ArrivedOn >= v.CreatedOn AND o.ArrivedOn <= u.Until THEN 3
                WHEN o.OperationDate >= CAST(v.CreatedOn AS date) AND o.OperationDate <= DATEADD(day, 2, u.Until) THEN 9 END AS Kind) k
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND ISNULL(o.OTID, 0) <> 999 AND ISNULL(o.Status, 0) NOT IN (4, 5) AND k.Kind IS NOT NULL;

            SELECT x.* INTO #o FROM #ox x WHERE x.n = 1 AND x.Kind < 9;

            SELECT p.OTReservationID, MIN(p.RoomInTime) AS RoomInTime
            INTO #pi
            FROM dbo.HIS_AnesthesiaPreInduction p WITH (NOLOCK)
            JOIN (SELECT DISTINCT OTReservationID FROM #o) o ON p.OTReservationID = o.OTReservationID
            WHERE p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND ISNULL(p.IsActive, 1) = 1
            GROUP BY p.OTReservationID;

            -- The ER nurse's handover to the ward, by the visit's appointment, once the ward received the patient.
            SELECT x.*
            INTO #w
            FROM (
                SELECT v.AssessmentNo, t.ReceviedDate, t.ReceviedTime, t.ReceivedBy,
                       ROW_NUMBER() OVER (PARTITION BY v.AssessmentNo ORDER BY t.ReceviedDate DESC, t.ReceviedTime DESC) AS n
                FROM dbo.HIS_NursingTransfer t WITH (NOLOCK)
                JOIN #v v ON t.AppointmentNo = v.AppointmentID AND v.AppointmentID > 0 AND t.PatientID = v.PatientID
                WHERE t.SetupID = @SetupId AND t.ProjectID = @ProjectId AND t.ReceviedDate IS NOT NULL
            ) x
            WHERE x.n = 1;

            -- Each clinic, insurer and code is named once, not once a visit.
            SELECT c.Id, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetClinicName(@SetupId, @ProjectId, c.Id, 0, 0))), '') AS Name
            INTO #c
            FROM (SELECT DISTINCT COALESCE(a.AdmittingClinicID, r.AdmittingClinicID, r.ClinicID) AS Id FROM #r r LEFT JOIN #a a ON a.AssessmentNo = r.AssessmentNo) c;

            SELECT c.Id, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, c.Id, 0, 0))), '') AS Name
            INTO #co
            FROM (SELECT DISTINCT CompanyID AS Id FROM #r WHERE CompanyID IS NOT NULL) c;

            SELECT c.Id, NULLIF(dbo.fn_GetParameterDescription(@SetupId, 7, 415, c.Id, 0, 1), '') AS Name
            INTO #dp
            FROM (SELECT DISTINCT DispositionId AS Id FROM #v WHERE DispositionId > 0) c;

            SELECT c.Id, NULLIF(dbo.fn_GetParameterDescription(@SetupId, 4, 2, c.Id, 0, 0), '') AS Name
            INTO #ap
            FROM (SELECT DISTINCT Status AS Id FROM #am) c;

            SELECT v.AssessmentNo, v.PatientType, v.PatientID AS PatientId, {Show("dbo.fn_HIS_GetPatientName(@SetupId, @ProjectId, v.PatientType, v.PatientID, 0, 0)")} AS PatientName,
                   p.Gender, p.DateofBirth AS DateOfBirth, {Show("NULLIF(LTRIM(RTRIM(v.ChiefComplaint)), '')")} AS Complaint, v.BedID AS ErBed, v.Status, v.CreatedOn, v.ArrivalTime, v.EndedOn,
                   COALESCE(dp.Name, v.DischargedTo) AS Disposition, CAST(v.IsDAMA AS bit) AS AgainstAdvice,
                   v.DoctorID AS DoctorId, {Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, v.DoctorID, 0, 0)")} AS Doctor, v.ConsultantID AS ConsultantId,
                   COALESCE(tf.CreatedOn, vs.CreatedOn) AS TriageOn, COALESCE(NULLIF(tl.TriageLevelID, 0), vs.TriageCategory) AS TriageLevel,
                   {Show("dbo.fn_GetMemberName(@SetupId, COALESCE(tf.CreatedBy, vs.CreatedBy), 0)")} AS TriageBy,
                   v.SignInTime AS SignInOn, ep.CreatedOn AS EpisodeOn,
                   r.AdmissionRequestNo AS RequestNo, r.CreatedOn AS RequestOn, r.DoctorID AS RequestDoctorId, COALESCE(a.AdmittingDoctorID, r.AdmittingDoctorID) AS AdmittingDoctorId,
                   {Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, COALESCE(a.AdmittingDoctorID, r.AdmittingDoctorID), 0, 0)")} AS AdmittingDoctor,
                   c.Id AS ClinicId, c.Name AS Clinic, r.CompanyID AS CompanyId, co.Name AS Company,
                   CAST(CASE WHEN am.ApprovalNo IS NOT NULL THEN 1 ELSE 0 END AS bit) AS HasApproval, am.Status AS ApprovalStatus, ap.Name AS ApprovalLabel,
                   COALESCE(am.ReceiptOn, am.FeedbackStatusOn) AS ApprovalOn,
                   a.AdmissionNo, a.CreatedOn AS AdmittedOn, a.RoomID AS Room, a.BedID AS Bed,
                   w.ReceviedDate AS WardDate, w.ReceviedTime AS WardTime, {Show("dbo.fn_GetMemberName(@SetupId, w.ReceivedBy, 0)")} AS WardNurse,
                   o.OTReservationID AS ReservationId, o.PrimaryDoctorID AS SurgeonId, {Show("dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, o.PrimaryDoctorID, 0, 0)")} AS Surgeon,
                   o.ArrivedOn AS OrArrivedOn, pi.RoomInTime AS OrRoomInOn, o.ActualSugeryStartTime AS OrStart, o.Kind AS OrLink, near.OTReservationID AS OrNearby, NULLIF(LTRIM(RTRIM(ot.Description)), '') AS Theatre, o.OperationDate, o.TimeStart AS OperationTime,
                   {Show(SurgicalProcedures.Lines(hisOptions.Value, "o.OTReservationID"))} AS Procedures
            FROM #v v
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND p.PatientType = v.PatientType AND p.PatientID = v.PatientID
            OUTER APPLY (SELECT TOP 1 t.CreatedOn, t.CreatedBy FROM #ts t WHERE t.AssessmentNo = v.AssessmentNo ORDER BY t.CreatedOn) tf
            OUTER APPLY (SELECT TOP 1 t.TriageLevelID FROM #ts t WHERE t.AssessmentNo = v.AssessmentNo ORDER BY t.LineItemNo DESC, t.LevelID) tl
            LEFT JOIN #vs vs ON vs.AssessmentNo = v.AssessmentNo
            LEFT JOIN #ep ep ON ep.AssessmentNo = v.AssessmentNo
            LEFT JOIN #r r ON r.AssessmentNo = v.AssessmentNo
            LEFT JOIN #a a ON a.AssessmentNo = v.AssessmentNo
            OUTER APPLY (
                SELECT TOP 1 x.ApprovalNo, x.Status, x.ReceiptOn, x.FeedbackStatusOn
                FROM #am x
                WHERE {ApprovalLink.Sql("x", "r.AdmissionRequestNo", "a.AdmissionNo", "a.ApprovalNo")}
                ORDER BY x.ApprovalDate DESC, x.ApprovalNo DESC
            ) am
            LEFT JOIN #ap ap ON ap.Id = am.Status
            LEFT JOIN #o o ON o.AssessmentNo = v.AssessmentNo
            LEFT JOIN #pi pi ON pi.OTReservationID = o.OTReservationID
            LEFT JOIN #ox near ON near.AssessmentNo = v.AssessmentNo AND near.n = 1 AND near.Kind = 9
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = @SetupId AND ot.ProjectID = @ProjectId AND ot.OTID = o.OTID
            LEFT JOIN #w w ON w.AssessmentNo = v.AssessmentNo
            LEFT JOIN #c c ON c.Id = COALESCE(a.AdmittingClinicID, r.AdmittingClinicID, r.ClinicID)
            LEFT JOIN #co co ON co.Id = r.CompanyID
            LEFT JOIN #dp dp ON dp.Id = v.DispositionId;
            """;
        return his.QueryAsync<ErVisitRow>(sql, Parameters(scope), ct);
    }

    public Task<IReadOnlyList<ErConsultRow>> ConsultsAsync(ErScope scope, CancellationToken ct)
    {
        var sql = $"""
            {Visits(scope)}

            SELECT f.AssessmentNo, f.ReferralDoctor, f.ReferralClinic, f.CreatedOn, f.ReferralResponseOn, f.ReferralStatus
            INTO #f
            FROM dbo.ER_ReferralDoctorDetail f WITH (NOLOCK)
            JOIN #v v ON f.AssessmentNo = v.AssessmentNo AND f.PatientID = v.PatientID
            WHERE f.SetupId = @SetupId AND f.ProjectId = @ProjectId AND f.IsActive = 1 AND f.ReferralStatus NOT IN (4, 5);

            SELECT f.AssessmentNo, f.ReferralDoctor AS DoctorId, d.Name AS Doctor, f.ReferralClinic AS ClinicId, c.Name AS Clinic,
                   f.CreatedOn AS AskedOn, f.ReferralResponseOn AS AnsweredOn, f.ReferralStatus AS Status
            FROM #f f
            LEFT JOIN (SELECT x.Id, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, x.Id, 0, 0))), '') AS Name
                       FROM (SELECT DISTINCT ReferralDoctor AS Id FROM #f WHERE ReferralDoctor > 0) x) d ON d.Id = f.ReferralDoctor
            LEFT JOIN (SELECT x.Id, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetClinicName(@SetupId, @ProjectId, x.Id, 0, 0))), '') AS Name
                       FROM (SELECT DISTINCT ReferralClinic AS Id FROM #f) x) c ON c.Id = f.ReferralClinic
            ORDER BY f.AssessmentNo, f.CreatedOn;
            """;
        return his.QueryAsync<ErConsultRow>(sql, Parameters(scope), ct);
    }

    public Task<IReadOnlyList<ErTestsRow>> TestsAsync(ErScope scope, CancellationToken ct)
    {
        // HIS links an order to the patient, not to the ER visit: the visit's are those ordered while the patient was in the ER.
        var sql = $"""
            {Visits(scope)}

            SELECT v.AssessmentNo, m.OrderNo, m.OrderDate
            INTO #l
            FROM dbo.LAB_OrderMain m WITH (NOLOCK)
            JOIN #v v ON m.PatientID = v.PatientID AND m.PatientType = v.PatientType AND m.OrderDate >= v.CreatedOn AND m.OrderDate <= COALESCE(v.EndedOn, GETDATE())
            WHERE m.SetupID = @SetupId AND m.ProjectID = @ProjectId AND m.Status NOT IN (4, 5);

            SELECT l.AssessmentNo, l.OrderDate, rs.ResultedOn
            INTO #d
            FROM #l l
            JOIN dbo.LAB_OrderDetail d WITH (NOLOCK) ON d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.OrderNo = l.OrderNo AND ISNULL(d.Status, 0) NOT IN (4, 5)
            OUTER APPLY (
                SELECT MAX(x.ResultedOn) AS ResultedOn FROM (
                    SELECT rv.ResultedOn FROM dbo.LAB_ResultValueBased rv WITH (NOLOCK)
                    WHERE rv.SetupID = @SetupId AND rv.ProjectID = @ProjectId AND rv.OrderNo = d.OrderNo AND rv.OrderLineItemNo = d.LineItemNo
                    UNION ALL
                    SELECT tb.ResultedOn FROM dbo.LAB_ResultTextBased tb WITH (NOLOCK)
                    WHERE tb.SetupID = @SetupId AND tb.ProjectID = @ProjectId AND tb.OrderNo = d.OrderNo AND tb.OrderLineItemNo = d.LineItemNo) x
            ) rs;

            SELECT v.AssessmentNo, COALESCE(rr.StudyConductedOn, rr.CreatedOn) AS [At],
                   CASE WHEN NULLIF(LTRIM(rr.ResultFindings), '') IS NOT NULL OR DATALENGTH(rr.ReportData) > 0 THEN COALESCE(rr.EditedOn, rr.CreatedOn) END AS ReportedOn
            INTO #rad
            FROM dbo.HIS_RadReport rr WITH (NOLOCK)
            JOIN #v v ON rr.PatientID = v.PatientID AND rr.PatientType = v.PatientType
             AND COALESCE(rr.StudyConductedOn, rr.CreatedOn) >= v.CreatedOn AND COALESCE(rr.StudyConductedOn, rr.CreatedOn) <= COALESCE(v.EndedOn, GETDATE())
            WHERE rr.SetupID = @SetupId AND rr.ProjectID = @ProjectId;

            SELECT x.AssessmentNo, SUM(x.Lab) AS Labs, SUM(x.LabDone) AS LabsDone, SUM(1 - x.Lab) AS Studies, SUM(x.RadDone) AS StudiesDone,
                   MIN(x.OrderedOn) AS OrderedOn, MAX(x.DoneOn) AS LastResultOn
            FROM (SELECT AssessmentNo, 1 AS Lab, CASE WHEN ResultedOn IS NOT NULL THEN 1 ELSE 0 END AS LabDone, 0 AS RadDone, OrderDate AS OrderedOn, ResultedOn AS DoneOn FROM #d
                  UNION ALL
                  SELECT AssessmentNo, 0, 0, CASE WHEN ReportedOn IS NOT NULL THEN 1 ELSE 0 END, [At], ReportedOn FROM #rad) x
            GROUP BY x.AssessmentNo;
            """;
        return his.QueryAsync<ErTestsRow>(sql, Parameters(scope), ct);
    }

    public Task<IReadOnlyList<ErAssignRow>> AssignedAsync(ErScope scope, CancellationToken ct)
    {
        var sql = $"""
            {Visits(scope)}

            SELECT DISTINCT d.AssessmentNo, d.DoctorID AS DoctorId
            FROM dbo.INP_ERDoctorAssign d WITH (NOLOCK)
            JOIN #v v ON d.AssessmentNo = v.AssessmentNo
            WHERE d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.IsActive = 1;
            """;
        return his.QueryAsync<ErAssignRow>(sql, Parameters(scope), ct);
    }

    public Task<IReadOnlyList<ErReturnRow>> ArrivalsAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT v.AssessmentNo, v.CreatedOn, v.PatientType, v.PatientID AS PatientId
            FROM dbo.INP_ERAssessment v WITH (NOLOCK)
            WHERE v.SetupID = @SetupId AND v.ProjectID = @ProjectId AND v.Status NOT IN @Cancelled AND v.CreatedOn >= @From AND v.CreatedOn < @ToExclusive;
            """;
        return his.QueryAsync<ErReturnRow>(sql, new { his.SetupId, his.ProjectId, Cancelled = _o.Cancelled, From = from, ToExclusive = toExclusive }, ct);
    }

    public Task<IReadOnlyList<ErDoctorNameRow>> DoctorNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return Task.FromResult<IReadOnlyList<ErDoctorNameRow>>([]);
        var sql = $"""
            SELECT d.Id AS DoctorId, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetDoctorName(@SetupId, @ProjectId, d.Id, 0, 0))), '') AS Name
            FROM ({string.Join(" UNION ALL ", ids.Distinct().Select(i => $"SELECT {i} AS Id"))}) d
            """;
        return his.QueryAsync<ErDoctorNameRow>(sql, new { his.SetupId, his.ProjectId }, ct);
    }

    public Task<IReadOnlyList<int>> BlockedPatientsAsync(int doctorId, CancellationToken ct)
    {
        const string sql = """
            SELECT DISTINCT b.PatientID FROM dbo.HIS_DoctorBlockedPatient b WITH (NOLOCK)
            WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId AND b.DoctorID = @DoctorId AND ISNULL(b.Status, 1) = 1;
            """;
        return his.QueryAsync<int>(sql, new { his.SetupId, his.ProjectId, DoctorId = doctorId }, ct);
    }
}
