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
/// A HIS user's role (admin or doctor) comes from their SENTRY roles (RoleCheck); one with neither is refused. Settings users
/// (Auth, Auth:Users) have the role the settings give them.
/// </summary>
public static class SignInEndpoints
{
    public sealed record LoginBody(string? UserName, string? Password);
    /// <summary>DoctorId: the user's own HIS doctor. Profile: the Profile page is open to them (an admin, and Auth:ProfilePage on).</summary>
    public sealed record Me(string UserName, string DisplayName, string Role, string Source, int? DoctorId = null, bool Profile = false);

    /// <summary>What the browser reports of a sign-in at VIDA (no password, code or token). Not trusted: only logged and shown.</summary>
    public sealed record BrowserAttempt(string? UserName, string? Outcome, VidaTrace? Trace);

    private static readonly string[] BrowserOutcomes = ["otp-required", "otp-wrong", "vida-refused", "vida-unreachable", "token-missing", "signed-in-at-vida"];

    public static void MapSignIn(this RouteGroupBuilder auth)
    {
        // Who is signed in; for a VIDA token that was refused, why (the sign-in page shows it).
        auth.MapGet("/status", async (HttpContext http, IOptions<AuthOptions> settings) =>
        {
            if (http.User.Identity?.IsAuthenticated == true) return new { User = (Me?)MeOf(http.User, settings), TokenError = (string?)null };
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

        // The backup admin and test users from settings. HIS users do not sign in here: their browser signs in at VIDA.
        auth.MapPost("/login", async (LoginBody body, HttpContext http, AdminLogin admin, IOptions<AuthOptions> settings, SignInLog signIns, ILoggerFactory logs) =>
        {
            var userName = (body.UserName ?? "").Trim();
            var account = admin.Find(userName, body.Password);
            var ok = account is not null;
            Record(http, signIns, logs, new SignInAttempt
            {
                UserName = userName, Via = "settings", Outcome = ok ? "signed-in" : "wrong-password",
                RemoteIp = http.Connection.RemoteIpAddress?.ToString(), UserAgent = Agent(http),
            });
            if (!ok) throw AppError.Unauthorized("User name or password is incorrect.");
            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, account!.UserName),
                new("display", account.DisplayName),
                new(ClaimTypes.Role, account.Role),
                new(UserProfiles.SourceClaim, "settings"),
                new("issued", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)),
            };
            if (account.DoctorId is { } doctorId) claims.Add(new(DoctorScope.DoctorClaim, doctorId.ToString(CultureInfo.InvariantCulture)));
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            return new Me(account.UserName, account.DisplayName, account.Role, "settings", account.DoctorId,
                account.Role == AppRoles.Admin && settings.Value.ProfilePage);
        });

        // After VIDA signed the user in: the browser calls this with the new token. The token is checked like on every request; a
        // refused one answers 401 with the reason (X-Auth-Error). Both are logged and kept in the recent sign-ins, as the server's own
        // record of the sign-in.
        auth.MapPost("/session", async (HttpContext http, SignInLog signIns, HisDb his, IOptions<AuthOptions> settings, ILoggerFactory logs) =>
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
                // Signed in at VIDA, but none of their roles is listed for this app: say so plainly, with their roles (403, NO_ROLE).
                if (http.Items[VidaTokenAuth.NoRoleItem] is ValueTuple<string, string?, RoleVerdict> noRole)
                {
                    var (userId, name, verdict) = noRole;
                    Record(http, signIns, logs, attempt with { UserName = userId, Outcome = "no-role", MemberId = int.TryParse(userId, out var mid) ? mid : null });
                    return Results.Json(new
                    {
                        Error = new
                        {
                            Code = "NO_ROLE",
                            Message = "Your role is not set up to use OR Tracker. Please contact the IT team and ask them to add your role to OR Tracker.",
                            UserId = userId, Name = name, his.ProjectId,
                            Roles = (verdict.All ?? []).Select(r => new
                            {
                                r.RoleId, r.RoleName, r.Scope, r.ProjectId, ThisHospital = AppRoles.CountsHere(r, his.ProjectId),
                            }).OrderByDescending(r => r.ThisHospital).ThenBy(r => r.ProjectId).ThenBy(r => r.RoleName),
                        },
                    }, statusCode: StatusCodes.Status403Forbidden);
                }
                Record(http, signIns, logs, attempt);
                return Results.Challenge(authenticationSchemes: [VidaTokenAuth.SchemeName]); // 401, the reason in X-Auth-Error
            }
            var user = result.Principal!;
            int? memberId = int.TryParse(user.FindFirstValue(UserProfiles.MemberClaim), out var m) ? m : null;
            Record(http, signIns, logs, attempt with { MemberId = memberId, MemberLookup = memberId is null ? null : "the VIDA token's id" });
            return Results.Ok(MeOf(user, settings));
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
        auth.MapGet("/me", (ClaimsPrincipal user, IOptions<AuthOptions> settings) => MeOf(user, settings)).RequireAuthorization();

        // The signed-in user's profile, with what is needed to investigate sign-in and HIS problems on the server. Admins only.
        auth.MapGet("/profile", (HttpContext http, UserProfiles profiles, IOptions<AuthOptions> settings, CancellationToken ct) =>
            settings.Value.ProfilePage ? profiles.BuildAsync(http, ct) : throw AppError.NotFound("The Profile page is turned off (Auth:ProfilePage)."))
            .RequireAuthorization(AdminOnly);
    }

    /// <summary>Signed in as an admin: a doctor gets 403.</summary>
    private static void AdminOnly(Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder p) =>
        p.RequireAuthenticatedUser().RequireRole(AppRoles.Admin);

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

    private static Me MeOf(ClaimsPrincipal u, IOptions<AuthOptions> settings) =>
        new(u.Identity!.Name!, u.FindFirstValue("display") ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "", u.FindFirstValue(UserProfiles.SourceClaim) ?? "settings",
            DoctorScope.DoctorOf(u), u.IsInRole(AppRoles.Admin) && settings.Value.ProfilePage);
}
