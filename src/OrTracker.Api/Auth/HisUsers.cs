using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

public sealed record HisRole(string Scope, int? ProjectId, int RoleId, string? RoleName);
public sealed record HisDoctorLink(int DoctorId, string? DoctorName, bool? IsActive);

/// <summary>One read of a HIS user: what, how long, how many rows, and the error when it failed.</summary>
public sealed record HisUserPart(string Part, long ElapsedMs, int Rows, string? Error);

/// <summary>How a user name was matched to a SENTRY member, in words, for the log and the profile.</summary>
public sealed record MemberLookup(int? MemberId, string How);

/// <summary>A HIS user as SENTRY holds them: the SEC_Member row (secrets left out), their roles and the HIS doctor they are.</summary>
public sealed record HisUser(int MemberId, IReadOnlyList<KeyValuePair<string, string>> Member, IReadOnlyList<HisRole> Roles,
    HisDoctorLink? Doctor, IReadOnlyList<string> Errors)
{
    /// <summary>Each read, timed.</summary>
    public IReadOnlyList<HisUserPart> Parts { get; init; } = [];
    /// <summary>The SENTRY columns the app's login can see, by table: what the queries were built from.</summary>
    public IReadOnlyDictionary<string, string[]> Columns { get; init; } = new Dictionary<string, string[]>();

    /// <summary>The member's name as HIS shows it, when the row has one.</summary>
    public string? Name => Member.FirstOrDefault(f => f.Key is "MemberName" or "DisplayName" or "FullName" && f.Value.Length > 0).Value;
}

/// <summary>
/// Reads HIS users from SENTRY (read-only). Its tables differ between HIS versions, so the columns are looked up first and only those
/// present are used. Each part is read on its own: a missing grant leaves that part out with a note in Errors, not the whole user.
/// </summary>
public sealed class HisUsers(HisDb his, ILogger<HisUsers> log)
{
    private static readonly string[] Tables = ["SEC_Member", "SEC_Role", "SEC_MemberRoleRelation", "SEC_ProjectMemberRole"];

    /// <summary>Columns that could name a user at sign-in, in the order they are tried.</summary>
    private static readonly string[] LoginColumns = ["LoginName", "UserName", "ADName", "Alias", "Email"];

    /// <summary>
    /// The MemberID of a user name: the name itself when it is a number (VIDA's login name is the MemberID), else a login column.
    /// Says how it was found, or why not.
    /// </summary>
    public async Task<MemberLookup> FindMemberIdAsync(string userName, CancellationToken ct)
    {
        var cols = await ColumnsAsync(ct);
        if (!cols.TryGetValue("SEC_Member", out var member))
            return new(null, "SENTRY.dbo.SEC_Member is not visible to the app's SQL login (no SELECT on it?)");
        var setup = member.ContainsKey("SetupID") ? "SetupID = @SetupId AND " : "";
        if (int.TryParse(userName, out var asId))
        {
            var byId = await his.QueryAsync<int>($"SELECT TOP 1 CAST(MemberID AS int) FROM SENTRY.dbo.SEC_Member WITH (NOLOCK) WHERE {setup}MemberID = @Id",
                new { his.SetupId, Id = asId }, ct);
            if (byId.Count > 0) return new(byId[0], $"the user name is MemberID {byId[0]}{(setup.Length > 0 ? $" in setup {his.Options.SetupId}" : "")}");
        }
        var columns = LoginColumns.Where(member.ContainsKey).ToList();
        if (columns.Count == 0)
            return new(null, $"no SEC_Member row has MemberID \"{userName}\", and SEC_Member has none of the login columns {string.Join(", ", LoginColumns)}");
        var rows = await his.QueryAsync<(int MemberId, string Column)>(
            $"SELECT TOP 5 CAST(MemberID AS int), CASE {string.Join(" ", columns.Select(c => $"WHEN [{c}] = @UserName THEN '{c}'"))} END " +
            $"FROM SENTRY.dbo.SEC_Member WITH (NOLOCK) WHERE {setup}({string.Join(" OR ", columns.Select(c => $"[{c}] = @UserName"))})",
            new { his.SetupId, UserName = userName }, ct);
        var where = $"{string.Join(", ", columns)}{(setup.Length > 0 ? $" in setup {his.Options.SetupId}" : "")}";
        return rows.Count switch
        {
            0 => new(null, $"no SEC_Member row has MemberID or {where} equal to \"{userName}\""),
            1 => new(rows[0].MemberId, $"SEC_Member.{rows[0].Column} = \"{userName}\""),
            // Two people answering to the name: none of them.
            _ => new(null, $"{rows.Count} SEC_Member rows match \"{userName}\" ({string.Join(", ", rows.Select(r => $"{r.MemberId} by {r.Column}"))}): not used"),
        };
    }

    public async Task<HisUser> ReadAsync(int memberId, CancellationToken ct)
    {
        var errors = new List<string>();
        Dictionary<string, Dictionary<string, string>> cols;
        try { cols = await ColumnsAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "HIS user {MemberId}: the SENTRY columns could not be read", memberId);
            return new HisUser(memberId, [], [], null, [$"SENTRY could not be read: {(e is AppError ? e.Message : e.GetType().Name + ": " + e.Message)}"]);
        }

        var parts = new List<HisUserPart>();
        async Task<T?> Part<T>(string what, Func<Task<T>> read) where T : class
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var r = await read();
                parts.Add(new(what, watch.ElapsedMilliseconds, r is System.Collections.ICollection c ? c.Count : r is HisDoctorLink { DoctorId: > 0 } ? 1 : 0, null));
                return r;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "HIS user {MemberId}: {Part} could not be read", memberId, what);
                errors.Add($"{what} could not be read from HIS ({(e is AppError ? e.Message : e.GetType().Name + ": " + e.Message)}). The app's login may lack SELECT on it.");
                parts.Add(new(what, watch.ElapsedMilliseconds, 0, e.Message));
                return null;
            }
        }

        var member = await Part("The SENTRY user (SEC_Member)", () => MemberAsync(cols, memberId, ct)) ?? [];
        if (!cols.ContainsKey("SEC_Member")) errors.Add("SENTRY.dbo.SEC_Member is not visible to the app's login.");
        var roles = new List<HisRole>();
        roles.AddRange(await Part("Global roles (SEC_MemberRoleRelation)", () => GlobalRolesAsync(cols, memberId, ct)) ?? []);
        roles.AddRange(await Part("Hospital roles (SEC_ProjectMemberRole)", () => ProjectRolesAsync(cols, memberId, ct)) ?? []);
        var doctor = await Part("The HIS doctor (HIS_Doctor)", async () =>
            (await his.QueryAsync<HisDoctorLink>("""
                SELECT TOP 1 CAST(DoctorID AS int) AS DoctorId, DoctorName, CAST(IsActive AS bit) AS IsActive FROM dbo.HIS_Doctor WITH (NOLOCK)
                WHERE SetupID = @SetupId AND ProjectID = @ProjectId AND MemberID = @MemberId
                ORDER BY IsActive DESC, DoctorID
                """, new { his.SetupId, his.ProjectId, MemberId = memberId }, ct)).FirstOrDefault() ?? new HisDoctorLink(0, null, null));
        var linked = doctor is { DoctorId: > 0 } ? doctor : null;
        log.LogInformation("HIS user {MemberId}: SEC_Member row {Found} ({Fields} fields), {Global} global role(s), {Hospital} hospital role(s), HIS doctor {DoctorId}; {Errors} error(s); parts {Parts}",
            memberId, member.Count > 0 ? "found" : "not found", member.Count, roles.Count(r => r.Scope == "global"), roles.Count(r => r.Scope == "hospital"),
            linked?.DoctorId.ToString() ?? "none", errors.Count, string.Join("; ", parts.Select(p => $"{p.Part} {p.ElapsedMs} ms {p.Rows} rows{(p.Error is null ? "" : " FAILED")}")));
        return new HisUser(memberId, member, roles, linked, errors)
        {
            Parts = parts,
            Columns = cols.ToDictionary(t => t.Key, t => t.Value.Keys.ToArray()),
        };
    }

    /// <summary>The SEC_Member row, every readable column but secrets and binary data, in table order.</summary>
    private async Task<List<KeyValuePair<string, string>>> MemberAsync(Dictionary<string, Dictionary<string, string>> cols, int memberId, CancellationToken ct)
    {
        if (!cols.TryGetValue("SEC_Member", out var member)) return [];
        var shown = member.Where(c => !VidaLogin.IsSecret(c.Key) && c.Value is not ("image" or "varbinary" or "binary" or "timestamp" or "rowversion"))
            .Select(c => c.Key).ToList();
        if (shown.Count == 0) return [];
        var setup = member.ContainsKey("SetupID") ? "SetupID = @SetupId AND " : "";
        var sql = $"SELECT TOP 1 {string.Join(", ", shown.Select(Quote))} FROM SENTRY.dbo.SEC_Member WITH (NOLOCK) WHERE {setup}MemberID = @MemberId";
        var row = (await his.QueryAsync<dynamic>(sql, new { his.SetupId, MemberId = memberId }, ct)).FirstOrDefault() as IDictionary<string, object?>;
        if (row is null) return [];
        return shown.Select(c => new KeyValuePair<string, string>(c, Text(row.TryGetValue(c, out var v) ? v : null))).ToList();
    }

    private async Task<List<HisRole>> GlobalRolesAsync(Dictionary<string, Dictionary<string, string>> cols, int memberId, CancellationToken ct)
    {
        if (!cols.TryGetValue("SEC_MemberRoleRelation", out var rel)) return [];
        var where = new List<string> { "mr.MemberID = @MemberId" };
        if (rel.ContainsKey("SetupID")) where.Add("mr.SetupID = @SetupId");
        if (rel.ContainsKey("IsActive")) where.Add("ISNULL(mr.IsActive, 1) = 1");
        var sql = $"""
            SELECT 'global' AS Scope, CAST(NULL AS int) AS ProjectId, CAST(mr.RoleID AS int) AS RoleId, {RoleName(cols)} AS RoleName
            FROM SENTRY.dbo.SEC_MemberRoleRelation mr WITH (NOLOCK) {RoleJoin(cols, "mr", rel)}
            WHERE {string.Join(" AND ", where)} ORDER BY mr.RoleID
            """;
        return (await his.QueryAsync<HisRole>(sql, new { his.SetupId, MemberId = memberId }, ct)).ToList();
    }

    /// <summary>The member's roles in every hospital of the database (VIDA: one hospital a database; dev and UAT hold several).</summary>
    private async Task<List<HisRole>> ProjectRolesAsync(Dictionary<string, Dictionary<string, string>> cols, int memberId, CancellationToken ct)
    {
        if (!cols.TryGetValue("SEC_ProjectMemberRole", out var pr)) return [];
        var where = new List<string> { "pr.MemberID = @MemberId" };
        if (pr.ContainsKey("SetupID")) where.Add("pr.SetupID = @SetupId");
        if (pr.ContainsKey("IsAllowed")) where.Add("ISNULL(pr.IsAllowed, 1) = 1");
        var project = pr.ContainsKey("ProjectID") ? "CAST(pr.ProjectID AS int)" : "CAST(NULL AS int)";
        var sql = $"""
            SELECT 'hospital' AS Scope, {project} AS ProjectId, CAST(pr.RoleID AS int) AS RoleId, {RoleName(cols)} AS RoleName
            FROM SENTRY.dbo.SEC_ProjectMemberRole pr WITH (NOLOCK) {RoleJoin(cols, "pr", pr)}
            WHERE {string.Join(" AND ", where)} ORDER BY {(pr.ContainsKey("ProjectID") ? "pr.ProjectID, " : "")}pr.RoleID
            """;
        return (await his.QueryAsync<HisRole>(sql, new { his.SetupId, MemberId = memberId }, ct)).ToList();
    }

    private static string RoleName(Dictionary<string, Dictionary<string, string>> cols) =>
        cols.TryGetValue("SEC_Role", out var r)
            ? r.ContainsKey("RoleName") ? "r.RoleName" : r.ContainsKey("Description") ? "r.Description" : r.ContainsKey("RoleDesc") ? "r.RoleDesc" : "CAST(NULL AS varchar(1))"
            : "CAST(NULL AS varchar(1))";

    private static string RoleJoin(Dictionary<string, Dictionary<string, string>> cols, string alias, Dictionary<string, string> from) =>
        !cols.TryGetValue("SEC_Role", out var r) ? ""
        : $"LEFT JOIN SENTRY.dbo.SEC_Role r WITH (NOLOCK) ON r.RoleID = {alias}.RoleID"
          + (r.ContainsKey("SetupID") && from.ContainsKey("SetupID") ? $" AND r.SetupID = {alias}.SetupID" : "");

    /// <summary>The columns (name → SQL type) of the SENTRY tables the app reads, as the login can see them.</summary>
    private async Task<Dictionary<string, Dictionary<string, string>>> ColumnsAsync(CancellationToken ct)
    {
        var rows = await his.QueryAsync<(string Table, string Column, string Type)>("""
            SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM SENTRY.INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME IN @Tables ORDER BY TABLE_NAME, ORDINAL_POSITION
            """, new { Tables }, ct);
        return rows.GroupBy(r => r.Table, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key,
            g => g.ToDictionary(r => r.Column, r => r.Type.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }

    private static string Quote(string column) => "[" + column.Replace("]", "]]") + "]";

    private static string Text(object? v) => v switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm"),
        bool b => b ? "Yes" : "No",
        string s => s.Trim(),
        _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };
}
