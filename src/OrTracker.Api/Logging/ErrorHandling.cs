using System.Security.Claims;
using System.Security.Cryptography;
using OrTracker.Api.Auth;

namespace OrTracker.Api.Logging;

/// <summary>
/// Every request gets a short reference (X-Ref header) and a log scope with it, the method, path and user, so each log line
/// of the request can be found from the reference a user reports. Errors come back as { error: { code, message, ref } }:
/// errors the user can act on with their status, anything else as a 500 whose details go to the log only.
/// </summary>
public static class ErrorHandling
{
    public static IApplicationBuilder UseErrorHandling(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var log = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("OrTracker.Errors");
        var reference = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        ctx.Response.Headers["X-Ref"] = reference;
        using var _ = log.BeginScope(new Dictionary<string, object?>
        {
            ["Ref"] = reference,
            ["Method"] = ctx.Request.Method,
            ["Path"] = ctx.Request.Path.Value + ctx.Request.QueryString.Value,
            ["User"] = ctx.User.FindFirstValue(ClaimTypes.Name) ?? "-",
        });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try { await next(); }
        catch (AppError e)
        {
            if (e.Status >= 500) log.LogError("{Status} {Code}: {Message} | {Context}", e.Status, e.Code, e.Message, Context(ctx, watch.ElapsedMilliseconds));
            else log.LogInformation("{Status} {Code}: {Message}", e.Status, e.Code, e.Message);
            await Write(ctx, e.Status, e.Code, e.Message, reference);
        }
        catch (BadHttpRequestException e)
        {
            log.LogInformation(e, "Bad request");
            await Write(ctx, e.StatusCode, "INVALID", "The request could not be read.", reference);
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            log.LogInformation("Request cancelled by the client");
        }
        catch (Exception e)
        {
            log.LogError(e, "Unhandled error: {ErrorType} | {Context}", e.GetType().Name, Context(ctx, watch.ElapsedMilliseconds));
            await Write(ctx, 500, "SERVER_ERROR",
                $"Something went wrong on the server. Give the support team reference {reference}.", reference);
        }
    });

    /// <summary>What else to know of a failed request: how long it took, who asked (no names) and from which page.</summary>
    private static string Context(HttpContext ctx, long ms)
    {
        var u = ctx.User;
        var who = u.Identity?.IsAuthenticated == true
            ? $"role {(DoctorScope.IsDoctor(u) ? "doctor" : "admin")}, modules {string.Join("+", AppRoles.ModulesOf(u))}, HIS doctor {DoctorScope.DoctorOf(u)?.ToString() ?? "-"}" : "not signed in";
        var page = Uri.TryCreate(ctx.Request.Headers.Referer.ToString(), UriKind.Absolute, out var r) ? r.PathAndQuery : null;
        return $"after {ms} ms, {who}, page {ClientErrors.Clean(page, 300)}, app {typeof(ErrorHandling).Assembly.GetName().Version}";
    }

    private static async Task Write(HttpContext ctx, int status, string code, string message, string reference)
    {
        if (ctx.Response.HasStarted || ctx.RequestAborted.IsCancellationRequested) return;
        ctx.Response.Clear();
        ctx.Response.Headers["X-Ref"] = reference;
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { error = new { code, message, @ref = reference } });
    }
}
