namespace OrTracker.Api.His;

public sealed class DoctorRow
{
    public int DoctorId { get; init; }
    public string DoctorName { get; init; } = "";
    public string? DoctorTitle { get; init; }
    public string? Specialty { get; init; }
    public string? Clinic { get; init; }
    public int AdmissionRequests { get; init; }
    public int Requested { get; init; }
    public int Admitted { get; init; }
    public int Cancelled { get; init; }
    public int Emergency { get; init; }
    public int UpcomingOperations { get; init; }
    /// <summary>Doctors matching the search, all pages (COUNT(*) OVER ()); not sent to the page.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Total { get; init; }
}

/// <summary>One page of doctors and how many match the search in all.</summary>
public sealed record DoctorPage(IReadOnlyList<DoctorRow> Doctors, int Total);

/// <summary>
/// Doctors with counts of their surgical patients for a period (issue #2), counted as the patient list and the dashboard count them:
/// OR reservations (not the anaesthesia-clinic one, OTID 999) whose surgery date is in the period, where the doctor is the surgeon,
/// the reservation's doctor, on the OR team, the requesting or admitting doctor of the request, or the admitting or performing
/// doctor of the admission (<see cref="MyPatients"/>), less the patients the doctor is blocked from.
/// Surgical patients and its parts leave out cancelled reservations, as the patient list does; Cancelled counts those apart.
/// Upcoming operations: the patient list's Upcoming tab (surgery from today to 30 days on, not yet ended), whatever the period.
/// No HIS procedure gives per-doctor counts (they work per doctor or per patient), so this is a custom query.
/// Names come from HIS's own functions, so they read as they do in HIS.
/// </summary>
public sealed class DoctorQueries(HisDb his)
{
    private const string DoctorsSql = """
        WITH res AS (
            SELECT o.SetupID, o.ProjectID, o.OTReservationID, o.PatientType, o.PatientID,
                   CAST(CASE WHEN o.OperationDate >= @From AND o.OperationDate < @ToExclusive THEN 1 ELSE 0 END AS bit) AS InPeriod,
                   CAST(CASE WHEN ISNULL(o.Status, 0) IN (4, 5) THEN 1 ELSE 0 END AS bit) AS IsOff,
                   CAST(CASE WHEN ISNULL(o.Status, 0) = 4 THEN 1 ELSE 0 END AS bit) AS IsCancelled,
                   CAST(CASE WHEN a.AdmissionNo IS NOT NULL AND a.AdmissionDate IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsAdmitted,
                   CAST(CASE WHEN ISNULL(r.EmergencyAdmissionReq, 0) = 1 OR b.SurgeryPriority = 1 THEN 1 ELSE 0 END AS bit) AS IsEmergency,
                   CAST(CASE WHEN o.OperationDate >= @Today AND o.OperationDate < @UpcomingTo
                              AND NULLIF(LTRIM(RTRIM(o.ActualSurgeryEndTime)), '') IS NULL THEN 1 ELSE 0 END AS bit) AS IsUpcoming,
                   o.PrimaryDoctorID, o.DoctorID, r.DoctorID AS RequestDoctorID, r.AdmittingDoctorID AS RequestAdmittingID,
                   a.AdmittingDoctorID, a.PerformingDoctorID
            FROM dbo.INP_OTReservation o WITH (NOLOCK)
            LEFT JOIN dbo.INP_AdmissionRequest r WITH (NOLOCK)
              ON r.SetupID = o.SetupID AND r.ProjectID = o.ProjectID AND r.AdmissionRequestNo = o.AdmissionRequestNo
            LEFT JOIN dbo.INP_Admission a WITH (NOLOCK)
              ON a.SetupID = o.SetupID AND a.ProjectID = o.ProjectID AND a.AdmissionNo = o.AdmissionNo AND o.AdmissionNo > 0
            LEFT JOIN dbo.INP_OTBookingRequest b WITH (NOLOCK)
              ON b.SetupID = o.SetupID AND b.ProjectID = o.ProjectID AND b.OTBookingRequestNo = o.OTBookingRequestNo
            WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
              AND ISNULL(o.OTID, 0) <> 999 -- the anaesthesia-clinic booking of a surgery, not a surgery itself
              AND ((o.OperationDate >= @From AND o.OperationDate < @ToExclusive) OR (o.OperationDate >= @Today AND o.OperationDate < @UpcomingTo))
        ),
        link AS (
            -- Every doctor with a part in the reservation, once each (the MyPatients rule).
            SELECT x.DoctorID, res.OTReservationID
            FROM res CROSS APPLY (VALUES (res.PrimaryDoctorID), (res.DoctorID), (res.RequestDoctorID), (res.RequestAdmittingID),
                                         (res.AdmittingDoctorID), (res.PerformingDoctorID)) x (DoctorID)
            WHERE x.DoctorID > 0
            UNION
            SELECT t.MedicalStaffID, res.OTReservationID
            FROM res JOIN dbo.INP_OTMedicalStaffDetail t WITH (NOLOCK)
              ON t.SetupID = res.SetupID AND t.ProjectID = res.ProjectID AND t.OTReservationID = res.OTReservationID AND ISNULL(t.IsActive, 1) = 1
            WHERE t.MedicalStaffID > 0
        ),
        req AS (
            SELECT l.DoctorID,
                   SUM(CASE WHEN res.InPeriod = 1 AND res.IsOff = 0 THEN 1 ELSE 0 END) AS AdmissionRequests,
                   SUM(CASE WHEN res.InPeriod = 1 AND res.IsOff = 0 AND res.IsAdmitted = 0 THEN 1 ELSE 0 END) AS Requested,
                   SUM(CASE WHEN res.InPeriod = 1 AND res.IsOff = 0 AND res.IsAdmitted = 1 THEN 1 ELSE 0 END) AS Admitted,
                   SUM(CASE WHEN res.InPeriod = 1 AND res.IsCancelled = 1 THEN 1 ELSE 0 END) AS Cancelled,
                   SUM(CASE WHEN res.InPeriod = 1 AND res.IsOff = 0 AND res.IsEmergency = 1 THEN 1 ELSE 0 END) AS Emergency,
                   SUM(CASE WHEN res.IsUpcoming = 1 AND res.IsOff = 0 THEN 1 ELSE 0 END) AS UpcomingOperations
            FROM link l
            JOIN res ON res.OTReservationID = l.OTReservationID
            WHERE NOT EXISTS (SELECT 1 FROM dbo.HIS_DoctorBlockedPatient bp WITH (NOLOCK)
                              WHERE bp.SetupID = res.SetupID AND bp.ProjectID = res.ProjectID AND bp.DoctorID = l.DoctorID
                                AND bp.PatientType = res.PatientType AND bp.PatientID = res.PatientID AND ISNULL(bp.Status, 1) = 1)
            GROUP BY l.DoctorID
            -- Doctors with a surgery in the period (cancelled ones included, so their Cancelled count shows).
            HAVING SUM(CASE WHEN res.InPeriod = 1 AND (res.IsOff = 0 OR res.IsCancelled = 1) THEN 1 ELSE 0 END) > 0
        )
        SELECT d.DoctorID AS DoctorId,
               d.DoctorName,
               d.DoctorTitle,
               -- The specialty name as HIS's fn_GetSpecialityName reads it (STP_Parameter group 1, type 10), read directly:
               -- some HIS logins have no EXECUTE on that function.
               (SELECT TOP 1 sp.Description
                  FROM dbo.HIS_DoctorSpeciality s WITH (NOLOCK)
                  JOIN dbo.STP_Parameter sp WITH (NOLOCK)
                    ON sp.SetupID = @SetupId AND sp.ParameterGroup = 1 AND sp.ParameterType = 10
                   AND sp.ParameterCode = s.SpecialityID AND sp.IsActive = 1
                 WHERE s.SetupID = d.SetupID AND s.ProjectID = d.ProjectID AND s.DoctorID = d.DoctorID AND s.IsActive = 1) AS Specialty,
               (SELECT TOP 1 dbo.fn_HIS_GetClinicName(@SetupId, @ProjectId, c.ClinicID, 0, 0)
                  FROM dbo.HIS_DoctorClinic c WITH (NOLOCK)
                 WHERE c.SetupID = d.SetupID AND c.ProjectID = d.ProjectID AND c.DoctorID = d.DoctorID AND c.IsActive = 1
                 ORDER BY c.IsDefaultClinic DESC) AS Clinic,
               req.AdmissionRequests, req.Requested, req.Admitted, req.Cancelled, req.Emergency, req.UpcomingOperations
        FROM req
        JOIN dbo.HIS_Doctor d WITH (NOLOCK)
          ON d.SetupID = @SetupId AND d.ProjectID = @ProjectId AND d.DoctorID = req.DoctorID
        WHERE ISNULL(d.IsDoctorDummy, 0) = 0 AND d.IsActive = 1
        """;

    /// <summary>The columns a page may sort by (the only text put into the SQL, from this list).</summary>
    public static readonly IReadOnlyDictionary<string, string> SortColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["doctorName"] = "DoctorName", ["specialty"] = "Specialty", ["clinic"] = "Clinic",
        ["admissionRequests"] = "AdmissionRequests", ["requested"] = "Requested", ["admitted"] = "Admitted",
        ["cancelled"] = "Cancelled", ["emergency"] = "Emergency", ["upcomingOperations"] = "UpcomingOperations",
    };

    /// <summary>
    /// One page of the doctors with surgical patients in the period. The search matches doctor, specialty or clinic name
    /// (contains); the sort key is one of <see cref="SortColumns"/>, ties broken by name.
    /// </summary>
    public async Task<DoctorPage> ListAsync(DateOnly from, DateOnly to, string? search, string sort, bool desc, int page, int pageSize,
        CancellationToken ct)
    {
        var column = SortColumns.TryGetValue(sort, out var c) ? c : "AdmissionRequests";
        var term = (search ?? "").Trim();
        var rows = await his.QueryAsync<DoctorRow>(PageSql(column, desc), new
        {
            his.SetupId,
            his.ProjectId,
            From = from.ToDateTime(TimeOnly.MinValue),
            ToExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue),
            // The patient list's Upcoming tab: from today to 30 days on.
            Today = DateTime.Today,
            UpcomingTo = DateTime.Today.AddDays(31),
            Search = term,
            Like = "%" + term.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%",
            Skip = (page - 1) * pageSize,
            Take = pageSize,
        }, ct);
        return new DoctorPage(rows, rows.Count > 0 ? rows[0].Total : 0);
    }

    /// <summary>The doctors query as a CTE ("list"), then the search, the count of all matches, the sort and one page.</summary>
    private static string PageSql(string column, bool desc)
    {
        var at = DoctorsSql.IndexOf("SELECT d.DoctorID", StringComparison.Ordinal);
        return DoctorsSql[..at].TrimEnd() + ",\nlist AS (\n" + DoctorsSql[at..].TrimEnd() + "\n)\n" + $"""
            SELECT list.*, COUNT(*) OVER () AS Total
            FROM list
            WHERE @Search = '' OR DoctorName LIKE @Like OR Specialty LIKE @Like OR Clinic LIKE @Like
            ORDER BY {column} {(desc ? "DESC" : "ASC")}{(column == "DoctorName" ? "" : ", DoctorName")}, DoctorId
            OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
            """;
    }
}
