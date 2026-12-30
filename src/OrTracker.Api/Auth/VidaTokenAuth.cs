using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in by a VIDA token: the browser gets VIDA's token at sign-in (/api/auth/vida/login) and sends "Authorization: Bearer &lt;VIDA token&gt;" with every API
/// request. The token is checked as Vida:Token says (VidaLogin.ValidateTokenAsync); the user is the token's id (the HIS MemberID).
/// A refused token answers 401 with the reason in the X-Auth-Error header, and is logged.
/// </summary>
public sealed class VidaTokenAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logs, UrlEncoder encoder, VidaLogin vida, RoleCheck roles)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logs, encoder)
{
    public const string SchemeName = "Vida";
    private const string ErrorItem = "vida-token-error";
    /// <summary>A valid VIDA user with no admin or doctor role: (user id, name, RoleVerdict), for the sign-in's answer.</summary>
    public const string NoRoleItem = "vida-no-role";

    /// <summary>Token claims are kept on the user as "jwt.&lt;claim&gt;", for the profile (secrets left out).</summary>
    public const string ClaimPrefix = "jwt.";

    public static bool HasBearer(HttpRequest r) => r.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!HasBearer(Request)) return AuthenticateResult.NoResult();
        var token = Request.Headers.Authorization.ToString()[7..].Trim();
        var t = await vida.ValidateTokenAsync(token, Context.RequestAborted);
        if (!t.Ok)
        {
            Context.Items[ErrorItem] = t.Error;
            Logger.LogWarning("VIDA token refused: user {User}, {Path}: {Reason}", t.UserId ?? "?", Request.Path, t.Error);
            return AuthenticateResult.Fail(t.Error ?? "VIDA token refused");
        }

        // The app role, from the user's HIS roles. Refused like a bad token, with the reason.
        var verdict = await roles.CheckAsync(t.UserId!, Context.RequestAborted);
        if (verdict.Role is null)
        {
            Context.Items[ErrorItem] = verdict.Refusal;
            if (verdict.NoRole)
                Context.Items[NoRoleItem] = (t.UserId!, t.Claims.FirstOrDefault(c => c.Key.Equals(ClaimPrefix + "Name", StringComparison.OrdinalIgnoreCase)).Value, verdict);
            Logger.LogWarning("VIDA user refused: user {User}, {Path}: {Reason}", t.UserId, Request.Path, verdict.Refusal);
            return AuthenticateResult.Fail(verdict.Refusal ?? "No role in this app");
        }

        string? Claim(string name) => t.Claims.FirstOrDefault(c => c.Key.Equals(ClaimPrefix + name, StringComparison.OrdinalIgnoreCase)).Value;
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, t.UserId!),
            new("display", Claim("Name") ?? t.UserId!),
            new(ClaimTypes.Role, verdict.Role),
            new(UserProfiles.SourceClaim, "vida"),
            new("issued", (t.IssuedAt ?? DateTime.UtcNow).ToString("O", CultureInfo.InvariantCulture)),
        };
        claims.AddRange((verdict.Modules ?? []).Select(m => new Claim(AppRoles.ModuleClaim, m)));
        if (t.Expires is { } exp) claims.Add(new("expires", exp.ToString("O", CultureInfo.InvariantCulture)));
        if (int.TryParse(t.UserId, out _)) claims.Add(new(UserProfiles.MemberClaim, t.UserId!));
        // A doctor sees their own data only: the HIS doctor linked to their member (HIS_Doctor.MemberID), else the token's DoctorId.
        var doctorId = verdict.DoctorId ?? (int.TryParse(Claim("DoctorId"), out var d) && d > 0 ? d : null);
        if (verdict.Role == AppRoles.Doctor && doctorId is null)
        {
            var why = $"User {t.UserId} has a doctor role but is not linked to a HIS doctor (HIS_Doctor.MemberID, or DoctorId in the VIDA token).";
            Context.Items[ErrorItem] = why;
            Logger.LogWarning("VIDA user refused: user {User}, {Path}: {Reason}", t.UserId, Request.Path, why);
            return AuthenticateResult.Fail(why);
        }
        if (doctorId is not null) claims.Add(new(DoctorScope.DoctorClaim, doctorId.Value.ToString(CultureInfo.InvariantCulture)));
        claims.AddRange(t.Claims.Where(c => !VidaLogin.IsSecret(c.Key)).Select(c => new Claim(c.Key, c.Value)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    /// <summary>401, never a redirect; the reason a token was refused goes in X-Auth-Error for the sign-in page and the browser's tools.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        Response.Headers.WWWAuthenticate = "Bearer";
        if (Context.Items[ErrorItem] is string error)
            Response.Headers["X-Auth-Error"] = new string(error.Where(c => c is >= ' ' and <= '~').Take(300).ToArray());
        return Task.CompletedTask;
    }
}
