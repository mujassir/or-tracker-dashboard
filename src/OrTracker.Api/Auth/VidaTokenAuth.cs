using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in by a VIDA token: the browser signs in at VIDA itself and sends "Authorization: Bearer &lt;VIDA token&gt;" with every API
/// request. The token is checked as Vida:Token says (VidaLogin.ValidateTokenAsync); the user is the token's id (the HIS MemberID).
/// A refused token answers 401 with the reason in the X-Auth-Error header, and is logged.
/// </summary>
public sealed class VidaTokenAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logs, UrlEncoder encoder, VidaLogin vida)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logs, encoder)
{
    public const string SchemeName = "Vida";
    private const string ErrorItem = "vida-token-error";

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

        string? Claim(string name) => t.Claims.FirstOrDefault(c => c.Key.Equals(ClaimPrefix + name, StringComparison.OrdinalIgnoreCase)).Value;
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, t.UserId!),
            new("display", Claim("Name") ?? t.UserId!),
            new(ClaimTypes.Role, AdminLogin.Role), // every HIS user is an admin for now
            new(UserProfiles.SourceClaim, "vida"),
            new("issued", (t.IssuedAt ?? DateTime.UtcNow).ToString("O", CultureInfo.InvariantCulture)),
        };
        if (t.Expires is { } exp) claims.Add(new("expires", exp.ToString("O", CultureInfo.InvariantCulture)));
        if (int.TryParse(t.UserId, out _)) claims.Add(new(UserProfiles.MemberClaim, t.UserId!));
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
