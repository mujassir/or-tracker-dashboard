using System.Data;
using System.Runtime.CompilerServices;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace OrTracker.Api.His;

/// <summary>
/// The only way the app talks to HIS: read-only queries and stored procedure calls on the HIS database.
/// Nothing is ever written to HIS. Queries use NOLOCK, as HIS's own procedures do, so they never block HIS.
/// </summary>
public sealed class HisDb(IConfiguration config, IOptions<HisOptions> options, ILogger<HisDb> log)
{
    private readonly HisOptions _o = options.Value;
    private string ConnectionString => config.GetConnectionString("His") ?? "";

    /// <summary>
    /// The setup id as a query parameter: char(6), the type of every HIS SetupID column. Sent as a plain .NET string it is nvarchar,
    /// and on a database with a SQL collation (SQL_Latin1_General_CP1_CI_AS, common in HIS) SQL Server converts each row's SetupID to
    /// compare it, so no index on (SetupID, ProjectID, …) can seek: every lookup scans its table, and a week of the OR book took over
    /// 30 s on a hospital's data.
    /// </summary>
    public DbString SetupId => new() { Value = _o.SetupId, IsAnsi = true, IsFixedLength = true, Length = Math.Max(6, _o.SetupId.Length) };
    public short ProjectId => _o.ProjectId;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString) && !string.IsNullOrWhiteSpace(_o.SetupId) && _o.ProjectId > 0;

    /// <summary>
    /// Runs a query and maps the rows. HIS errors become a 503 with a plain message; the details go to the log, with the
    /// query (the calling method) and the request's reference, page and user (the request scope). Rows the app cannot map are a
    /// server error naming the query.
    /// </summary>
    /// <summary>A HIS query that takes this long or more is logged as a warning.</summary>
    private const long SlowQueryMs = 2000;

    /// <summary>The HIS settings, for SQL that depends on them (such as which procedures are surgical).</summary>
    public HisOptions Options => _o;

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param, CancellationToken ct, CommandType type = CommandType.Text,
        int? timeoutSeconds = null, [CallerMemberName] string query = "")
    {
        EnsureConfigured();
        var watch = System.Diagnostics.Stopwatch.StartNew(); // the connection's time too
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            var rows = (await cn.QueryAsync<T>(new CommandDefinition(sql, param, commandType: type, commandTimeout: timeoutSeconds ?? _o.CommandTimeoutSeconds, cancellationToken: ct))).AsList();
            // Timing of every HIS query, so the log shows which one is slow on a given hospital's database.
            var ms = watch.ElapsedMilliseconds;
            if (ms >= SlowQueryMs)
                log.LogWarning("HIS query {Query} was slow: {Elapsed} ms, {Rows} rows, {Parameters}", query, ms, rows.Count, Describe(param));
            else
                log.LogInformation("HIS query {Query}: {Elapsed} ms, {Rows} rows", query, ms, rows.Count);
            return rows;
        }
        catch (SqlException e) when (!ct.IsCancellationRequested)
        {
            // Which server and database the connection string names: error 208 (invalid object name) usually means the wrong one.
            log.LogError(e, "HIS query {Query} failed after {Elapsed} ms: SQL error {SqlNumber} on {HisServer}/{HisDatabase}; {SqlDetail}; {Parameters}",
                query, watch.ElapsedMilliseconds, e.Number, Target.Server, Target.Database, SqlErrors.Describe(e, sql), Describe(param));
            // -2: the query ran past the command timeout. Not a reachability or access problem, so say so.
            if (e.Number == -2)
                throw AppError.HisUnavailable("HIS took too long to answer. Try a shorter period, or try again in a moment.");
            throw AppError.HisUnavailable("HIS could not be read. Check that the HIS database is reachable and the login has read access.");
        }
        catch (Exception e) when (e is DataException or InvalidCastException or FormatException)
        {
            throw new InvalidOperationException($"HIS query {query} returned data the app could not read ({Describe(param)}).", e);
        }
        catch (Exception e) when (e is not SqlException and not OperationCanceledException)
        {
            // Such as no free connection in the pool, or a connection string that cannot be read: without this the log would not name the query.
            log.LogError(e, "HIS query {Query} failed after {Elapsed} ms on {HisServer}/{HisDatabase}; {Parameters}", query, watch.ElapsedMilliseconds, Target.Server, Target.Database, Describe(param));
            throw;
        }
    }

    /// <summary>The server and database the connection string names (no credentials). Database "(login default)" when it names none.</summary>
    public (string Server, string Database) Target
    {
        get
        {
            try
            {
                var b = new SqlConnectionStringBuilder(ConnectionString);
                return (b.DataSource, string.IsNullOrWhiteSpace(b.InitialCatalog) ? "(login default)" : b.InitialCatalog);
            }
            catch (ArgumentException) { return ("(unreadable connection string)", ""); }
        }
    }

    /// <summary>
    /// Where the app's HIS connection actually lands (server, database, login) and whether the HIS tables it reads are there.
    /// Answers "the table exists in SSMS but the app says it does not": the app is in another database. Never throws.
    /// </summary>
    public async Task<HisConnectionCheck> CheckAsync(CancellationToken ct)
    {
        if (!IsConfigured) return new HisConnectionCheck { Error = NotConfiguredMessage };
        const string sql = """
            SELECT @@SERVERNAME AS Server, DB_NAME() AS [Database], SUSER_SNAME() AS Login,
                   CAST(CASE WHEN OBJECT_ID('dbo.INP_AdmissionRequest') IS NOT NULL AND OBJECT_ID('dbo.INP_OTReservation') IS NOT NULL
                             THEN 1 ELSE 0 END AS bit) AS HisTablesFound,
                   CAST(CASE WHEN DB_ID('SENTRY') IS NOT NULL THEN 1 ELSE 0 END AS bit) AS SentryFound
            """;
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            var r = await cn.QuerySingleAsync<HisConnectionCheck>(new CommandDefinition(sql, commandTimeout: 10, cancellationToken: ct));
            if (!r.HisTablesFound)
                return r with { Error = $"Connected to database {r.Database} on {r.Server}, but the HIS tables are not there. Set Database= in the connection string to the HIS database." };
            var missing = (await cn.QueryAsync<string>(new CommandDefinition(PermissionsSql, commandTimeout: 10, cancellationToken: ct))).AsList();
            if (missing.Count > 0)
                return r with
                {
                    Reachable = true, MissingPermissions = missing,
                    Error = $"The login {r.Login} lacks {missing.Count} permission(s) the app needs: see missingPermissions.",
                };
            return r with { Reachable = true };
        }
        catch (Exception e) when (e is SqlException or InvalidOperationException or ArgumentException)
        {
            log.LogWarning(e, "HIS check failed on {HisServer}/{HisDatabase}: {SqlHint}", Target.Server, Target.Database, e is SqlException q ? $"SQL error {q.Number}, {SqlErrors.Hint(q.Number)}" : "the connection could not be set up");
            return new HisConnectionCheck { Error = $"HIS is not reachable ({Target.Server}/{Target.Database})." };
        }
    }

    /// <summary>
    /// The grants the app needs (HisObjects) that the login does not have, as "EXECUTE" or "SELECT" and the object name.
    /// HAS_PERMS_BY_NAME gives 0 without the permission and NULL when the object is missing or invisible: both are reported.
    /// The names are the app's own constants, not input.
    /// </summary>
    private static readonly string PermissionsSql = "SELECT p.Name FROM (VALUES " + string.Join(", ",
            HisObjects.Functions.Select(f => $"('EXECUTE dbo.{f}', 'dbo.{f}', 'EXECUTE')")
            .Concat(HisObjects.Tables.Select(t => $"('SELECT dbo.{t}', 'dbo.{t}', 'SELECT')"))
            .Concat(HisObjects.SentryTables.Select(t => $"('SELECT SENTRY.dbo.{t}', 'SENTRY.dbo.{t}', 'SELECT')")))
        + ") AS p(Name, Obj, Perm) WHERE ISNULL(HAS_PERMS_BY_NAME(p.Obj, 'OBJECT', p.Perm), 0) = 0 ORDER BY p.Name";

    /// <summary>The query parameters for the log: ids and dates only (the app passes no patient names or free text).</summary>
    private static string Describe(object? param) =>
        param is null ? "no parameters"
        : string.Join(", ", param.GetType().GetProperties().Select(p => $"{p.Name}={Format(p.GetValue(param))}"));

    private static string Format(object? v) => v switch
    {
        null => "null",
        string s => s,
        DbString s => s.Value,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm:ss"),
        System.Collections.IEnumerable e => $"[{string.Join(",", e.Cast<object?>().Take(20))}{(e.Cast<object?>().Count() > 20 ? ",…" : "")}]",
        _ => v.ToString() ?? "",
    };

    private const string NotConfiguredMessage =
        "HIS is not set up. Set ConnectionStrings:His, His:SetupId and His:ProjectId in appsettings.json.";

    private void EnsureConfigured()
    {
        if (!IsConfigured) throw AppError.HisUnavailable(NotConfiguredMessage);
    }
}

/// <summary>Where the app's HIS connection lands, for /api/health.</summary>
public sealed record HisConnectionCheck
{
    public bool Reachable { get; init; }
    public string? Error { get; init; }
    public string? Server { get; init; }
    public string? Database { get; init; }
    public string? Login { get; init; }
    public bool HisTablesFound { get; init; }
    public bool SentryFound { get; init; }
    /// <summary>Grants the app needs that the login lacks; empty when all is in place.</summary>
    public IReadOnlyList<string> MissingPermissions { get; init; } = [];
}
