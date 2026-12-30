using Microsoft.Data.SqlClient;

namespace OrTracker.Api.His;

/// <summary>What a failed HIS query says in the log: the likely cause in plain words, and the line of the app's SQL that failed.</summary>
public static class SqlErrors
{
    /// <summary>What a SQL error number usually means on a newly set up HIS connection.</summary>
    public static string Hint(int number) => number switch
    {
        -2 => "the query ran past His:CommandTimeoutSeconds",
        207 => "a column the app reads is not in this hospital's HIS version",
        208 or 2812 or 4121 => "a table or function is missing, or the connection string names the wrong database",
        229 or 230 or 916 or 15247 => "the HIS login lacks a permission: grant SELECT or EXECUTE on the object named",
        4060 => "the login cannot open the database in the connection string",
        18456 or 18452 or 18470 or 18486 or 18487 or 18488 => "HIS refused the login: check the user and password in the connection string",
        -1 or 2 or 53 or 64 or 121 or 233 or 258 or 10053 or 10054 or 10060 or 10061 or 11001 => "the HIS server could not be reached or dropped the connection: check the server name, port and firewall",
        1205 => "a deadlock in HIS: trying again usually works",
        241 or 242 or 245 or 248 or 8114 or 8115 => "HIS holds a value of another type or size than the app expects",
        468 => "two databases with different collations were compared",
        701 or 1105 or 9002 => "the HIS server is out of memory or disk space",
        _ => "see the SQL error below",
    };

    /// <summary>The failing line of the app's own SQL; nothing when the error was inside a HIS procedure or function. The SQL holds no patient data: values go as parameters.</summary>
    public static string Line(string sql, int line, string? procedure)
    {
        if (!string.IsNullOrEmpty(procedure)) return $"in HIS object {procedure}, line {line}";
        var lines = sql.Split('\n');
        if (line < 1 || line > lines.Length) return "no SQL line given";
        var text = lines[line - 1].Trim();
        return $"SQL line {line}: {(text.Length > 300 ? text[..300] + "…" : text)}";
    }

    public static string Describe(SqlException e, string sql) => $"likely cause: {Hint(e.Number)}; {Line(sql, e.LineNumber, e.Procedure)}; state {e.State}, class {e.Class}, connection {e.ClientConnectionId}";
}
