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
/// Doctors with their surgical admission request counts for a period (issue #2): requests with an OR booking request or
/// OR reservation. Medical admissions (no operation) are left out, as everywhere in the OR Tracker.
/// No HIS procedure gives per-doctor counts (they work per doctor or per patient), so this is a custom query.
/// Names come from HIS's own functions, so they read as they do in HIS.
/// INP_AdmissionRequest.Status: 1 requested, 2 admitted, 4 cancelled (labels as HIS code reads them; others to confirm).
/// </summary>
public sealed class DoctorQueries(HisDb his)
{
    private const string DoctorsSql = """
        WITH req AS (
            SELECT r.DoctorID,
                   COUNT(*) AS AdmissionRequests,
                   SUM(CASE WHEN r.Status = 1 THEN 1 ELSE 0 END) AS Requested,
                   SUM(CASE WHEN r.Status = 2 THEN 1 ELSE 0 END) AS Admitted,
                   SUM(CASE WHEN r.Status = 4 THEN 1 ELSE 0 END) AS Cancelled,
                   SUM(CASE WHEN r.EmergencyAdmissionReq = 1 THEN 1 ELSE 0 END) AS Emergency
            FROM dbo.INP_AdmissionRequest r WITH (NOLOCK)
            WHERE r.SetupID = @SetupId AND r.ProjectID = @ProjectId
              AND r.AdmissionRequestDate >= @From AND r.AdmissionRequestDate < @ToExclusive
              -- Surgical requests only: the ones with an OR booking request or an OR reservation. Medical admissions
              -- (treatment on the ward, no operation) have neither and are not the OR Tracker's.
              AND (EXISTS (SELECT 1 FROM dbo.INP_OTBookingRequest b WITH (NOLOCK)
                            WHERE b.SetupID = r.SetupID AND b.ProjectID = r.ProjectID AND b.AdmissionRequestNo = r.AdmissionRequestNo)
                   OR EXISTS (SELECT 1 FROM dbo.INP_OTReservation o WITH (NOLOCK)
                               WHERE o.SetupID = r.SetupID AND o.ProjectID = r.ProjectID AND o.AdmissionRequestNo = r.AdmissionRequestNo
                                 AND ISNULL(o.OTID, 0) <> 999))
            GROUP BY r.DoctorID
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
               req.AdmissionRequests, req.Requested, req.Admitted, req.Cancelled, req.Emergency,
               (SELECT COUNT(*) FROM dbo.INP_OTReservation o WITH (NOLOCK)
                 WHERE o.SetupID = @SetupId AND o.ProjectID = @ProjectId
                   AND (o.PrimaryDoctorID = d.DoctorID OR o.DoctorID = d.DoctorID)
                   AND o.OperationDate >= CAST(GETDATE() AS date)
                   AND ISNULL(o.Status, 0) NOT IN (4, 5)) AS UpcomingOperations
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
    /// One page of the doctors with surgical requests in the period. The search matches doctor, specialty or clinic name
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
