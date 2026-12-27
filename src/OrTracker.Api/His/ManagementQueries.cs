namespace OrTracker.Api.His;

/// <summary>One OR reservation, with only what the Management page counts: no patient. The surgeon is the only person named.</summary>
public sealed class ManagementRow
{
    public int ReservationId { get; init; }
    public int TheatreId { get; init; }
    public string? Theatre { get; init; }
    public DateTime OperationDate { get; init; }
    public string? TimeStart { get; init; }
    public string? TimeEnd { get; init; }
    public string? ActualStart { get; init; }
    public string? ActualEnd { get; init; }
    public int? Status { get; init; }
    public int? ReservationStatus { get; init; }
    public int? SurgeonId { get; init; }
    public bool Emergency { get; init; }
    public DateTime? RequestDate { get; init; }
    /// <summary>The latest reason on a cancelled reservation (STP_Parameter type and code, and its text).</summary>
    public int? ReasonType { get; init; }
    public int? ReasonCode { get; init; }
    public string? ReasonText { get; init; }
    /// <summary>When the reason was entered: the cancellation, as HIS asks for the reason on cancelling.</summary>
    public DateTime? CancelledOn { get; init; }
    public string? Surgeon { get; init; }
    public int? AnesthesiaType { get; init; }
    public string? Asa { get; init; }
    /// <summary>Whether the reservation has an admission request, and its payer (0 or none: cash).</summary>
    public bool HasRequest { get; init; }
    public int? CompanyId { get; init; }
    /// <summary>When the surgery was asked for on its OT booking request.</summary>
    public DateTime? BookedOn { get; init; }
    public string? AnaesthesiaStart { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
}

/// <summary>A surgical admission request of the period, once for each of its reservations (or once with none).</summary>
public sealed class SurgeryRequestRow
{
    public int RequestNo { get; init; }
    public DateTime RequestDate { get; init; }
    public int? DoctorId { get; init; }
    public string? Doctor { get; init; }
    public bool Emergency { get; init; }
    public int? CompanyId { get; init; }
    public byte? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public DateTime? OperationDate { get; init; }
    public string? ActualEnd { get; init; }
    public int? ReservationStatus { get; init; }
}

public sealed class CompanyRow
{
    public int CompanyId { get; init; }
    public string? Name { get; init; }
}

/// <summary>A doctor's speciality: the first active one, as on the other pages.</summary>
public sealed class DoctorSpecialtyRow
{
    public int DoctorId { get; init; }
    public int SpecialtyId { get; init; }
    public string? Specialty { get; init; }
}

/// <summary>What HIS holds of a reservation's safety checks. A reservation with none of the forms has no row.</summary>
public sealed class SafetyRow
{
    public int ReservationId { get; init; }
    /// <summary>The latest surgical site infection form: antibiotic given, not given, or null when neither is ticked or there is no form.</summary>
    public bool? AntibioticGiven { get; init; }
    public DateTime? AntibioticAt { get; init; }
    /// <summary>The pre-induction form's surgery start: the incision when the reservation has no actual start, as on the journey.</summary>
    public DateTime? SurgeryStart { get; init; }
    public int? AdmissionNo { get; init; }
    public DateTime? AdmissionDate { get; init; }
    public DateTime? DischargeDate { get; init; }
    /// <summary>The pre-induction form's anaesthesia start, used when the reservation has none.</summary>
    public DateTime? AnaesthesiaStart { get; init; }
    /// <summary>The earliest anaesthesia evaluation, on this reservation or on the request's anaesthesia clinic visit.</summary>
    public DateTime? EvaluatedOn { get; init; }
    /// <summary>The OR coordinator's first contact with the patient about the request.</summary>
    public DateTime? ContactedOn { get; init; }
    /// <summary>When the stay's discharge summary was first saved, and what the latest says; null with none written.</summary>
    public DateTime? SummaryOn { get; init; }
    public bool? Died { get; init; }
    public bool? AgainstAdvice { get; init; }
    /// <summary>The infection form's surgical site infection tick; null when the form does not say.</summary>
    public bool? Infected { get; init; }
    /// <summary>When the operative report was first saved; null with no report.</summary>
    public DateTime? ReportedOn { get; init; }
    public string? BloodLoss { get; init; }
    /// <summary>The nursing report's amount, used when the operative report has none.</summary>
    public double? NursingBloodLoss { get; init; }
}

public sealed class BookedProcedureRow
{
    public int ReservationId { get; init; }
    public string ProcedureId { get; init; } = "";
    public string? Name { get; init; }
    public bool Surgical { get; init; }
}

/// <summary>A later admission of the same patient, within the follow-up days after the discharge of <see cref="AdmissionNo"/>.</summary>
public sealed class ReadmissionRow
{
    public int AdmissionNo { get; init; }
    public DateTime? RequestDate { get; init; }
}

public interface IManagementQueries
{
    Task<IReadOnlyList<SafetyRow>> SafetyAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    /// <summary>The procedures booked on the period's surgeries that are not cancelled.</summary>
    Task<IReadOnlyList<BookedProcedureRow>> ProceduresAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    Task<IReadOnlyList<ManagementRow>> ReservationsAsync(DateTime from, DateTime toExclusive, CancellationToken ct);
    /// <summary>Later admissions within <paramref name="days"/> days of the discharge, for the admissions of the period's surgeries.</summary>
    Task<IReadOnlyList<ReadmissionRow>> ReadmissionsAsync(DateTime from, DateTime toExclusive, int days, CancellationToken ct);
    /// <summary>The surgical admission requests made in the period, cancelled ones included: of a surgical type, or with an OT booking or reservation.</summary>
    Task<IReadOnlyList<SurgeryRequestRow>> RequestsAsync(DateTime from, DateTime toExclusive, IReadOnlyCollection<string> surgicalTypes, CancellationToken ct);
    /// <summary>The names of payers, by HIS's own function, once for each.</summary>
    Task<IReadOnlyList<CompanyRow>> CompaniesAsync(IReadOnlyCollection<int> ids, CancellationToken ct);
    Task<IReadOnlyList<DoctorSpecialtyRow>> SpecialtiesAsync(CancellationToken ct);
}

/// <summary>
/// Every OR reservation of the hospital in a period, for the Management page. The reservations are the OR Book's: theatre 0 and 999 (the
/// anaesthesia clinic) and status 5 (superseded by a reschedule) are left out; status 4 is cancelled. Unlike the OR Book there is no row
/// limit and no HIS function per row, so a long period can be read.
/// </summary>
public sealed class ManagementQueries(HisDb his) : IManagementQueries
{
    public Task<IReadOnlyList<ManagementRow>> ReservationsAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT o.OTReservationID AS ReservationId, o.OTID AS TheatreId, NULLIF(LTRIM(RTRIM(ot.Description)), '') AS Theatre,
                   o.OperationDate, o.TimeStart, o.TimeEnd, o.ActualSugeryStartTime AS ActualStart, o.ActualSurgeryEndTime AS ActualEnd,
                   o.Status, o.ReservationStatus, o.PrimaryDoctorID AS SurgeonId,
                   CAST(CASE WHEN b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS Emergency,
                   r.AdmissionRequestDate AS RequestDate,
                   rs.ParameterType AS ReasonType, rs.ParameterCode AS ReasonCode, NULLIF(LTRIM(RTRIM(rs.Description)), '') AS ReasonText, rs.CreatedOn AS CancelledOn,
                   NULLIF(LTRIM(RTRIM(d.DoctorName)), '') AS Surgeon, o.AnesthesiaType, o.ASA AS Asa,
                   CAST(CASE WHEN r.AdmissionRequestNo IS NULL THEN 0 ELSE 1 END AS bit) AS HasRequest, r.CompanyID AS CompanyId,
                   b.RequestDate AS BookedOn, o.AnesthesiaStartTime AS AnaesthesiaStart, p.Gender, p.DateofBirth AS DateOfBirth
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.INP_OTMain ot WITH (NOLOCK) ON ot.SetupID = o.SetupID AND ot.ProjectID = o.ProjectID AND ot.OTID = o.OTID
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK) ON d.SetupID = o.SetupID AND d.ProjectID = o.ProjectID AND d.DoctorID = o.PrimaryDoctorID
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo AND o.AdmissionRequestNo > 0
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = o.SetupID AND p.ProjectID = o.ProjectID AND p.PatientType = o.PatientType AND p.PatientID = o.PatientID
            OUTER APPLY (
                SELECT TOP 1 x.ParameterType, x.ParameterCode, x.CreatedOn, p.Description
                FROM dbo.INP_OTReservationReason x WITH (NOLOCK)
                LEFT JOIN dbo.STP_Parameter p WITH (NOLOCK)
                  ON p.SetupID = x.SetupID AND p.ParameterType = x.ParameterType AND p.ParameterCode = x.ParameterCode
                WHERE o.Status = 4 AND x.SetupID = o.SetupID AND x.ProjectID = o.ProjectID AND x.ReservationNo = o.OTReservationID
                  AND ISNULL(x.IsActive, 1) = 1
                ORDER BY x.CreatedOn DESC
            ) rs
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) <> 5
            """;
        return his.QueryAsync<ManagementRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>The antibiotic and infection, pre-induction, operative and nursing reports, the evaluation, the contacts, and the stay of the period's surgeries, by the journey's rules.
    /// Each table is read once.</summary>
    public Task<IReadOnlyList<SafetyRow>> SafetyAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        const string sql = """
            SET NOCOUNT ON;

            SELECT o.OTReservationID, MAX(o.AdmissionNo) AS AdmissionNo, MAX(o.AdmissionRequestNo) AS AdmissionRequestNo
            INTO #o
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) NOT IN (4, 5)
            GROUP BY o.OTReservationID;
            CREATE CLUSTERED INDEX ix ON #o (OTReservationID);

            SELECT s.OTReservationID, s.PreOpAntibioticYes, s.PreOpAntibioticNo, s.PreOpAntibioticTime, s.SSI,
                   ROW_NUMBER() OVER (PARTITION BY s.OTReservationID ORDER BY s.TransactionDate DESC, s.TransactionNo DESC) AS N
            INTO #ab
            FROM dbo.INP_SurgicalSiteInfection s WITH (NOLOCK)
            JOIN #o o ON s.OTReservationID = o.OTReservationID
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId;

            SELECT p.OTReservationID, p.SurgeryStartTime, p.AnesthesiaStartTime, ROW_NUMBER() OVER (PARTITION BY p.OTReservationID ORDER BY p.CreatedOn DESC) AS N
            INTO #pi
            FROM dbo.HIS_AnesthesiaPreInduction p WITH (NOLOCK)
            JOIN #o o ON p.OTReservationID = o.OTReservationID
            WHERE p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND ISNULL(p.IsActive, 1) = 1;

            -- Evaluated on the surgery's own reservation, or at the anaesthesia clinic (999) for the same request.
            SELECT k.OTReservationID, MIN(e.EvaluatorDate1) AS EvaluatedOn
            INTO #ev
            FROM (SELECT OTReservationID, OTReservationID AS EvaluationId FROM #o
                  UNION
                  SELECT o.OTReservationID, c.OTReservationID
                  FROM dbo.INP_OTReservation c WITH (NOLOCK)
                  JOIN #o o ON o.AdmissionRequestNo = c.AdmissionRequestNo AND o.AdmissionRequestNo > 0
                  WHERE c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.OTID = 999 AND ISNULL(c.Status, 0) NOT IN (4, 5)) k
            JOIN dbo.His_PreAnesthesiaII e WITH (NOLOCK)
              ON e.SetupID = @SetupId AND e.ProjectID = @ProjectId AND e.OTReservationID = k.EvaluationId AND ISNULL(e.IsActive, 1) = 1
            GROUP BY k.OTReservationID;

            SELECT c.AdmissionRequestNo, MIN(c.ORCommunicationDateTime) AS ContactedOn
            INTO #co
            FROM (SELECT DISTINCT AdmissionRequestNo FROM #o WHERE AdmissionRequestNo > 0) k
            JOIN dbo.INP_ORPatientCommunication c WITH (NOLOCK)
              ON c.SetupID = @SetupId AND c.ProjectID = @ProjectId AND c.AdmissionRequestNo = k.AdmissionRequestNo
            GROUP BY c.AdmissionRequestNo;

            -- The summaries HIS counts as written (status 1 and 2), the latest one's answers.
            SELECT s.AdmissionNo, ISNULL(s.IsPatientDied, 0) AS Died, ISNULL(s.LAMA, 0) AS AgainstAdvice,
                   MIN(s.CreatedOn) OVER (PARTITION BY s.AdmissionNo) AS SummaryOn,
                   ROW_NUMBER() OVER (PARTITION BY s.AdmissionNo ORDER BY s.DischargeNo DESC) AS N
            INTO #ds
            FROM dbo.INP_DischargeSummary s WITH (NOLOCK)
            JOIN (SELECT DISTINCT AdmissionNo FROM #o WHERE AdmissionNo > 0) k ON k.AdmissionNo = s.AdmissionNo
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.Status IN (1, 2);

            SELECT o.OTReservationID AS ReservationId,
                   CAST(CASE WHEN ab.PreOpAntibioticYes = 1 THEN 1 WHEN ab.PreOpAntibioticNo = 1 THEN 0 END AS bit) AS AntibioticGiven,
                   ab.PreOpAntibioticTime AS AntibioticAt, pin.SurgeryStartTime AS SurgeryStart,
                   a.AdmissionNo, a.AdmissionDate, a.DischargeDate, ab.SSI AS Infected,
                   pin.AnesthesiaStartTime AS AnaesthesiaStart, ev.EvaluatedOn, co.ContactedOn, ds.SummaryOn, ds.Died, ds.AgainstAdvice,
                   rep.CreatedOn AS ReportedOn, LEFT(rep.BloodLossDetail, 200) AS BloodLoss,
                   n.BloodLossAmount AS NursingBloodLoss
            FROM #o o
            LEFT JOIN #ab ab ON ab.OTReservationID = o.OTReservationID AND ab.N = 1
            LEFT JOIN #pi pin ON pin.OTReservationID = o.OTReservationID AND pin.N = 1
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            LEFT JOIN dbo.HIS_OperationalReport rep WITH (NOLOCK)
              ON rep.SetupID = @SetupId AND rep.ProjectID = @ProjectId AND rep.ReservationNo = o.OTReservationID AND ISNULL(rep.IsActive, 1) = 1
            LEFT JOIN dbo.INP_NursingOperativeReport n WITH (NOLOCK)
              ON n.SetupID = @SetupId AND n.ProjectID = @ProjectId AND n.OTReservationID = o.OTReservationID
            LEFT JOIN #ev ev ON ev.OTReservationID = o.OTReservationID
            LEFT JOIN #co co ON co.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN #ds ds ON ds.AdmissionNo = o.AdmissionNo AND ds.N = 1
            WHERE ev.OTReservationID IS NOT NULL OR co.AdmissionRequestNo IS NOT NULL OR rep.ReservationNo IS NOT NULL OR n.OTReservationID IS NOT NULL OR ab.OTReservationID IS NOT NULL OR pin.OTReservationID IS NOT NULL
               OR a.AdmissionNo IS NOT NULL;
            """;
        return his.QueryAsync<SafetyRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive }, ct);
    }

    public Task<IReadOnlyList<BookedProcedureRow>> ProceduresAsync(DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        var sql = $"""
            SELECT m.OTReservationID AS ReservationId, RTRIM(m.ProcedureID) AS ProcedureId, NULLIF(LTRIM(RTRIM(p.ProcedureName)), '') AS Name,
                   CAST(CASE WHEN {SurgicalProcedures.IsSurgical(his.Options, "p", "c")} THEN 1 ELSE 0 END AS bit) AS Surgical
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN dbo.INP_OTProcedureMapping m WITH (NOLOCK)
              ON m.SetupID = o.SetupID AND m.ProjectID = o.ProjectID AND m.OTReservationID = o.OTReservationID AND ISNULL(m.IsActive, 1) = 1
            LEFT JOIN dbo.HIS_Procedure p WITH (NOLOCK) ON p.SetupID = m.SetupID AND p.ProjectID = m.ProjectID AND p.ProcedureID = m.ProcedureID
            LEFT JOIN dbo.HIS_ProcedureCategory c WITH (NOLOCK) ON c.SetupID = p.SetupID AND c.ProjectID = p.ProjectID AND c.CategoryID = p.CategoryID
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) NOT IN (4, 5) AND m.ProcedureID IS NOT NULL
            """;
        return his.QueryAsync<BookedProcedureRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive }, ct);
    }

    /// <summary>INP_Admission is read by its own key for the period's admissions, then once by date for the later ones.
    /// An admission HIS marks as the continuation of another is not a new one.</summary>
    public Task<IReadOnlyList<ReadmissionRow>> ReadmissionsAsync(DateTime from, DateTime toExclusive, int days, CancellationToken ct)
    {
        const string sql = """
            SET NOCOUNT ON;

            SELECT DISTINCT o.AdmissionNo
            INTO #n
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND o.OperationDate >= @From AND o.OperationDate < @ToExclusive
              AND ISNULL(o.OTID, 0) NOT IN (0, 999) AND ISNULL(o.Status, 0) NOT IN (4, 5) AND o.AdmissionNo > 0;

            SELECT a.AdmissionNo, a.PatientType, a.PatientID, CAST(a.DischargeDate AS date) AS LeftOn
            INTO #a
            FROM #n n
            JOIN dbo.INP_Admission a WITH (NOLOCK) ON a.SetupID = @SetupId AND a.ProjectID = @ProjectId AND a.AdmissionNo = n.AdmissionNo
            WHERE a.DischargeDate >= @From AND a.PatientID > 0;
            CREATE CLUSTERED INDEX ix ON #a (PatientID, PatientType);

            SELECT a.AdmissionNo, r.AdmissionRequestDate AS RequestDate
            FROM dbo.INP_Admission b WITH (NOLOCK)
            JOIN #a a ON a.PatientID = b.PatientID AND a.PatientType = b.PatientType AND a.AdmissionNo <> b.AdmissionNo
                     AND b.AdmissionDate >= a.LeftOn AND b.AdmissionDate < DATEADD(day, @Days + 1, a.LeftOn)
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = b.SetupID AND r.ProjectID = b.ProjectID AND r.AdmissionRequestNo = b.AdmissionRequestNo AND b.AdmissionRequestNo > 0
            WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId AND b.AdmissionDate >= @From AND ISNULL(b.IsContinuousAdmission, 0) = 0;
            """;
        return his.QueryAsync<ReadmissionRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive, Days = days }, ct);
    }

    public Task<IReadOnlyList<SurgeryRequestRow>> RequestsAsync(DateTime from, DateTime toExclusive, IReadOnlyCollection<string> surgicalTypes, CancellationToken ct)
    {
        const string sql = """
            SET NOCOUNT ON;

            SELECT r.AdmissionRequestNo, r.AdmissionRequestDate, r.DoctorID, r.AdmittingDoctorID, r.EmergencyAdmissionReq, r.CompanyID,
                   r.PatientType, r.PatientID, CASE WHEN r.TypeOfAdmission IN @Types THEN 1 ELSE 0 END AS Surgical
            INTO #r
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId AND r.AdmissionRequestDate >= @From AND r.AdmissionRequestDate < @ToExclusive;
            CREATE CLUSTERED INDEX ix ON #r (AdmissionRequestNo);

            SELECT b.AdmissionRequestNo, MAX(CASE WHEN b.SurgeryPriority = 1 THEN 1 ELSE 0 END) AS Emergency
            INTO #b
            FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
            JOIN #r r ON r.AdmissionRequestNo = b.AdmissionRequestNo
            WHERE b.SetupID = @SetupId AND b.ProjectID = @ProjectId
            GROUP BY b.AdmissionRequestNo;

            SELECT o.AdmissionRequestNo, o.OperationDate, o.ActualSurgeryEndTime, o.ReservationStatus, o.Status
            INTO #s
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            JOIN #r r ON r.AdmissionRequestNo = o.AdmissionRequestNo
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId AND ISNULL(o.OTID, 0) NOT IN (0, 999);

            SELECT r.AdmissionRequestNo AS RequestNo, r.AdmissionRequestDate AS RequestDate, d.DoctorID AS DoctorId, NULLIF(LTRIM(RTRIM(d.DoctorName)), '') AS Doctor,
                   CAST(CASE WHEN r.EmergencyAdmissionReq = 1 OR b.Emergency = 1 THEN 1 ELSE 0 END AS bit) AS Emergency, r.CompanyID AS CompanyId,
                   p.Gender, p.DateofBirth AS DateOfBirth, s.OperationDate, s.ActualSurgeryEndTime AS ActualEnd, s.ReservationStatus
            FROM #r r
            LEFT JOIN #b b ON b.AdmissionRequestNo = r.AdmissionRequestNo
            LEFT JOIN #s s ON s.AdmissionRequestNo = r.AdmissionRequestNo AND ISNULL(s.Status, 0) NOT IN (4, 5)
            LEFT JOIN dbo.HIS_Doctor d WITH (NOLOCK)
              ON d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.DoctorID = COALESCE(NULLIF(r.AdmittingDoctorID, 0), r.DoctorID)
            LEFT JOIN dbo.HIS_Patient p WITH (NOLOCK)
              ON p.SetupID = @SetupId AND p.ProjectID = @ProjectId AND p.PatientType = r.PatientType AND p.PatientID = r.PatientID
            WHERE r.Surgical = 1 OR b.AdmissionRequestNo IS NOT NULL OR EXISTS (SELECT 1 FROM #s x WHERE x.AdmissionRequestNo = r.AdmissionRequestNo);
            """;
        return his.QueryAsync<SurgeryRequestRow>(sql, new { his.SetupId, his.ProjectId, From = from, ToExclusive = toExclusive, Types = surgicalTypes.DefaultIfEmpty("Surgical") }, ct);
    }

    public Task<IReadOnlyList<CompanyRow>> CompaniesAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return Task.FromResult<IReadOnlyList<CompanyRow>>([]);
        var sql = $"""
            SELECT c.Id AS CompanyId, NULLIF(LTRIM(RTRIM(dbo.fn_HIS_GetCompanyName(@SetupId, @ProjectId, c.Id, 0, 0))), '') AS Name
            FROM ({string.Join(" UNION ALL ", ids.Distinct().Take(500).Select(i => $"SELECT {i} AS Id"))}) c
            """;
        return his.QueryAsync<CompanyRow>(sql, new { his.SetupId, his.ProjectId }, ct);
    }

    public Task<IReadOnlyList<DoctorSpecialtyRow>> SpecialtiesAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT s.DoctorID AS DoctorId, s.SpecialityID AS SpecialtyId, NULLIF(LTRIM(RTRIM(sp.Description)), '') AS Specialty
            FROM dbo.HIS_DoctorSpeciality s WITH (NOLOCK)
            LEFT JOIN dbo.STP_Parameter sp WITH (NOLOCK)
              ON sp.SetupID = @SetupId AND sp.ParameterGroup = 1 AND sp.ParameterType = 10 AND sp.ParameterCode = s.SpecialityID AND sp.IsActive = 1
            WHERE s.SetupID = @SetupId AND s.ProjectID = @ProjectId AND s.IsActive = 1
            """;
        return his.QueryAsync<DoctorSpecialtyRow>(sql, new { his.SetupId, his.ProjectId }, ct);
    }
}
