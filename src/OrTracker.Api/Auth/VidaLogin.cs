using System.Net;
using System.Text.Json;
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
    /// Log VIDA's answer with its values (secrets left out) on a successful sign-in, not only its field names. Refusals are always
    /// logged with values. On while HIS sign-in is being set up; turn off once it works, as the answer holds the user's details.
    /// </summary>
    public bool LogAnswerValues { get; set; } = true;

    /// <summary>A user with any of these roles (SENTRY role id or name, or a role in the VIDA answer) is an admin. Not enforced yet.</summary>
    public string[] AdminRoles { get; set; } = [];

    /// <summary>A user with any of these roles is a doctor. Not enforced yet.</summary>
    public string[] DoctorRoles { get; set; } = [];

    /// <summary>The second step some VIDA environments ask for: a one-time code (OTP) sent to the user.</summary>
    public VidaOtpOptions Otp { get; set; } = new();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServerUrl);
}

/// <summary>
/// VIDA's one-time code (OTP) step. When the login answer has one of RequiredFlags set to true, the app asks the user for the code and
/// sends it to VIDA: to VerifyPath ("verify"), or to the login again with the credentials ("resubmit"). Fields of the first answer named
/// in CarryFields (a reference or token VIDA matches the code with) are sent back with it, kept on the server meanwhile.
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
    public int ExpiryMinutes { get; set; } = 5;
    public int MaxAttempts { get; set; } = 5;
}

public sealed record VidaRole(string? Id, string? Name);

/// <summary>
/// How one VIDA call went, for the log and the profile: where it went, what was sent (the password only as its length), the answer's
/// status, size and message, how long it took, and why it failed when it did.
/// </summary>
public sealed record VidaTrace
{
    /// <summary>"sign-in" or "OTP check".</summary>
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

/// <summary>What VIDA said about a sign-in. Fields are the answer's values, flattened ("data.memberName"), secrets left out.</summary>
public sealed record VidaResult(bool Ok, IReadOnlyList<KeyValuePair<string, string>> Fields, int? MemberId, string? DisplayName,
    string? Email, IReadOnlyList<VidaRole> Roles)
{
    public static VidaResult Refused => new(false, [], null, null, null, []);
    /// <summary>VIDA could not be reached or failed (Trace.Error says why): not the user's fault.</summary>
    public bool Unreachable { get; init; }
    public VidaTrace Trace { get; init; } = new();
    /// <summary>The answer field the MemberID was read from, such as "data.memberId".</summary>
    public string? MemberIdField { get; init; }
    /// <summary>VIDA asks for a one-time code before it signs the user in.</summary>
    public bool OtpRequired { get; init; }
    /// <summary>The first answer's fields to send back with the code (may hold tokens: kept on the server only, never logged).</summary>
    public IReadOnlyDictionary<string, string> Carry { get; init; } = new Dictionary<string, string>();
}

/// <summary>A GET on the VIDA server, with no credentials: whether its name resolves, its certificate, and the HTTP status.</summary>
public sealed record VidaProbe(string Url, bool Configured, IReadOnlyList<string> Addresses, string? DnsError, int? Status, string? Reason,
    long ElapsedMs, string? Certificate, string? CertificateProblem, string? Error, string ServerTime);

public sealed class VidaLogin(HttpClient http, IOptions<VidaOptions> options, IOptions<OrTracker.Api.His.HisOptions> his, ILogger<VidaLogin> log)
{
    private readonly VidaOptions _o = options.Value;

    public bool IsConfigured => _o.IsConfigured;
    public string LoginUrl => _o.ServerUrl.TrimEnd('/') + "/" + _o.LoginPath.TrimStart('/');

    public string VerifyUrl => _o.ServerUrl.TrimEnd('/') + "/" + _o.Otp.VerifyPath.TrimStart('/');

    /// <summary>
    /// Asks VIDA whether the user name and password are right. Refused (Ok false) for a wrong password; OtpRequired when VIDA wants a
    /// one-time code next; Unreachable when VIDA cannot be reached or fails. Every call is logged with its trace; the password is never
    /// logged, only its length.
    /// </summary>
    public Task<VidaResult> CheckAsync(string userName, string password, CancellationToken ct) =>
        SendAsync("sign-in", LoginUrl, Body(_o, his.Value, userName, password), userName, ct);

    /// <summary>
    /// Sends the one-time code: to the verify endpoint with the user name and the first answer's carried fields, or (Mode "resubmit")
    /// to the login again with the password. Same answers as CheckAsync; OtpRequired again means the code was not accepted.
    /// </summary>
    public Task<VidaResult> VerifyOtpAsync(string userName, string? password, string otp, IReadOnlyDictionary<string, string> carry, CancellationToken ct)
    {
        Dictionary<string, object> body;
        string url;
        if (_o.Otp.Mode.Equals("resubmit", StringComparison.OrdinalIgnoreCase))
        {
            body = Body(_o, his.Value, userName, password ?? "");
            url = LoginUrl;
        }
        else
        {
            body = Body(_o, his.Value, userName, null);
            url = VerifyUrl;
        }
        foreach (var c in carry) body[c.Key] = c.Value;
        body[_o.Otp.OtpField] = otp;
        return SendAsync("OTP check", url, body, userName, ct);
    }

    private async Task<VidaResult> SendAsync(string step, string url, Dictionary<string, object> body, string userName, CancellationToken ct)
    {
        var sent = body.Select(f => f.Key == _o.PasswordField || f.Key == _o.Otp.OtpField ? $"{f.Key}=({Convert.ToString(f.Value)?.Length ?? 0} characters)"
            : IsSecret(f.Key) ? $"{f.Key}=(hidden)" : $"{f.Key}={JsonSerializer.Serialize(f.Value)}").ToList();
        var trace = new VidaTrace { Step = step, Url = url, Sent = sent };
        log.LogInformation("VIDA {Step} for {User}: POST {Url}, sending {Sent}, time-out {Timeout} s, untrusted certificates {Untrusted}",
            step, userName, url, string.Join(", ", sent), _o.TimeoutSeconds, _o.AllowUntrustedCertificate ? "accepted" : "refused");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        HttpResponseMessage res;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_o.TimeoutSeconds, 1, 120)));
            // A plain JSON body with its length (not streamed in chunks), which every server reads.
            using var content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
            res = await http.PostAsync(url, content, timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            var why = Diagnose(e, _o.TimeoutSeconds);
            log.LogError(e, "VIDA {Step} for {User}: {Url} could not be reached after {Elapsed} ms: {Reason}", step, userName, url, watch.ElapsedMilliseconds, why);
            return VidaResult.Refused with { Unreachable = true, Trace = trace with { ElapsedMs = watch.ElapsedMilliseconds, Error = why } };
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonElement? json = null;
            try { if (!string.IsNullOrWhiteSpace(text)) json = JsonDocument.Parse(text).RootElement.Clone(); }
            catch (JsonException) { /* not JSON: judged by the status alone */ }
            var fields = json is { } j ? Flatten(j).ToList() : [];
            trace = trace with
            {
                Status = (int)res.StatusCode, Reason = res.ReasonPhrase, ContentType = res.Content.Headers.ContentType?.ToString(),
                Bytes = text.Length, ElapsedMs = watch.ElapsedMilliseconds, AnswerFields = fields.Select(f => f.Key).ToList(),
                Message = fields.FirstOrDefault(f => MessageNames.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase) && f.Value.Length > 0).Value,
            };
            // The answer without secrets, cut short: what VIDA said (its message, flags, user details) is what explains a refusal.
            var answer = json is null ? (text.Length == 0 ? "(empty)" : $"(not JSON) {Cut(text, 500)}")
                : Cut(string.Join(", ", fields.Select(f => IsSecret(f.Key) ? $"{f.Key}=(hidden)" : $"{f.Key}={f.Value}")), 2000);

            VidaResult result;
            if ((int)res.StatusCode >= 500)
                result = VidaResult.Refused with { Unreachable = true, Trace = trace with { Error = $"VIDA failed: HTTP {(int)res.StatusCode} {res.ReasonPhrase}" } };
            else if (!res.IsSuccessStatusCode || (json is null && text.Length > 0)) result = VidaResult.Refused with { Trace = trace };
            else result = Parse(json ?? default, _o.Otp) with { Trace = trace };

            if (result.OtpRequired)
                log.LogInformation("VIDA {Step} for {User}: one-time code required, HTTP {Status} in {Elapsed} ms, message {Message}, sending back {Carry}; answer {Answer}",
                    step, userName, trace.Status, trace.ElapsedMs, trace.Message ?? "(none)", string.Join(",", result.Carry.Keys), answer);
            else if (result.Ok)
                log.LogInformation("VIDA {Step} for {User}: accepted, HTTP {Status} in {Elapsed} ms, member {MemberId} (from {MemberField}), {Roles} role(s); answer {Answer}",
                    step, userName, trace.Status, trace.ElapsedMs, result.MemberId, result.MemberIdField ?? "no field", result.Roles.Count,
                    _o.LogAnswerValues ? answer : string.Join(",", trace.AnswerFields));
            else if (result.Unreachable)
                log.LogError("VIDA {Step} for {User}: VIDA failed, HTTP {Status} {Reason} in {Elapsed} ms; answer {Answer}",
                    step, userName, trace.Status, trace.Reason, trace.ElapsedMs, answer);
            else
                log.LogWarning("VIDA {Step} for {User}: refused, HTTP {Status} {Reason} in {Elapsed} ms, message {Message}; answer {Answer}",
                    step, userName, trace.Status, trace.Reason, trace.ElapsedMs, trace.Message ?? "(none)", answer);
            return result;
        }
    }

    /// <summary>
    /// A GET on ServerUrl with no credentials, to tell DNS, connection, certificate and HTTP problems apart on the server.
    /// Uses its own connection so the certificate can be read; the configured certificate rule still applies.
    /// </summary>
    public async Task<VidaProbe> ProbeAsync(CancellationToken ct)
    {
        var url = _o.ServerUrl;
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        if (!_o.IsConfigured) return new VidaProbe("", false, [], null, null, null, 0, null, null, "Vida:ServerUrl is not set.", now);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var addresses = new List<string>();
        string? dnsError = null, cert = null, certProblem = null, error = null, reason = null;
        int? status = null;
        try
        {
            var host = new Uri(url).Host;
            addresses.AddRange((await System.Net.Dns.GetHostAddressesAsync(host, ct)).Select(a => a.ToString()));
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or UriFormatException or ArgumentException)
        {
            dnsError = e.Message;
        }

        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, c, _, errors) =>
            {
                if (c is not null) cert = $"{c.Subject}; issued by {c.Issuer}; valid {c.NotBefore:yyyy-MM-dd} to {c.NotAfter:yyyy-MM-dd}";
                if (errors != System.Net.Security.SslPolicyErrors.None) certProblem = errors.ToString();
                return errors == System.Net.Security.SslPolicyErrors.None || _o.AllowUntrustedCertificate;
            },
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Clamp(_o.TimeoutSeconds, 1, 120)) };
        try
        {
            using var res = await client.GetAsync(url, ct);
            status = (int)res.StatusCode;
            reason = res.ReasonPhrase;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            error = Diagnose(e, _o.TimeoutSeconds);
        }
        var probe = new VidaProbe(url, true, addresses, dnsError, status, reason, watch.ElapsedMilliseconds, cert, certProblem, error, now);
        log.LogInformation("VIDA check: GET {Url}: addresses {Addresses}, DNS error {DnsError}, HTTP {Status} {Reason} in {Elapsed} ms, certificate {Certificate}, certificate problem {CertificateProblem}, error {Error}",
            url, string.Join(",", addresses), dnsError ?? "none", status, reason, probe.ElapsedMs, cert ?? "none", certProblem ?? "none", error ?? "none");
        return probe;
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

    private static readonly string[] MessageNames = ["message", "errorMessage", "error", "msg", "description", "errorDescription", "title", "detail"];

    private static string Cut(string s, int max) => s.Length > max ? s[..max] + "…" : s;

    /// <summary>The login request: ExtraFields, the hospital (His:SetupId, His:ProjectId), then the user name and password.</summary>
    public static Dictionary<string, object> Body(VidaOptions o, OrTracker.Api.His.HisOptions his, string userName, string? password)
    {
        var body = o.ExtraFields.ToDictionary(f => f.Key, f => (object)f.Value);
        if (!string.IsNullOrWhiteSpace(o.SetupIdField) && !string.IsNullOrWhiteSpace(his.SetupId)) body[o.SetupIdField] = his.SetupId;
        if (!string.IsNullOrWhiteSpace(o.ProjectIdField) && his.ProjectId > 0) body[o.ProjectIdField] = his.ProjectId;
        body[o.UserNameField] = o.UserNameAsNumber && long.TryParse(userName, System.Globalization.NumberStyles.None, null, out var number) ? number : userName;
        if (password is not null) body[o.PasswordField] = password;
        return body;
    }

    /// <summary>Reads a VIDA login answer: refused when it holds an explicit "not successful" flag; otherwise the user's details.</summary>
    public static VidaResult Parse(JsonElement answer, VidaOtpOptions? otp = null)
    {
        var all = answer.ValueKind == JsonValueKind.Undefined ? [] : Flatten(answer).ToList();
        // VIDA puts the user's details in its access token (a JWT): its claims are added as "jwt.<claim>". Read for the profile and
        // the log only; the token itself is never kept, and nothing in it is trusted for access.
        if (answer.ValueKind != JsonValueKind.Undefined)
            foreach (var f in Flatten(answer, max: int.MaxValue))
                if (JwtClaims(f.Value) is { } claims) { all.AddRange(claims); break; }
        string? Find(params string[] names) => all.FirstOrDefault(f => names.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase)).Value;

        // A one-time code wanted: checked first, as such an answer often also says "not successful (yet)".
        if (otp is { Enabled: true } && all.Any(f => otp.RequiredFlags.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase)
                                                    && f.Value.Equals("true", StringComparison.OrdinalIgnoreCase)))
        {
            var carry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Read again uncut: a token is longer than the shown values.
            foreach (var f in Flatten(answer, max: int.MaxValue).Where(f => f.Value.Length > 0 && otp.CarryFields.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase)))
                carry.TryAdd(Leaf(f.Key), f.Value);
            return VidaResult.Refused with { OtpRequired = true, Carry = carry };
        }

        foreach (var flag in new[] { "isSuccess", "success", "succeeded", "isAuthenticated", "authenticated", "isValid", "valid", "isValidUser" })
            if (string.Equals(Find(flag), "false", StringComparison.OrdinalIgnoreCase)) return VidaResult.Refused;

        var fields = all.Where(f => !IsSecret(f.Key)).ToList();
        var memberField = all.FirstOrDefault(f => new[] { "memberId", "userId" }.Contains(Leaf(f.Key), StringComparer.OrdinalIgnoreCase) && int.TryParse(f.Value, out _));
        // VIDA's token: "id" (and "sub") is the MemberID.
        if (memberField.Key is null)
            memberField = all.Where(f => f.Key is "jwt.id" or "jwt.sub" && int.TryParse(f.Value, out _)).OrderBy(f => f.Key == "jwt.id" ? 0 : 1).FirstOrDefault();
        int? memberId = memberField.Key is null ? null : int.Parse(memberField.Value);
        // One role per object ("roles[0].roleId" and "roles[0].roleName" together), or per plain value ("roles[0]": "Surgeon").
        var roles = all.Where(f => IsRoleKey(f.Key) && f.Value.Length > 0)
            .GroupBy(f => Leaf(f.Key).Equals("roles", StringComparison.OrdinalIgnoreCase) ? f.Key : f.Key[..Math.Max(0, f.Key.LastIndexOf('.'))])
            .Select(g =>
            {
                var id = g.FirstOrDefault(f => Leaf(f.Key).Equals("roleId", StringComparison.OrdinalIgnoreCase)).Value;
                var name = g.FirstOrDefault(f => !Leaf(f.Key).Equals("roleId", StringComparison.OrdinalIgnoreCase)).Value;
                if (name is not null && id is null && int.TryParse(name, out _)) (id, name) = (name, null); // a plain "42" is an id
                return new VidaRole(id, name);
            })
            .Distinct().ToList();
        return new VidaResult(true, fields, memberId,
            Find("displayName", "memberName", "fullName", "name", "employeeName"), Find("email", "emailAddress"), roles) { MemberIdField = memberField.Key };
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

    /// <summary>A role name or id in the answer: under a "roles" list, or a field called role/roleName/roleId.</summary>
    private static bool IsRoleKey(string path)
    {
        var leaf = Leaf(path);
        if (leaf.Equals("role", StringComparison.OrdinalIgnoreCase) || leaf.Equals("roleName", StringComparison.OrdinalIgnoreCase)
            || leaf.Equals("roleId", StringComparison.OrdinalIgnoreCase)) return true;
        // A plain list of strings: "roles[0]".
        return System.Text.RegularExpressions.Regex.IsMatch(path, @"(^|\.)roles\[\d+\]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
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
