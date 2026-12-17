using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in, sign-out and the profile. Two sign-ins: the backup admin from settings ("Auth"), then a HIS user checked by VIDA ("Vida"),
/// with VIDA's one-time code (OTP) step when it asks for one. For now every HIS user who signs in is an admin; the roles they would
/// have are shown on their profile, not enforced. Every attempt is logged (audit) and kept in the recent sign-ins.
/// </summary>
public static class SignInEndpoints
{
    /// <summary>Otp and ChallengeId: the second step, after an answer with otpRequired. The password comes again for "resubmit" mode.</summary>
    public sealed record LoginBody(string? UserName, string? Password, string? Otp = null, string? ChallengeId = null);
    public sealed record Me(string UserName, string DisplayName, string Role, string Source);
    /// <summary>VIDA wants a one-time code: the browser asks for it and posts it back with this id.</summary>
    public sealed record OtpNeeded(bool OtpRequired, string ChallengeId, string? Message, int ExpiresInSeconds, int AttemptsLeft);

    public static void MapSignIn(this RouteGroupBuilder auth)
    {
        auth.MapGet("/status", (HttpContext http) => new { User = http.User.Identity?.IsAuthenticated == true ? MeOf(http.User) : null });

        auth.MapPost("/login", async (LoginBody body, HttpContext http, AdminLogin admin, VidaLogin vida, UserProfiles profiles,
            OtpChallenges challenges, SignInLog signIns, ILoggerFactory logs, CancellationToken ct) =>
        {
            var audit = logs.CreateLogger("OrTracker.Audit");
            var userName = (body.UserName ?? "").Trim();
            var ip = http.Connection.RemoteIpAddress?.ToString();
            var agent = http.Request.Headers.UserAgent.ToString();
            SignInAttempt Attempt(string via, string outcome, VidaTrace? trace = null, MemberLookup? member = null) => new()
            {
                UserName = userName, Via = via, Outcome = outcome, Trace = trace, MemberId = member?.MemberId, MemberLookup = member?.How,
                RemoteIp = ip, UserAgent = agent.Length > 200 ? agent[..200] : agent,
            };
            void Record(SignInAttempt a)
            {
                signIns.Add(a);
                var level = a.Outcome == "signed-in" || a.Outcome == "otp-required" ? LogLevel.Information : LogLevel.Warning;
                audit.Log(level, "AUDIT sign-in {Outcome}: user {User} via {Via}, member {MemberId} ({MemberLookup}), from {RemoteIp}, VIDA HTTP {Status} in {Elapsed} ms, message {Message}, error {Error}",
                    a.Outcome, a.UserName, a.Via, a.MemberId, a.MemberLookup ?? "-", a.RemoteIp, a.Trace?.Status, a.Trace?.ElapsedMs, a.Trace?.Message ?? "-", a.Trace?.Error ?? "-");
            }

            // Step 2: the one-time code.
            if (!string.IsNullOrWhiteSpace(body.Otp))
            {
                var c = challenges.Find(body.ChallengeId, userName);
                if (c is null)
                {
                    Record(Attempt("otp", "otp-expired"));
                    throw new AppError(401, "The code has expired. Sign in again to get a new one.", "OTP_EXPIRED");
                }
                c.Attempts++;
                var v = await vida.VerifyOtpAsync(userName, body.Password, body.Otp.Trim(), c.Carry, ct);
                if (v.Unreachable)
                {
                    Record(Attempt("otp", "vida-unreachable", v.Trace));
                    throw AppError.ServiceUnavailable("VIDA_UNAVAILABLE", "The HIS sign-in service (VIDA) could not be reached. Try again in a moment.");
                }
                if (!v.Ok)
                {
                    var left = challenges.MaxAttempts - c.Attempts;
                    Record(Attempt("otp", "otp-wrong", v.Trace));
                    if (left <= 0)
                    {
                        challenges.End(c.Id);
                        throw new AppError(401, "Too many wrong codes. Sign in again to get a new one.", "OTP_EXPIRED");
                    }
                    throw new AppError(401, $"The code is not correct ({left} attempt{(left == 1 ? "" : "s")} left).", "OTP_INVALID");
                }
                challenges.End(c.Id);
                return Results.Ok(await SignedIn(http, userName, v, profiles, Record, Attempt, ct));
            }

            // Step 1: the backup login from settings, then VIDA.
            if (admin.Check(userName, body.Password))
            {
                Record(Attempt("settings", "signed-in"));
                return Results.Ok(await SignIn(http, admin.UserName, admin.DisplayName, "settings", null, null));
            }
            if (!vida.IsConfigured || userName.Length == 0 || string.IsNullOrEmpty(body.Password))
            {
                Record(Attempt("settings", vida.IsConfigured ? "wrong-password" : "vida-off"));
                throw AppError.Unauthorized("User name or password is incorrect.");
            }

            var r = await vida.CheckAsync(userName, body.Password, ct);
            if (r.Unreachable)
            {
                Record(Attempt("vida", "vida-unreachable", r.Trace));
                throw AppError.ServiceUnavailable("VIDA_UNAVAILABLE", "The HIS sign-in service (VIDA) could not be reached. Try again in a moment.");
            }
            if (r.OtpRequired)
            {
                var c = challenges.Start(userName, r.Carry);
                Record(Attempt("vida", "otp-required", r.Trace));
                return Results.Ok(new OtpNeeded(true, c.Id, r.Trace.Message, (int)(c.Expires - DateTime.UtcNow).TotalSeconds, challenges.MaxAttempts));
            }
            if (!r.Ok)
            {
                Record(Attempt("vida", "wrong-password", r.Trace));
                throw AppError.Unauthorized("User name or password is incorrect.");
            }
            return Results.Ok(await SignedIn(http, userName, r, profiles, Record, Attempt, ct));
        });

        auth.MapPost("/logout", async (HttpContext http, ILoggerFactory logs) =>
        {
            if (http.User.Identity?.IsAuthenticated == true)
                logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT sign-out: user {User}", http.User.Identity.Name);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });
        auth.MapGet("/me", (ClaimsPrincipal user) => MeOf(user)).RequireAuthorization();

        // The signed-in user's profile, with what is needed to investigate sign-in and HIS problems on the server.
        auth.MapGet("/profile", (HttpContext http, UserProfiles profiles, CancellationToken ct) => profiles.BuildAsync(http, ct)).RequireAuthorization();
        // Can this server reach VIDA? DNS, certificate and HTTP status, with no credentials.
        auth.MapGet("/vida-check", (VidaLogin vida, CancellationToken ct) => vida.ProbeAsync(ct)).RequireAuthorization();
    }

    /// <summary>VIDA accepted the user: find their SENTRY member, sign them in, and record it.</summary>
    private static async Task<Me> SignedIn(HttpContext http, string userName, VidaResult r, UserProfiles profiles,
        Action<SignInAttempt> record, Func<string, string, VidaTrace?, MemberLookup?, SignInAttempt> attempt, CancellationToken ct)
    {
        var member = await profiles.TryFindMemberAsync(userName, r, ct);
        record(attempt(r.Trace.Step == "OTP check" ? "otp" : "vida", "signed-in", r.Trace, member));
        return await SignIn(http, userName, r.DisplayName ?? userName, "vida", member.MemberId, VidaSnapshot.Of(r, member.How));
    }

    private static async Task<Me> SignIn(HttpContext http, string userName, string displayName, string source, int? memberId, VidaSnapshot? vida)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, userName),
            new("display", displayName),
            new(ClaimTypes.Role, AdminLogin.Role),
            new(UserProfiles.SourceClaim, source),
            new("issued", DateTime.UtcNow.ToString("O")),
        };
        if (memberId is not null) claims.Add(new(UserProfiles.MemberClaim, memberId.Value.ToString(CultureInfo.InvariantCulture)));
        if (vida is not null) claims.Add(new(VidaSnapshot.Claim, vida.ToJson()));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        return new Me(userName, displayName, AdminLogin.Role, source);
    }

    private static Me MeOf(ClaimsPrincipal u) =>
        new(u.Identity!.Name!, u.FindFirstValue("display") ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "", u.FindFirstValue(UserProfiles.SourceClaim) ?? "settings");
}
