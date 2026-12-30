using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace OrTracker.Api.Logging;

/// <summary>An error in the browser: a page that broke without the server knowing.</summary>
public sealed record ClientError(string? Message, string? Stack, string? Page);

/// <summary>POST /api/client-errors: errors of the app's pages, from signed-in users, go to the same log file as the server's.</summary>
public static class ClientErrors
{
    private const int PerMinute = 60;
    private static readonly object Gate = new();
    private static (long Minute, int Count) _window;

    public static void MapClientErrors(this IEndpointRouteBuilder app) => app.MapPost("/api/client-errors", (ClientError e, HttpContext http, ILoggerFactory logs) =>
    {
        // A page that fails over and over must not fill the disk.
        if (Allowed(Environment.TickCount64 / 60_000))
            logs.CreateLogger("OrTracker.Browser").LogError("Browser error on {BrowserPage}: {BrowserMessage} | stack: {BrowserStack} | {Browser}",
                Clean(e.Page, 300), Clean(e.Message, 1000), Clean(e.Stack, 4000), Clean(http.Request.Headers.UserAgent.ToString(), 200));
        return Results.NoContent();
    }).RequireAuthorization().WithMetadata(new RequestSizeLimitAttribute(32 * 1024));

    private static bool Allowed(long minute)
    {
        lock (Gate)
        {
            _window = _window.Minute == minute ? (minute, _window.Count + 1) : (minute, 1);
            return _window.Count <= PerMinute;
        }
    }

    /// <summary>One line, at most <paramref name="max"/> long: text from a browser must not look like log lines of its own.</summary>
    public static string Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return "-";
        var sb = new StringBuilder();
        foreach (var c in s.Length > max ? s[..max] : s) sb.Append(c == '\n' ? " ⏎ " : char.IsControl(c) || c is '\u2028' or '\u2029' ? " " : c.ToString());
        return sb.ToString().Trim();
    }
}
