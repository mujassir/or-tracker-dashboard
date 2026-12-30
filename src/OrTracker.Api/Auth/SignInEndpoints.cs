using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in. HIS users sign in through this API, which calls VIDA (/vida/login, and /vida/otp when VIDA asks for a one-time code) and
/// gives the browser VIDA's token; the browser sends it with every request (VidaTokenAuth) and /session confirms it. The browser never
/// calls VIDA itself. The backup admin from settings ("Auth") signs in with a cookie (/login).
/// A HIS user's role (admin or doctor) comes from their SENTRY roles (RoleCheck); one with neither is refused. Settings users
/// (Auth, Auth:Users) have the role the settings give them.
/// </summary>
public static class SignInEndpoints
{
    public sealed record LoginBody(string? UserName, string? Password);
    /// <summary>DoctorId: the user's own HIS doctor. Profile: the Profile page is open to them (an admin, and Auth:ProfilePage on).
    /// Modules: "or" and/or "er", the pages their menu has.</summary>
    public sealed record Me(string UserName, string DisplayName, string Role, string Source, int? DoctorId = null, bool Profile = false, IReadOnlyList<string>? Modules = null);

    /// <summary>Carry: the fields VIDA's first answer gave to send back with the code. Password: only used when Vida:Otp:Mode is "resubmit".</summary>
    public sealed record OtpBody(string? UserName, string? Password, string? Code, Dictionary<string, string>? Carry);
    /// <summary>VIDA's token, or (OtpRequired) the one-time code step.</summary>
    public sealed record VidaSignIn(string? Token, bool OtpRequired, string? Message, IReadOnlyDictionary<string, string>? Carry);

    /// <summary>Sign-ins at VIDA a minute from one address: this server must not be a way to guess passwords quickly.</summary>
    private const int VidaCallsPerMinute = 30;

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

        // What the sign-in page needs to know: whether HIS users can sign in, and how their tokens are checked. Nothing secret.
        auth.MapGet("/config", (IOptions<VidaOptions> options) =>
            new { Vida = new { Enabled = options.Value.IsConfigured, TokenCheck = options.Value.Token.Mode } });

        // A HIS user's sign-in, step 1: this server asks VIDA. The password is passed on, never kept or logged.
        auth.MapPost("/vida/login", async (LoginBody body, HttpContext http, VidaLogin vida, SignInLog signIns, IMemoryCache cache, ILoggerFactory logs, CancellationToken ct) =>
        {
            var userName = (body.UserName ?? "").Trim();
            if (userName.Length is 0 or > 64 || string.IsNullOrEmpty(body.Password)) throw AppError.Invalid("Enter your user ID and password.");
            AllowVidaCall(http, vida, cache);
            return Answer(await vida.LoginAsync(userName, body.Password, ct), userName, false, http, signIns, logs);
        });

        // Step 2, when VIDA asked for a one-time code.
        auth.MapPost("/vida/otp", async (OtpBody body, HttpContext http, VidaLogin vida, SignInLog signIns, IMemoryCache cache, ILoggerFactory logs, CancellationToken ct) =>
        {
            var userName = (body.UserName ?? "").Trim();
            var code = (body.Code ?? "").Trim();
            if (userName.Length is 0 or > 64 || code.Length is 0 or > 12) throw AppError.Invalid("Enter the code you received.");
            AllowVidaCall(http, vida, cache);
            return Answer(await vida.VerifyOtpAsync(userName, body.Password ?? "", code, body.Carry, ct), userName, true, http, signIns, logs);
        });

        // Can this server reach VIDA? For the profile page.
        auth.MapPost("/vida/check", async (VidaLogin vida, IOptions<AuthOptions> settings, CancellationToken ct) =>
            !settings.Value.ProfilePage ? throw AppError.NotFound("The Profile page is turned off (Auth:ProfilePage).")
            : !vida.IsConfigured ? throw AppError.Invalid("VIDA is not set up on the server (Vida:ServerUrl).")
            : await vida.CheckAsync(ct))
            .RequireAuthorization(AdminOnly);

        // The backup admin and test users from settings. HIS users sign in with /vida/login.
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
            claims.AddRange(account.Modules.Select(m => new Claim(AppRoles.ModuleClaim, m)));
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            return new Me(account.UserName, account.DisplayName, account.Role, "settings", account.DoctorId,
                account.Role == AppRoles.Admin && settings.Value.ProfilePage, account.Modules);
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

    /// <summary>Refuses a VIDA call when VIDA is not set up, or this address made too many in the last minute.</summary>
    private static void AllowVidaCall(HttpContext http, VidaLogin vida, IMemoryCache cache)
    {
        if (!vida.IsConfigured) throw AppError.ServiceUnavailable("VIDA_UNAVAILABLE", "Sign-in with HIS users is not set up on this server (Vida:ServerUrl).");
        var count = cache.GetOrCreate($"vida-calls:{http.Connection.RemoteIpAddress}", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1); return new int[1]; })!;
        if (Interlocked.Increment(ref count[0]) > VidaCallsPerMinute) throw new AppError(429, "Too many sign-in attempts. Wait a minute and try again.", "TOO_MANY");
    }

    /// <summary>Records what VIDA said, and answers the sign-in page: the token or the code step; 401 refused, 503 VIDA not reachable.</summary>
    private static VidaSignIn Answer(VidaAnswer a, string userName, bool otpStep, HttpContext http, SignInLog signIns, ILoggerFactory logs)
    {
        Record(http, signIns, logs, new SignInAttempt
        {
            UserName = userName, Via = "vida",
            Outcome = a.Outcome switch
            {
                VidaOutcome.Token => "signed-in-at-vida", VidaOutcome.OtpRequired => "otp-required", VidaOutcome.Unreachable => "vida-unreachable",
                _ => otpStep ? "otp-wrong" : "vida-refused",
            },
            RemoteIp = http.Connection.RemoteIpAddress?.ToString(), UserAgent = Agent(http), Trace = a.Trace,
        });
        return a.Outcome switch
        {
            VidaOutcome.Token => new(a.Token, false, null, null),
            VidaOutcome.OtpRequired when !otpStep => new(null, true, a.Message, a.Carry),
            VidaOutcome.Unreachable => throw AppError.ServiceUnavailable("VIDA_UNAVAILABLE", a.Message!),
            _ => throw new AppError(401, a.Message ?? (otpStep ? "The code is not correct." : "User ID or password is incorrect."), otpStep ? "OTP_INVALID" : "REFUSED"),
        };
    }

    private static void Record(HttpContext http, SignInLog signIns, ILoggerFactory logs, SignInAttempt a)
    {
        signIns.Add(a);
        var level = a.Outcome is "signed-in" or "otp-required" or "signed-in-at-vida" ? LogLevel.Information : LogLevel.Warning;
        logs.CreateLogger("OrTracker.Audit").Log(level,
            "AUDIT sign-in {Outcome}: user {User} via {Via}, member {MemberId}, from {RemoteIp}; VIDA {Step} {Url} HTTP {Status} in {Elapsed} ms, message {Message}, error {Error}, sent {Sent}, answer fields {Fields}",
            a.Outcome, a.UserName, a.Via, a.MemberId, a.RemoteIp,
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
            DoctorScope.DoctorOf(u), u.IsInRole(AppRoles.Admin) && settings.Value.ProfilePage, AppRoles.ModulesOf(u));
}
