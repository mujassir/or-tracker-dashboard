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

    public string SetupId => _o.SetupId;
    public short ProjectId => _o.ProjectId;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString) && !string.IsNullOrWhiteSpace(_o.SetupId) && _o.ProjectId > 0;

    /// <summary>
    /// Runs a query and maps the rows. HIS errors become a 503 with a plain message; the details go to the log, with the
    /// query (the calling method) and the request's reference, page and user (the request scope). Rows the app cannot map are a
    /// server error naming the query.
    /// </summary>
    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param, CancellationToken ct, CommandType type = CommandType.Text,
        [CallerMemberName] string query = "")
    {
        EnsureConfigured();
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            var rows = await cn.QueryAsync<T>(new CommandDefinition(sql, param, commandType: type, commandTimeout: _o.CommandTimeoutSeconds, cancellationToken: ct));
            return rows.AsList();
        }
        catch (SqlException e) when (!ct.IsCancellationRequested)
        {
            log.LogError(e, "HIS query {Query} failed: SQL error {SqlNumber}, {Parameters}", query, e.Number, Describe(param));
            throw AppError.HisUnavailable("HIS could not be read. Check that the HIS database is reachable and the login has read access.");
        }
        catch (Exception e) when (e is DataException or InvalidCastException or FormatException)
        {
            throw new InvalidOperationException($"HIS query {query} returned data the app could not read ({Describe(param)}).", e);
        }
    }

    /// <summary>Whether HIS answers a trivial query. Never throws.</summary>
    public async Task<(bool Ok, string? Error)> PingAsync(CancellationToken ct)
    {
        if (!IsConfigured) return (false, NotConfiguredMessage);
        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", commandTimeout: 10, cancellationToken: ct));
            return (true, null);
        }
        catch (Exception e) when (e is SqlException or InvalidOperationException or ArgumentException)
        {
            log.LogWarning(e, "HIS ping failed");
            return (false, "HIS is not reachable.");
        }
    }

    /// <summary>The query parameters for the log: ids and dates only (the app passes no patient names or free text).</summary>
    private static string Describe(object? param) =>
        param is null ? "no parameters"
        : string.Join(", ", param.GetType().GetProperties().Select(p => $"{p.Name}={Format(p.GetValue(param))}"));

    private static string Format(object? v) => v switch
    {
        null => "null",
        string s => s,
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
