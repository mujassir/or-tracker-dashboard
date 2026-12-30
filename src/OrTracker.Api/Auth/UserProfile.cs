using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

/// <summary>A name and its value on the profile.</summary>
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
    public IReadOnlyList<HisUserPart> SentryParts { get; init; } = [];
    public IReadOnlyDictionary<string, string[]> SentryColumns { get; init; } = new Dictionary<string, string[]>();
    /// <summary>The last sign-in attempts on this server (admins only).</summary>
    public IReadOnlyList<SignInAttempt> RecentSignIns { get; init; } = [];
    /// <summary>How long building this profile took.</summary>
    public long ElapsedMs { get; init; }
}

/// <summary>
/// The signed-in user's profile: what VIDA said at sign-in, and the user's SENTRY record, roles and HIS doctor, read now.
/// The admin/doctor role lists in settings are matched against the roles, to show which role they give.
/// </summary>
public sealed class UserProfiles(HisUsers users, HisDb his, IOptions<VidaOptions> vida, SignInLog signIns, ILogger<UserProfiles> log)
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
                here ? AppRoles.Matches(_o, r.RoleId.ToString(), r.RoleName) : []));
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
            Access = new ProfileAccess(all.Contains(AppRoles.Admin) ? AppRoles.Admin : all.Contains(AppRoles.Doctor) ? AppRoles.Doctor : "none", _o.EnforceRoles, _o.AdminRoles, _o.DoctorRoles),
            Errors = errors,
            MemberLookup = lookup,
            TokenExpires = DateTime.TryParse(user.FindFirstValue("expires"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var ex) ? ex.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : null,
            TokenCheck = _o.Token.Mode,
            SentryParts = hisUser?.Parts ?? [],
            SentryColumns = hisUser?.Columns ?? new Dictionary<string, string[]>(),
            RecentSignIns = user.IsInRole(AdminLogin.Role) ? signIns.Recent() : [],
            ElapsedMs = watch.ElapsedMilliseconds,
        };
    }
}
