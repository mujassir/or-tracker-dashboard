using System.Text.RegularExpressions;
using OrTracker.Api.His;

namespace OrTracker.Tests;

/// <summary>The permission check's list (HisObjects) covers every HIS object the app's SQL reads.</summary>
public sealed class HisObjectsTests
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string AppSql() => string.Concat(
        Directory.EnumerateFiles(Path.Combine(Root(), "src", "OrTracker.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.EndsWith("HisObjects.cs"))
            .Select(File.ReadAllText));

    [Fact]
    public void Every_function_and_table_the_sql_reads_is_listed()
    {
        var sql = AppSql();
        var fns = Regex.Matches(sql, @"dbo\.(fn_\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        var tables = Regex.Matches(sql, @"(?<!SENTRY\.)dbo\.((?!fn_)[A-Za-z]+_\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        var sentry = Regex.Matches(sql, @"SENTRY\.dbo\.(\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Empty(fns.Except(HisObjects.Functions));
        Assert.Empty(tables.Except(HisObjects.Tables));
        Assert.Empty(sentry.Except(HisObjects.SentryTables));
    }
}
