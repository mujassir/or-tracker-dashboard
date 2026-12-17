using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in. HIS users sign in at VIDA from the browser (with its one-time code step when VIDA asks for one), then send VIDA's token
/// with every request (VidaTokenAuth). This API gives the browser VIDA's login settings (/config), records what the browser saw
/// (/attempt) and confirms the token (/session). The backup admin from settings ("Auth") signs in here with a cookie (/login).
/// For now every HIS user is an admin; the roles they would have are shown on their profile, not enforced.
/// </summary>
public static class SignInEndpoints
{
    public sealed record LoginBody(string? UserName, string? Password);
    public sealed record Me(string UserName, string DisplayName, string Role, string Source);

    /// <summary>What the browser reports of a sign-in at VIDA (no password, code or token). Not trusted: only logged and shown.</summary>
    public sealed record BrowserAttempt(string? UserName, string? Outcome, VidaTrace? Trace);

    private static readonly string[] BrowserOutcomes = ["otp-required", "otp-wrong", "vida-refused", "vida-unreachable", "token-missing", "signed-in-at-vida"];

    public static void MapSignIn(this RouteGroupBuilder auth)
    {
        // Who is signed in; for a VIDA token that was refused, why (the sign-in page shows it).
        auth.MapGet("/status", async (HttpContext http) =>
        {
            if (http.User.Identity?.IsAuthenticated == true) return new { User = (Me?)MeOf(http.User), TokenError = (string?)null };
            string? error = null;
            if (VidaTokenAuth.HasBearer(http.Request)) error = (await http.AuthenticateAsync(VidaTokenAuth.SchemeName)).Failure?.Message;
            return new { User = (Me?)null, TokenError = error };
        });

        // VIDA's login settings for the browser: where to sign in, the request's fields, the hospital, the one-time code step, and
        // whether this server can accept VIDA tokens at all. Nothing secret.
        auth.MapGet("/config", (IOptions<VidaOptions> options, IOptions<HisOptions> his, VidaLogin vida) =>
        {
            var o = options.Value;
            return new
            {
                Vida = new
                {
                    Enabled = o.IsConfigured,
                    LoginUrl = o.IsConfigured ? vida.LoginUrl : null,
                    o.UserNameField, o.PasswordField, o.UserNameAsNumber,
                    o.SetupIdField, his.Value.SetupId, o.ProjectIdField, his.Value.ProjectId,
                    o.ExtraFields, o.TokenField, o.TimeoutSeconds,
                    TokenCheck = o.Token.Mode,
                    Otp = new
                    {
                        o.Otp.Enabled, o.Otp.Mode, VerifyUrl = o.IsConfigured ? vida.VerifyUrl : null, o.Otp.OtpField,
                        o.Otp.RequiredFlags, o.Otp.CarryFields,
                    },
                },
            };
        });

        // The backup admin from settings. HIS users do not sign in here: their browser signs in at VIDA.
        auth.MapPost("/login", async (LoginBody body, HttpContext http, AdminLogin admin, SignInLog signIns, ILoggerFactory logs) =>
        {
            var userName = (body.UserName ?? "").Trim();
            var ok = admin.Check(userName, body.Password);
            Record(http, signIns, logs, new SignInAttempt
            {
                UserName = userName, Via = "settings", Outcome = ok ? "signed-in" : "wrong-password",
                RemoteIp = http.Connection.RemoteIpAddress?.ToString(), UserAgent = Agent(http),
            });
            if (!ok) throw AppError.Unauthorized("User name or password is incorrect.");
            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, admin.UserName),
                new("display", admin.DisplayName),
                new(ClaimTypes.Role, AdminLogin.Role),
                new(UserProfiles.SourceClaim, "settings"),
                new("issued", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)),
            };
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            return new Me(admin.UserName, admin.DisplayName, AdminLogin.Role, "settings");
        });

        // After VIDA signed the user in: the browser calls this with the new token. The token is checked like on every request; a
        // refused one answers 401 with the reason (X-Auth-Error). Both are logged and kept in the recent sign-ins, as the server's own
        // record of the sign-in.
        auth.MapPost("/session", async (HttpContext http, SignInLog signIns, UserProfiles profiles, ILoggerFactory logs, CancellationToken ct) =>
        {
            var result = VidaTokenAuth.HasBearer(http.Request) ? await http.AuthenticateAsync(VidaTokenAuth.SchemeName) : AuthenticateResult.NoResult();
            var attempt = new SignInAttempt
            {
                UserName = result.Principal?.Identity?.Name ?? "?", Via = "vida",
                Outcome = result.Succeeded ? "signed-in" : "token-refused",
                RemoteIp = http.Connection.RemoteIpAddress?.ToString(), UserAgent = Agent(http),
                Trace = result.Succeeded ? null : new VidaTrace { Step = "token check", Error = result.Failure?.Message ?? "No VIDA token was sent." },
            };
            if (!result.Succeeded)
            {
                Record(http, signIns, logs, attempt);
                return Results.Challenge(authenticationSchemes: [VidaTokenAuth.SchemeName]); // 401, the reason in X-Auth-Error
            }
            var user = result.Principal!;
            int? memberId = int.TryParse(user.FindFirstValue(UserProfiles.MemberClaim), out var m) ? m : null;
            Record(http, signIns, logs, attempt with { MemberId = memberId, MemberLookup = memberId is null ? null : "the VIDA token's id" });
            return Results.Ok(MeOf(user));
        });

        // What the browser saw at VIDA, for the log and the recent sign-ins: refusals, OTP steps, VIDA not reachable from the browser
        // (CORS, mixed content). Anyone can call it, so it is size-checked and limited per address, and marked "browser" everywhere.
        auth.MapPost("/attempt", (BrowserAttempt body, HttpContext http, SignInLog signIns, IMemoryCache cache, ILoggerFactory logs) =>
        {
            var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
            var count = cache.GetOrCreate($"attempts:{ip}", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1); return new int[1]; })!;
            if (Interlocked.Increment(ref count[0]) > 30) return Results.StatusCode(429);
            static string? Cut(string? s, int max) => s is null ? null : s.Length > max ? s[..max] + "…" : s;
            var t = body.Trace;
            Record(http, signIns, logs, new SignInAttempt
            {
                UserName = Cut(body.UserName?.Trim(), 64) ?? "?",
                Via = "browser",
                Outcome = BrowserOutcomes.Contains(body.Outcome) ? body.Outcome! : "other",
                RemoteIp = ip, UserAgent = Agent(http),
                Trace = t is null ? null : new VidaTrace
                {
                    Step = Cut(t.Step, 40) ?? "", Url = Cut(t.Url, 300) ?? "", Sent = t.Sent.Take(20).Select(x => Cut(x, 200)!).ToList(),
                    Status = t.Status, Reason = Cut(t.Reason, 100), ContentType = Cut(t.ContentType, 100), Bytes = t.Bytes, ElapsedMs = t.ElapsedMs,
                    AnswerFields = t.AnswerFields.Take(60).Select(x => Cut(x, 100)!).ToList(), Message = Cut(t.Message, 500), Error = Cut(t.Error, 500),
                },
            });
            return Results.NoContent();
        });

        auth.MapPost("/logout", async (HttpContext http, ILoggerFactory logs) =>
        {
            if (http.User.Identity?.IsAuthenticated == true)
                logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT sign-out: user {User}", http.User.Identity.Name);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); // a VIDA token is dropped by the browser
            return Results.NoContent();
        });
        auth.MapGet("/me", (ClaimsPrincipal user) => MeOf(user)).RequireAuthorization();

        // The signed-in user's profile, with what is needed to investigate sign-in and HIS problems on the server.
        auth.MapGet("/profile", (HttpContext http, UserProfiles profiles, CancellationToken ct) => profiles.BuildAsync(http, ct)).RequireAuthorization();
        // Can this server reach VIDA? DNS, certificate and HTTP status, with no credentials.
        auth.MapGet("/vida-check", (VidaLogin vida, CancellationToken ct) => vida.ProbeAsync(ct)).RequireAuthorization();
    }

    private static void Record(HttpContext http, SignInLog signIns, ILoggerFactory logs, SignInAttempt a)
    {
        signIns.Add(a);
        var level = a.Outcome is "signed-in" or "otp-required" or "signed-in-at-vida" ? LogLevel.Information : LogLevel.Warning;
        logs.CreateLogger("OrTracker.Audit").Log(level,
            "AUDIT sign-in {Outcome}: user {User} via {Via}{Reported}, member {MemberId}, from {RemoteIp}; VIDA {Step} {Url} HTTP {Status} in {Elapsed} ms, message {Message}, error {Error}, sent {Sent}, answer fields {Fields}",
            a.Outcome, a.UserName, a.Via, a.Via == "browser" ? " (reported by the browser)" : "", a.MemberId, a.RemoteIp,
            a.Trace?.Step ?? "-", a.Trace?.Url ?? "-", a.Trace?.Status, a.Trace?.ElapsedMs, a.Trace?.Message ?? "-", a.Trace?.Error ?? "-",
            a.Trace is null ? "-" : string.Join(", ", a.Trace.Sent), a.Trace is null ? "-" : string.Join(",", a.Trace.AnswerFields));
    }

    private static string Agent(HttpContext http)
    {
        var a = http.Request.Headers.UserAgent.ToString();
        return a.Length > 200 ? a[..200] : a;
    }

    private static Me MeOf(ClaimsPrincipal u) =>
        new(u.Identity!.Name!, u.FindFirstValue("display") ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "", u.FindFirstValue(UserProfiles.SourceClaim) ?? "settings");
}
