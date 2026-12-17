using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

/// <summary>A titled list of name/value pairs on the profile's diagnostics.</summary>
public sealed record DiagSection(string Title, IReadOnlyList<Field> Fields);

public sealed record Field(string Name, string Value);
public sealed record ProfileRole(string Scope, int? ProjectId, int? RoleId, string? RoleName, bool ThisHospital, IReadOnlyList<string> Matches);
public sealed record ProfileAccess(string WouldBe, bool Enforced, IReadOnlyList<string> AdminRoles, IReadOnlyList<string> DoctorRoles);

public sealed record Profile
{
    public required string UserName { get; init; }
    public required string DisplayName { get; init; }
    /// <summary>"vida" (a HIS user, by a VIDA token) or "settings" (the backup login from appsettings.json).</summary>
    public required string Source { get; init; }
    public required string AppRole { get; init; }
    public string? SignedInAt { get; init; }
    public int? MemberId { get; init; }
    public string? SetupId { get; init; }
    public short ProjectId { get; init; }
    public IReadOnlyList<Field> Vida { get; init; } = [];
    public IReadOnlyList<Field> Member { get; init; } = [];
    public IReadOnlyList<ProfileRole> Roles { get; init; } = [];
    public HisDoctorLink? Doctor { get; init; }
    public required ProfileAccess Access { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];

    // ── For investigating problems on the server ──
    /// <summary>How the SENTRY member was matched to the user name (at sign-in, or now).</summary>
    public string? MemberLookup { get; init; }
    /// <summary>When the VIDA token expires (VIDA's own expiry; the app also ends the session after Vida:Token:MaxSessionHours).</summary>
    public string? TokenExpires { get; init; }
    /// <summary>How this server checks VIDA tokens: "signature", "VIDA check", "expiry only" (unsafe) or "off".</summary>
    public string? TokenCheck { get; init; }
    /// <summary>App, request, session, HIS connection and VIDA settings, as name/value pairs.</summary>
    public IReadOnlyList<DiagSection> Diagnostics { get; init; } = [];
    public IReadOnlyList<HisUserPart> SentryParts { get; init; } = [];
    public IReadOnlyDictionary<string, string[]> SentryColumns { get; init; } = new Dictionary<string, string[]>();
    /// <summary>The last sign-in attempts on this server (admins only).</summary>
    public IReadOnlyList<SignInAttempt> RecentSignIns { get; init; } = [];
    /// <summary>How long building this profile took.</summary>
    public long ElapsedMs { get; init; }
}

/// <summary>
/// The signed-in user's profile: what VIDA said at sign-in, and the user's SENTRY record, roles and HIS doctor, read now.
/// The admin/doctor role lists in settings are matched against the roles, to show what the user would be: not enforced yet.
/// </summary>
public sealed class UserProfiles(HisUsers users, HisDb his, IOptions<VidaOptions> vida, VidaLogin vidaLogin, SignInLog signIns,
    IConfiguration config, IWebHostEnvironment env, ILogger<UserProfiles> log)
{
    public const string SourceClaim = "source", MemberClaim = "memberId";
    private readonly VidaOptions _o = vida.Value;

    /// <summary>The SENTRY member of a user name, and how it was found. Never throws.</summary>
    public async Task<MemberLookup> TryFindMemberAsync(string userName, CancellationToken ct)
    {
        if (!his.IsConfigured) return new(null, "HIS is not set up (ConnectionStrings:His, His:SetupId, His:ProjectId)");
        try
        {
            var found = await users.FindMemberIdAsync(userName, ct);
            log.LogInformation("Profile of {User}: SENTRY member {MemberId}: {How}", userName, found.MemberId, found.How);
            return found;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Profile of {User}: the SENTRY user could not be looked up", userName);
            return new(null, $"the SENTRY lookup failed: {(e is AppError ? e.Message : e.GetType().Name + ": " + e.Message)}");
        }
    }

    public async Task<Profile> BuildAsync(HttpContext http, CancellationToken ct)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var user = http.User;
        var name = user.Identity?.Name ?? "";
        var source = user.FindFirstValue(SourceClaim) ?? "settings";
        var errors = new List<string>();
        int? memberId = int.TryParse(user.FindFirstValue(MemberClaim), out var m) ? m : null;
        var lookup = memberId is null ? null : $"the VIDA token's id ({memberId})";

        HisUser? hisUser = null;
        if (source == "vida")
        {
            if (!his.IsConfigured) errors.Add("HIS is not set up (ConnectionStrings:His, His:SetupId, His:ProjectId): the SENTRY user and roles cannot be read.");
            else
            {
                if (memberId is null)
                {
                    var found = await TryFindMemberAsync(name, ct);
                    memberId = found.MemberId;
                    lookup = $"now: {found.How}";
                }
                if (memberId is null) errors.Add($"No SENTRY user (SEC_Member) was found for \"{name}\": {lookup}.");
                else
                {
                    hisUser = await users.ReadAsync(memberId.Value, ct);
                    errors.AddRange(hisUser.Errors);
                }
            }
        }

        var roles = new List<ProfileRole>();
        foreach (var r in hisUser?.Roles ?? [])
        {
            var here = r.ProjectId is null || r.ProjectId == his.ProjectId;
            roles.Add(new ProfileRole(r.Scope, r.ProjectId, r.RoleId, r.RoleName, here,
                here ? Matches(r.RoleId.ToString(), r.RoleName) : []));
        }
        var all = roles.SelectMany(r => r.Matches).ToHashSet();
        return new Profile
        {
            UserName = name,
            DisplayName = user.FindFirstValue("display") ?? name,
            Source = source,
            AppRole = user.FindFirstValue(ClaimTypes.Role) ?? "",
            SignedInAt = user.FindFirstValue("issued"),
            MemberId = memberId,
            SetupId = his.Options.SetupId,
            ProjectId = his.ProjectId,
            // The token's claims, as the API read them (secrets left out); the token itself is never shown.
            Vida = user.Claims.Where(c => c.Type.StartsWith(VidaTokenAuth.ClaimPrefix, StringComparison.Ordinal)).Select(c => new Field(c.Type, c.Value)).ToList(),
            Member = hisUser?.Member.Select(f => new Field(f.Key, f.Value)).ToList() ?? [],
            Roles = roles,
            Doctor = hisUser?.Doctor,
            Access = new ProfileAccess(all.Contains("admin") ? "admin" : all.Contains("doctor") ? "doctor" : "none", false, _o.AdminRoles, _o.DoctorRoles),
            Errors = errors,
            MemberLookup = lookup,
            TokenExpires = DateTime.TryParse(user.FindFirstValue("expires"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var ex) ? ex.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : null,
            TokenCheck = _o.Token.Mode,
            Diagnostics = await DiagnosticsAsync(http, user, ct),
            SentryParts = hisUser?.Parts ?? [],
            SentryColumns = hisUser?.Columns ?? new Dictionary<string, string[]>(),
            RecentSignIns = user.IsInRole(AdminLogin.Role) ? signIns.Recent() : [],
            ElapsedMs = watch.ElapsedMilliseconds,
        };
    }

    /// <summary>Everything about where and how the app runs that helps tell a sign-in or HIS problem apart, as name/value pairs.</summary>
    private async Task<List<DiagSection>> DiagnosticsAsync(HttpContext http, ClaimsPrincipal user, CancellationToken ct)
    {
        static Field F(string name, object? value) => new(name, value switch
        {
            null => "",
            bool b => b ? "Yes" : "No",
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss"),
            IEnumerable<string> l => string.Join(", ", l),
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
        });

        var process = System.Diagnostics.Process.GetCurrentProcess();
        var app = new DiagSection("App", [
            F("Version", typeof(UserProfiles).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "dev"),
            F("Environment", env.EnvironmentName),
            F("Server", Environment.MachineName),
            F("Server time", DateTime.Now),
            F("Time zone", TimeZoneInfo.Local.DisplayName),
            F("Started", process.StartTime),
            F("Runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription),
            F("OS", System.Runtime.InteropServices.RuntimeInformation.OSDescription),
            F("Process user", Environment.UserName),
            F("Site folder", env.ContentRootPath),
            F("Log folder", Path.GetFullPath(config["LogFolder"] ?? config["Logging:File:Folder"] ?? "logs", env.ContentRootPath)),
        ]);

        var issued = DateTime.TryParse(user.FindFirstValue("issued"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : (DateTime?)null;
        var req = http.Request;
        var request = new DiagSection("This request", [
            F("URL", $"{req.Scheme}://{req.Host}{req.PathBase}{req.Path}"),
            F("HTTPS", req.IsHttps),
            F("Client IP", http.Connection.RemoteIpAddress?.ToString()),
            F("X-Forwarded-For", req.Headers["X-Forwarded-For"].ToString()),
            F("X-Forwarded-Proto", req.Headers["X-Forwarded-Proto"].ToString()),
            F("Browser", req.Headers.UserAgent.ToString()),
            F("Signed in at", issued),
            F("Session ends at", user.FindFirstValue(SourceClaim) == "vida" && _o.Token.MaxSessionHours > 0 ? issued?.AddHours(_o.Token.MaxSessionHours) : issued?.AddHours(8)),
            F("Session rule", user.FindFirstValue(SourceClaim) == "vida"
                ? $"VIDA token in the Authorization header: ends when the token expires, or {_o.Token.MaxSessionHours} hours after the VIDA sign-in"
                : "sign-in cookie: ends after 60 idle minutes, or 8 hours after sign-in"),
            F("Sent a VIDA token", VidaTokenAuth.HasBearer(req)),
        ]);

        var c = await his.CheckAsync(ct);
        var o = his.Options;
        var hisSection = new DiagSection("HIS connection", [
            F("Configured", his.IsConfigured),
            F("Reachable", c.Reachable),
            F("Error", c.Error),
            F("Server (settings)", his.Target.Server),
            F("Database (settings)", his.Target.Database),
            F("Server (connected)", c.Server),
            F("Database (connected)", c.Database),
            F("SQL login", c.Login),
            F("HIS tables found", c.HisTablesFound),
            F("SENTRY found", c.SentryFound),
            F("Missing permissions", c.MissingPermissions.Count == 0 ? "none" : string.Join(", ", c.MissingPermissions)),
            F("Setup id", o.SetupId),
            F("Project id", o.ProjectId),
            F("Command time-out", $"{o.CommandTimeoutSeconds} s"),
        ]);

        var extra = _o.ExtraFields.Select(f => $"{f.Key}={(VidaLogin.IsSecret(f.Key) ? "(hidden)" : f.Value)}").ToList();
        var vidaSection = new DiagSection("VIDA settings", [
            F("Configured", _o.IsConfigured),
            F("Server URL", _o.ServerUrl),
            F("Login URL", _o.IsConfigured ? vidaLogin.LoginUrl : ""),
            F("Login fields", $"{_o.UserNameField}{(_o.UserNameAsNumber ? " (number)" : "")}, {_o.PasswordField}, {_o.SetupIdField} (= {o.SetupId}), {_o.ProjectIdField} (= {o.ProjectId})"),
            F("Signed in from", "the browser, directly at VIDA (the browser must reach the login URL: CORS, and HTTPS if this site is HTTPS)"),
            F("Extra fields", extra.Count == 0 ? "none" : string.Join(", ", extra)),
            F("Time-out", $"{_o.TimeoutSeconds} s"),
            F("Accept untrusted certificate", _o.AllowUntrustedCertificate),
            F("Token check", _o.Token.Mode switch
            {
                "expiry only" => "EXPIRY ONLY: signatures are not checked, a made-up token is accepted (Vida:Token:AcceptUnsignedTokens)",
                "off" => "off: VIDA tokens are refused (no Vida:Token:SigningKey or ValidateUrl)",
                "VIDA check" => $"by VIDA at {vidaLogin.ValidateUrl}",
                var m => m,
            }),
            F("Signing key set", !string.IsNullOrWhiteSpace(_o.Token.SigningKey)),
            F("Token issuer / audience", $"{(_o.Token.Issuer.Length > 0 ? _o.Token.Issuer : "not checked")} / {(_o.Token.Audience.Length > 0 ? _o.Token.Audience : "not checked")}"),
            F("Session limit", $"{_o.Token.MaxSessionHours} h after VIDA sign-in"),
            F("Hospital check", _o.Token.CheckHospital ? $"token must be for {o.SetupId}/{o.ProjectId}" : "off"),
            F("Token field", _o.TokenField),
            F("OTP step", _o.Otp.Enabled ? $"on, mode {_o.Otp.Mode}" : "off"),
            F("OTP URL", _o.Otp.Mode.Equals("resubmit", StringComparison.OrdinalIgnoreCase) ? $"{vidaLogin.LoginUrl} (resubmit)" : _o.IsConfigured ? vidaLogin.VerifyUrl : ""),
            F("OTP field", _o.Otp.OtpField),
            F("OTP wanted when true", _o.Otp.RequiredFlags),
            F("OTP sends back", _o.Otp.CarryFields),
            F("Admin roles", _o.AdminRoles.Length == 0 ? "none set" : string.Join(", ", _o.AdminRoles)),
            F("Doctor roles", _o.DoctorRoles.Length == 0 ? "none set" : string.Join(", ", _o.DoctorRoles)),
        ]);
        return [app, request, hisSection, vidaSection];
    }

    /// <summary>"admin" and/or "doctor" when a role id or name is in the settings' lists (case and spaces ignored).</summary>
    public IReadOnlyList<string> Matches(params string?[] idOrNames)
    {
        static bool In(string[] list, string?[] values) =>
            values.Any(v => !string.IsNullOrWhiteSpace(v) && list.Any(l => string.Equals(l.Trim(), v.Trim(), StringComparison.OrdinalIgnoreCase)));
        var m = new List<string>();
        if (In(_o.AdminRoles, idOrNames)) m.Add("admin");
        if (In(_o.DoctorRoles, idOrNames)) m.Add("doctor");
        return m;
    }
}
