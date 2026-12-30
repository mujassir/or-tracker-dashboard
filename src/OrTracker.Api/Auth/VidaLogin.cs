using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace OrTracker.Api.Auth;

/// <summary>
/// Sign-in with a HIS (VIDA) user's own credentials, checked by the VIDA authentication API ("Vida" section). The request shape is
/// set in settings (path and field names), so it can follow the VIDA API without a code change.
/// </summary>
public sealed class VidaOptions
{
    /// <summary>The VIDA API's base address, such as http://10.201.205.60:8060/api. Empty: VIDA sign-in is off.</summary>
    public string ServerUrl { get; set; } = "";

    /// <summary>The login endpoint, relative to ServerUrl. POSTed as JSON.</summary>
    public string LoginPath { get; set; } = "accounts/authenticate";

    /// <summary>
    /// The JSON field names of the user and password in the login request. VIDA's user is the MemberID: "userId": 2804.
    /// </summary>
    public string UserNameField { get; set; } = "userId";
    public string PasswordField { get; set; } = "password";

    /// <summary>Send a user name that is a whole number as a JSON number (VIDA's userId is the MemberID). Others go as text.</summary>
    public bool UserNameAsNumber { get; set; } = true;

    /// <summary>
    /// The JSON field names the hospital is sent in with every login, from the "His" section: SetupID as text ("facilityGroupId":
    /// "010266") and ProjectID as a number ("facilityId": 15). Empty: that one is not sent.
    /// </summary>
    public string SetupIdField { get; set; } = "facilityGroupId";
    public string ProjectIdField { get; set; } = "facilityId";

    /// <summary>More fields sent with every login. Values are sent as strings.</summary>
    public Dictionary<string, string> ExtraFields { get; set; } = [];

    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>Accept a certificate the server does not trust (an internal CA not installed on it). Only for testing.</summary>
    public bool AllowUntrustedCertificate { get; set; }

    /// <summary>
    /// Only HIS users with a role in AdminRoles or DoctorRoles (global, or for His:ProjectId) may sign in, as that role. Off: every
    /// HIS user is an admin.
    /// </summary>
    public bool EnforceRoles { get; set; } = true;

    /// <summary>How long a user's role is reused before SENTRY is read again.</summary>
    public int RoleCacheMinutes { get; set; } = 5;

    /// <summary>A user with any of these roles (SENTRY role id or name) is an admin.</summary>
    public string[] AdminRoles { get; set; } = [];

    /// <summary>A user with any of these roles is a doctor (and not an admin).</summary>
    public string[] DoctorRoles { get; set; } = [];

    /// <summary>A user with any of these roles is an ER doctor: the ER pages, with their own patients. With a role of DoctorRoles too: both.</summary>
    public string[] ErDoctorRoles { get; set; } = [];

    /// <summary>The field of VIDA's login answer that holds the user's token (a JWT), sent to this API on every request.</summary>
    public string TokenField { get; set; } = "access_token";

    /// <summary>How this API checks the VIDA token the browser sends.</summary>
    public VidaTokenOptions Token { get; set; } = new();

    /// <summary>The second step some VIDA environments ask for: a one-time code (OTP) sent to the user.</summary>
    public VidaOtpOptions Otp { get; set; } = new();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServerUrl);
}

/// <summary>
/// How a VIDA token is checked. The browser gets VIDA's token at sign-in and sends it with every request; the API accepts it only when
/// it can tell it is genuine: by its signature (SigningKey, VIDA's JwtSettings:Secret, from the VIDA team), or by asking VIDA
/// (ValidateUrl: a VIDA endpoint that answers 2xx to a valid token). With neither, every token is refused.
/// </summary>
public sealed class VidaTokenOptions
{
    /// <summary>The key VIDA signs its tokens with (HS256). A secret: set it on the server only (appsettings.Production.json or an environment variable).</summary>
    public string SigningKey { get; set; } = "";
    /// <summary>Checked when set: the token's iss and aud must match.</summary>
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    /// <summary>A VIDA endpoint (absolute, or relative to ServerUrl) that answers 2xx to GET with a valid token. Used when there is no SigningKey.</summary>
    public string ValidateUrl { get; set; } = "";
    /// <summary>How long a ValidateUrl answer is reused for the same token.</summary>
    public int CacheMinutes { get; set; } = 5;
    /// <summary>A token issued longer ago than this is refused: the user signs in again (VIDA's own tokens last days).</summary>
    public int MaxSessionHours { get; set; } = 8;
    /// <summary>The token must be for this hospital: its FacilityGroupId and FacilityId claims equal His:SetupId and His:ProjectId.</summary>
    public bool CheckHospital { get; set; } = true;

    /// <summary>
    /// UNSAFE, for now only: with no SigningKey and no ValidateUrl, accept a token by its expiry alone (and the hospital and session
    /// checks). Its signature is NOT checked, so anyone can make a token that passes. Turn off as soon as VIDA's signing key or a
    /// validation endpoint is available.
    /// </summary>
    public bool AcceptUnsignedTokens { get; set; }

    /// <summary>"signature", "VIDA check", "expiry only" (unsafe) or "off" (every token refused).</summary>
    public string Mode => !string.IsNullOrWhiteSpace(SigningKey) ? "signature" : !string.IsNullOrWhiteSpace(ValidateUrl) ? "VIDA check"
        : AcceptUnsignedTokens ? "expiry only" : "off";
}

/// <summary>What the API made of a VIDA token: accepted or why not, and its claims (never the token itself).</summary>
public sealed record VidaToken(bool Ok, string? Error, string? UserId, IReadOnlyList<KeyValuePair<string, string>> Claims, DateTime? IssuedAt, DateTime? Expires);

/// <summary>
/// VIDA's one-time code (OTP) step. When the login answer has one of RequiredFlags set to true, the app asks the user for the code and
/// sends it to VIDA: to VerifyPath ("verify"), or to the login again with the credentials ("resubmit"). Fields of the first answer named
/// in CarryFields (a reference or token VIDA matches the code with) are sent back with it, kept by the sign-in page meanwhile.
/// </summary>
public sealed class VidaOtpOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>"verify": POST VerifyPath with the user name, code and carried fields. "resubmit": POST the login again, plus the code.</summary>
    public string Mode { get; set; } = "verify";
    public string VerifyPath { get; set; } = "Authentication/VerifyOtp";
    public string OtpField { get; set; } = "otp";
    /// <summary>Answer fields (by name, any depth) that mean "send the code" when true.</summary>
    public string[] RequiredFlags { get; set; } =
        ["isOtpRequired", "otpRequired", "requiresOtp", "requireOtp", "isOtpEnabled", "isMfaRequired", "mfaRequired", "isTwoFactorRequired", "twoFactorRequired"];
    /// <summary>Fields of the first answer (by name, any depth) sent back with the code under the same name.</summary>
    public string[] CarryFields { get; set; } =
        ["otpToken", "mfaToken", "tempToken", "token", "accessToken", "sessionId", "transactionId", "requestId", "referenceId", "otpReference", "otpId", "otpRequestId"];
}

/// <summary>
/// How one VIDA call went, for the log and the profile: where it went, what was sent (the password only as its length), the answer's
/// status, size and message, how long it took, and why it failed when it did.
/// </summary>
public sealed record VidaTrace
{
    /// <summary>"sign-in", "OTP check" or "check".</summary>
    public string Step { get; init; } = "";
    public string Url { get; init; } = "";
    public IReadOnlyList<string> Sent { get; init; } = [];
    public int? Status { get; init; }
    public string? Reason { get; init; }
    public string? ContentType { get; init; }
    public int Bytes { get; init; }
    public long ElapsedMs { get; init; }
    public IReadOnlyList<string> AnswerFields { get; init; } = [];
    /// <summary>VIDA's own message ("message", "errorMessage", …), when the answer has one.</summary>
    public string? Message { get; init; }
    /// <summary>Why the call failed: DNS, refused connection, TLS certificate, time-out, server error. Null when it got an answer.</summary>
    public string? Error { get; init; }
}

public enum VidaOutcome { Token, OtpRequired, Refused, Unreachable }

/// <summary>
/// What VIDA said to a login or a one-time code. Token (VIDA's JWT) and Carry (what to send back with the code) go to the sign-in page
/// and are never logged. Message is for the user.
/// </summary>
public sealed record VidaAnswer(VidaOutcome Outcome, VidaTrace Trace, string? Message = null, string? Token = null,
    IReadOnlyDictionary<string, string>? Carry = null);

/// <summary>
/// The calls to VIDA, all made by this server, never by the browser: so the site can be on HTTPS while VIDA is on HTTP, and VIDA needs
/// no CORS settings for it.
/// </summary>
public sealed class VidaLogin(HttpClient http, IOptions<VidaOptions> options, IOptions<OrTracker.Api.His.HisOptions> his,
    IMemoryCache cache, ILogger<VidaLogin> log)
{
    private readonly VidaOptions _o = options.Value;

    public bool IsConfigured => _o.IsConfigured;
    public string LoginUrl => _o.ServerUrl.TrimEnd('/') + "/" + _o.LoginPath.TrimStart('/');

    public string VerifyUrl => _o.ServerUrl.TrimEnd('/') + "/" + _o.Otp.VerifyPath.TrimStart('/');
    public string? ValidateUrl => string.IsNullOrWhiteSpace(_o.Token.ValidateUrl) ? null
        : Uri.TryCreate(_o.Token.ValidateUrl, UriKind.Absolute, out var u) ? u.ToString() : _o.ServerUrl.TrimEnd('/') + "/" + _o.Token.ValidateUrl.TrimStart('/');

    private static readonly string[] MessageNames = ["message", "errorMessage", "error", "msg", "description", "errorDescription", "title", "detail"];
    private static readonly string[] FailFlags = ["isSuccess", "success", "succeeded", "isAuthenticated", "authenticated", "isValid", "valid", "isValidUser"];
    private static readonly string[] TokenNames = ["access_token", "accessToken", "token"];

    /// <summary>Signs a user in at VIDA. Never throws for VIDA's faults: they are Unreachable, with the reason in the trace.</summary>
    public Task<VidaAnswer> LoginAsync(string userName, string password, CancellationToken ct) =>
        SignInAsync("sign-in", LoginUrl, Body(userName, password), ct);

    /// <summary>
    /// Sends the one-time code: to the verify endpoint, or (Otp:Mode "resubmit") the login again with the password. carry: the first
    /// answer's reference fields, from the sign-in page; only those named in Otp:CarryFields are passed on, and none replaces another field.
    /// </summary>
    public Task<VidaAnswer> VerifyOtpAsync(string userName, string password, string code, IReadOnlyDictionary<string, string>? carry, CancellationToken ct)
    {
        var resubmit = _o.Otp.Mode.Equals("resubmit", StringComparison.OrdinalIgnoreCase);
        var body = Body(userName, resubmit ? password : null);
        body[_o.Otp.OtpField] = code;
        foreach (var (name, value) in carry ?? new Dictionary<string, string>())
            if (_o.Otp.CarryFields.Contains(name, StringComparer.OrdinalIgnoreCase)) body.TryAdd(name, value);
        return SignInAsync("OTP check", resubmit ? LoginUrl : VerifyUrl, body, ct);
    }

    /// <summary>Can this server reach VIDA's login? An empty POST, with no user, so no account is touched: any answer means yes.</summary>
    public async Task<VidaTrace> CheckAsync(CancellationToken ct) => (await PostAsync("check", LoginUrl, [], ct)).Trace;

    /// <summary>The login request: extra fields, the hospital, the user (a number when it is one) and the password.</summary>
    private Dictionary<string, object> Body(string userName, string? password)
    {
        var h = his.Value;
        var body = _o.ExtraFields.ToDictionary(f => f.Key, f => (object)f.Value);
        if (!string.IsNullOrWhiteSpace(_o.SetupIdField) && !string.IsNullOrWhiteSpace(h.SetupId)) body[_o.SetupIdField] = h.SetupId;
        if (!string.IsNullOrWhiteSpace(_o.ProjectIdField) && h.ProjectId > 0) body[_o.ProjectIdField] = h.ProjectId;
        body[_o.UserNameField] = _o.UserNameAsNumber && long.TryParse(userName, System.Globalization.NumberStyles.None, null, out var n) ? n : userName;
        if (password is not null) body[_o.PasswordField] = password;
        return body;
    }

    private async Task<VidaAnswer> SignInAsync(string step, string url, Dictionary<string, object> body, CancellationToken ct)
    {
        var (trace, isJson, fields) = await PostAsync(step, url, body, ct);
        // The user gets the cause; the details are in the trace (log and profile).
        if (trace.Status is null) return new(VidaOutcome.Unreachable, trace, $"OR Tracker could not reach VIDA. {trace.Error!.Split(" (")[0]}.");
        if (trace.Status >= 500)
            return new(VidaOutcome.Unreachable, trace with { Error = $"VIDA failed: HTTP {trace.Status} {trace.Reason}" }, $"VIDA failed (HTTP {trace.Status}). Try again, or contact IT.");
        if (trace.Status is < 200 or > 299 || !isJson) return new(VidaOutcome.Refused, trace, trace.Message);

        bool Any(string[] names, string value) =>
            fields.Any(f => names.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase) && f.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
        // A one-time code wanted: checked first, as such an answer often also says "not successful (yet)".
        if (_o.Otp.Enabled && Any(_o.Otp.RequiredFlags, "true"))
        {
            var carry = new Dictionary<string, string>();
            foreach (var f in fields.Where(f => f.Value.Length > 0 && _o.Otp.CarryFields.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase)))
                carry.TryAdd(Leaf(f.Key), f.Value);
            return new(VidaOutcome.OtpRequired, trace, trace.Message, Carry: carry);
        }
        if (Any(FailFlags, "false")) return new(VidaOutcome.Refused, trace, trace.Message);
        var token = First(fields, [_o.TokenField, .. TokenNames]);
        if (token is null || token.Split('.').Length != 3)
        {
            var why = $"VIDA answered without a token in \"{_o.TokenField}\".";
            return new(VidaOutcome.Refused, trace with { Error = why }, why);
        }
        return new(VidaOutcome.Token, trace, Token: token);
    }

    /// <summary>POSTs JSON to VIDA. Trace.Status is null when there was no answer (Trace.Error says why).</summary>
    private async Task<(VidaTrace Trace, bool IsJson, List<KeyValuePair<string, string>> Fields)> PostAsync(string step, string url,
        Dictionary<string, object> body, CancellationToken ct)
    {
        var trace = new VidaTrace
        {
            Step = step, Url = url,
            Sent = body.Select(f => f.Key == _o.PasswordField || f.Key == _o.Otp.OtpField ? $"{f.Key}=({f.Value.ToString()!.Length} characters)"
                : IsSecret(f.Key) ? $"{f.Key}=(hidden)" : $"{f.Key}={JsonSerializer.Serialize(f.Value)}").ToList(),
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_o.TimeoutSeconds, 1, 120)));
        try
        {
            // A plain JSON body with its length (not sent in chunks), which every server reads.
            using var content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
            using var res = await http.PostAsync(url, content, timeout.Token);
            var text = await res.Content.ReadAsStringAsync(timeout.Token);
            List<KeyValuePair<string, string>>? fields = null;
            try
            {
                using var doc = JsonDocument.Parse(text);
                fields = Flatten(doc.RootElement, max: int.MaxValue).ToList(); // whole values: the token is one
            }
            catch (JsonException) { /* not JSON */ }
            var message = First(fields ?? [], MessageNames);
            return (trace with
            {
                Status = (int)res.StatusCode, Reason = res.ReasonPhrase, ContentType = res.Content.Headers.ContentType?.ToString(),
                Bytes = text.Length, ElapsedMs = watch.ElapsedMilliseconds, AnswerFields = (fields ?? []).Take(60).Select(f => f.Key).ToList(),
                Message = message?.Length > 500 ? message[..500] + "…" : message,
            }, fields is not null, fields ?? []);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            var why = Diagnose(e, _o.TimeoutSeconds);
            log.LogError(e, "VIDA {Step}: POST {Url} failed after {Elapsed} ms: {Reason}", step, url, watch.ElapsedMilliseconds, why);
            return (trace with { ElapsedMs = watch.ElapsedMilliseconds, Error = why }, false, []);
        }
    }

    /// <summary>The first non-empty value of a field with one of these names, at any depth.</summary>
    private static string? First(IEnumerable<KeyValuePair<string, string>> fields, string[] names) =>
        fields.FirstOrDefault(f => f.Value.Length > 0 && names.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase)).Value;

    /// <summary>
    /// Checks a VIDA token the browser sent: genuine (signature or VIDA's answer), not expired, for this hospital, and issued within
    /// Token:MaxSessionHours. Never throws; the reason is in Error. Nothing of the token but its claims is returned or logged.
    /// </summary>
    public async Task<VidaToken> ValidateTokenAsync(string token, CancellationToken ct)
    {
        var t = _o.Token;
        var handler = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler { MapInboundClaims = false };
        Microsoft.IdentityModel.JsonWebTokens.JsonWebToken jwt;
        try { jwt = handler.ReadJsonWebToken(token); }
        catch (Exception e) when (e is ArgumentException or Microsoft.IdentityModel.Tokens.SecurityTokenException or FormatException or JsonException)
        {
            return new(false, "The token is not a JWT.", null, [], null, null);
        }
        var claims = JwtClaims(token) ?? [];
        string? Claim(string name) => claims.FirstOrDefault(c => c.Key.Equals("jwt." + name, StringComparison.OrdinalIgnoreCase)).Value;
        var userId = Claim("id") ?? Claim("sub");
        DateTime? issued = jwt.IssuedAt == DateTime.MinValue ? null : jwt.IssuedAt;
        DateTime? expires = jwt.ValidTo == DateTime.MinValue ? null : jwt.ValidTo;
        VidaToken Refuse(string why) => new(false, why, userId, claims, issued, expires);

        switch (t.Mode)
        {
            case "signature":
            {
                var p = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                {
                    IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(t.SigningKey)),
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = ["HS256", "HS384", "HS512"],
                    ValidateIssuer = !string.IsNullOrWhiteSpace(t.Issuer), ValidIssuer = t.Issuer,
                    ValidateAudience = !string.IsNullOrWhiteSpace(t.Audience), ValidAudience = t.Audience,
                    ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.FromMinutes(1),
                };
                var r = await handler.ValidateTokenAsync(token, p);
                if (!r.IsValid)
                    return Refuse(r.Exception switch
                    {
                        Microsoft.IdentityModel.Tokens.SecurityTokenExpiredException => $"The VIDA token expired at {expires?.ToLocalTime():yyyy-MM-dd HH:mm}.",
                        Microsoft.IdentityModel.Tokens.SecurityTokenInvalidSignatureException or Microsoft.IdentityModel.Tokens.SecurityTokenSignatureKeyNotFoundException
                            => "The VIDA token's signature does not match Vida:Token:SigningKey.",
                        { } e => $"The VIDA token is not valid: {e.GetType().Name}: {e.Message}",
                        null => "The VIDA token is not valid.",
                    });
                break;
            }
            case "VIDA check":
            {
                if (expires is { } exp && exp < DateTime.UtcNow.AddMinutes(-1)) return Refuse($"The VIDA token expired at {exp.ToLocalTime():yyyy-MM-dd HH:mm}.");
                var key = "vida-token:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
                if (!cache.TryGetValue(key, out string? verdict))
                {
                    verdict = await AskVidaAsync(token, userId, ct);
                    if (verdict is not null && verdict.StartsWith("transient:", StringComparison.Ordinal)) return Refuse(verdict["transient:".Length..]);
                    cache.Set(key, verdict ?? "", TimeSpan.FromMinutes(Math.Clamp(t.CacheMinutes, 1, 60)));
                }
                if (!string.IsNullOrEmpty(verdict)) return Refuse(verdict);
                break;
            }
            case "expiry only":
                // Not a check of who made the token: see AcceptUnsignedTokens.
                if (expires is null) return Refuse("The VIDA token has no expiry (exp).");
                if (expires < DateTime.UtcNow.AddMinutes(-1)) return Refuse($"The VIDA token expired at {expires.Value.ToLocalTime():yyyy-MM-dd HH:mm}.");
                break;
            default:
                return Refuse("This server cannot check VIDA tokens: set Vida:Token:SigningKey (VIDA's signing key), Vida:Token:ValidateUrl, or (unsafe) Vida:Token:AcceptUnsignedTokens.");
        }

        if (string.IsNullOrEmpty(userId)) return Refuse("The VIDA token has no user id (id or sub claim).");
        if (t.CheckHospital)
        {
            var h = his.Value;
            var group = Claim("FacilityGroupId");
            var facility = Claim("FacilityId");
            if (!string.Equals(group?.Trim(), h.SetupId.Trim(), StringComparison.OrdinalIgnoreCase) || facility?.Trim() != h.ProjectId.ToString())
                return Refuse($"The VIDA token is for facility {group ?? "?"}/{facility ?? "?"}, not this hospital ({h.SetupId}/{h.ProjectId}).");
        }
        if (issued is { } at && t.MaxSessionHours > 0 && at < DateTime.UtcNow.AddHours(-t.MaxSessionHours))
            return Refuse($"Signed in at VIDA more than {t.MaxSessionHours} hours ago ({at.ToLocalTime():yyyy-MM-dd HH:mm}): sign in again.");
        return new(true, null, userId, claims, issued, expires);
    }

    /// <summary>GET ValidateUrl with the token. Null: valid. Else why not; "transient:…" when VIDA could not answer (not cached).</summary>
    private async Task<string?> AskVidaAsync(string token, string? userId, CancellationToken ct)
    {
        var url = ValidateUrl!;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_o.TimeoutSeconds, 1, 120)));
            using var res = await http.SendAsync(req, timeout.Token);
            var status = (int)res.StatusCode;
            log.LogInformation("VIDA token check for user {User}: GET {Url}: HTTP {Status} in {Elapsed} ms", userId, url, status, watch.ElapsedMilliseconds);
            if (res.IsSuccessStatusCode) return null;
            if (status is 401 or 403) return $"VIDA did not accept the token (HTTP {status} from {url}).";
            return $"transient:VIDA could not check the token (HTTP {status} from {url}).";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            var why = Diagnose(e, _o.TimeoutSeconds);
            log.LogError(e, "VIDA token check for user {User}: GET {Url} failed after {Elapsed} ms: {Reason}", userId, url, watch.ElapsedMilliseconds, why);
            return $"transient:VIDA could not check the token: {why}";
        }
    }

    /// <summary>Why a call failed, in words: the innermost cause (DNS, refused, TLS certificate, time-out) and the message chain.</summary>
    public static string Diagnose(Exception e, int timeoutSeconds)
    {
        var chain = new List<string>();
        string? cause = null;
        for (var x = e; x is not null; x = x.InnerException)
        {
            chain.Add($"{x.GetType().Name}: {x.Message}");
            cause ??= x switch
            {
                System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.NoData or System.Net.Sockets.SocketError.TryAgain }
                    => "DNS: the server name does not resolve from this server", // TryAgain: how Linux reports it
                System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused }
                    => "Connection refused: nothing answers on that port",
                System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.TimedOut or System.Net.Sockets.SocketError.HostUnreachable or System.Net.Sockets.SocketError.NetworkUnreachable }
                    => "Network: the server cannot be reached (firewall or routing)",
                System.Security.Authentication.AuthenticationException
                    => "TLS: the VIDA certificate is not trusted by this server (install its CA, or Vida:AllowUntrustedCertificate for testing)",
                TaskCanceledException or OperationCanceledException => $"Time-out: no answer within {timeoutSeconds} s",
                _ => null,
            };
        }
        return $"{cause ?? "Request failed"} ({string.Join(" → ", chain)})";
    }

    /// <summary>
    /// The claims of a JWT ("header.payload.signature", base64url) as "jwt.<claim>", with exp/nbf/iat also as a local time.
    /// Null when the value is not a JWT. The signature is not checked: the claims are only shown, never trusted.
    /// </summary>
    public static List<KeyValuePair<string, string>>? JwtClaims(string value)
    {
        var parts = value.Split('.');
        if (parts.Length != 3 || parts[0].Length < 10 || parts[1].Length < 10) return null;
        static JsonElement? Decode(string b64)
        {
            try
            {
                var s = b64.Replace('-', '+').Replace('_', '/');
                s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
                var doc = JsonDocument.Parse(Convert.FromBase64String(s));
                return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
            }
            catch (Exception e) when (e is FormatException or JsonException or ArgumentException) { return null; }
        }
        if (Decode(parts[0]) is not { } header || !header.TryGetProperty("alg", out _) || Decode(parts[1]) is not { } payload) return null;
        return Flatten(payload, "jwt", 1).Select(c =>
            Leaf(c.Key) is "exp" or "nbf" or "iat" && long.TryParse(c.Value, out var t)
                ? new KeyValuePair<string, string>(c.Key, $"{t} ({DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime:yyyy-MM-dd HH:mm:ss})")
                : c).ToList();
    }

    /// <summary>Every value in the answer as "a.b[0].c" = value. Nested at most 6 levels; long values are cut.</summary>
    private static IEnumerable<KeyValuePair<string, string>> Flatten(JsonElement e, string path = "", int depth = 0, int max = 300)
    {
        if (depth > 6) yield break;
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                    foreach (var f in Flatten(p.Value, path.Length == 0 ? p.Name : $"{path}.{p.Name}", depth + 1, max)) yield return f;
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in e.EnumerateArray().Take(100))
                    foreach (var f in Flatten(item, $"{path}[{i++}]", depth + 1, max)) yield return f;
                break;
            case JsonValueKind.Null or JsonValueKind.Undefined:
                yield return new(path, "");
                break;
            default:
                var v = e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText();
                yield return new(path, v.Length > max ? v[..max] + "…" : v);
                break;
        }
    }

    /// <summary>The last name in a path: "data.roles[0].roleName" → "roleName".</summary>
    private static string Leaf(string path)
    {
        var name = path[(path.LastIndexOf('.') + 1)..];
        var b = name.IndexOf('[');
        return b >= 0 ? name[..b] : name;
    }

    /// <summary>Words that make a name secret when they are a whole word of it ("PIN", "apiKey"), and inside a word ("accessToken").</summary>
    private static readonly string[] SecretWords = ["token", "password", "passwd", "pwd", "secret", "salt", "hash", "pin", "finger", "key"];
    /// <summary>Names that hold a one-time code itself (a flag such as "isOtpRequired" is not secret and is shown).</summary>
    private static readonly string[] CodeNames = ["otp", "otpCode", "otpValue", "verificationCode", "oneTimeCode", "mfaCode"];
    private static readonly string[] SecretParts = ["token", "password", "passwd", "secret", "hash", "finger", "session"];

    /// <summary>A value never kept or shown: tokens, passwords, PINs, keys.</summary>
    public static bool IsSecret(string name)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(name, @"[^A-Za-z0-9]+|(?<=[a-z0-9])(?=[A-Z])")
            .Where(p => p.Length > 0).Select(p => p.ToLowerInvariant());
        return CodeNames.Contains(Leaf(name), StringComparer.OrdinalIgnoreCase) || parts.Any(p => SecretWords.Contains(p)) || SecretParts.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
