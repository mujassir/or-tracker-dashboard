using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using OrTracker.Api;
using OrTracker.Api.Logging;

namespace OrTracker.Tests;

/// <summary>Errors reach the log file with the request's reference, and the user gets that reference back.</summary>
public sealed class LoggingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ortracker-logs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private async Task<(WebApplication App, HttpClient Client)> Start()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(new FileLoggerProvider(_folder, 30));
        var app = builder.Build();
        app.UseErrorHandling();
        app.MapGet("/boom", (HttpContext _) => { throw new InvalidOperationException("kaboom detail"); });
        app.MapGet("/his", (HttpContext _) => { throw AppError.HisUnavailable("HIS could not be read."); });
        app.MapGet("/ok", () => "fine");
        await app.StartAsync();
        return (app, app.GetTestClient());
    }

    private string Log() => File.ReadAllText(Directory.GetFiles(_folder, "ortracker-*.log").Single());

    [Fact]
    public async Task An_unhandled_error_is_a_500_with_a_reference_and_the_full_exception_in_the_log()
    {
        var (app, c) = await Start();
        await using var _ = app;
        var res = await c.GetAsync("/boom?x=1");
        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        var err = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        var reference = err.GetProperty("ref").GetString()!;
        Assert.Equal("SERVER_ERROR", err.GetProperty("code").GetString());
        Assert.Matches("^[0-9A-F]{8}$", reference);
        Assert.Contains(reference, err.GetProperty("message").GetString());
        Assert.DoesNotContain("kaboom", err.GetProperty("message").GetString()); // details stay in the log
        Assert.Equal(reference, res.Headers.GetValues("X-Ref").Single());

        var log = Log();
        var line = log.Split('\n').Single(l => l.Contains($"Ref={reference}"));
        Assert.Contains("ERROR OrTracker.Errors", line);
        Assert.Contains($"Ref={reference} Method=GET Path=/boom?x=1 User=-", line);
        Assert.Contains("System.InvalidOperationException: kaboom detail", log);
    }

    [Fact]
    public async Task An_app_error_keeps_its_status_and_carries_a_reference()
    {
        var (app, c) = await Start();
        await using var _ = app;
        var res = await c.GetAsync("/his");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var err = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.Equal("HIS_UNAVAILABLE", err.GetProperty("code").GetString());
        Assert.Contains($"Ref={err.GetProperty("ref").GetString()}", Log());
    }

    [Fact]
    public async Task Successful_requests_still_get_a_reference_header()
    {
        var (app, c) = await Start();
        await using var _ = app;
        var res = await c.GetAsync("/ok");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.Contains("X-Ref"));
    }

    [Fact]
    public async Task A_server_error_says_how_long_it_took_who_asked_and_from_which_page()
    {
        var (app, c) = await Start();
        await using var _ = app;
        c.DefaultRequestHeaders.Referrer = new Uri("http://localhost/er-journey?visit=5");
        await c.GetAsync("/boom");
        await c.GetAsync("/his");
        var lines = Log().Split('\n').Where(l => l.Contains("ERROR OrTracker.Errors")).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Matches(@"after \d+ ms, not signed in, page /er-journey\?visit=5, app ", l));
    }

    [Theory]
    [InlineData(208, "missing")]
    [InlineData(229, "permission")]
    [InlineData(-2, "CommandTimeoutSeconds")]
    [InlineData(18456, "refused the login")]
    [InlineData(99999, "see the SQL error")]
    public void A_SQL_error_is_explained(int number, string says) => Assert.Contains(says, OrTracker.Api.His.SqlErrors.Hint(number));

    [Fact]
    public void The_failing_SQL_line_is_shown()
    {
        const string sql = "SELECT 1\n  FROM dbo.Missing x\n WHERE 1 = 1";
        Assert.Equal("SQL line 2: FROM dbo.Missing x", OrTracker.Api.His.SqlErrors.Line(sql, 2, ""));
        Assert.Contains("fn_X", OrTracker.Api.His.SqlErrors.Line(sql, 2, "fn_X"));
        Assert.Equal("no SQL line given", OrTracker.Api.His.SqlErrors.Line(sql, 0, null));
    }

    [Fact]
    public void Text_from_a_browser_stays_on_one_log_line()
    {
        Assert.DoesNotContain('\n', ClientErrors.Clean("a\r\n2026-01-01 ERROR made up", 100));
        Assert.Equal("abc", ClientErrors.Clean("abcdef", 3));
        Assert.Equal("-", ClientErrors.Clean(null, 3));
    }

    [Fact]
    public void Old_log_files_are_deleted()
    {
        Directory.CreateDirectory(_folder);
        var old = Path.Combine(_folder, $"ortracker-{DateTime.Now.AddDays(-40):yyyy-MM-dd}.log");
        var recent = Path.Combine(_folder, $"ortracker-{DateTime.Now.AddDays(-2):yyyy-MM-dd}.log");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        using (var p = new FileLoggerProvider(_folder, 30)) p.CreateLogger("t").LogInformation("hello");
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.Contains("INFO  t | hello", File.ReadAllText(Path.Combine(_folder, $"ortracker-{DateTime.Now:yyyy-MM-dd}.log")));
    }
}
