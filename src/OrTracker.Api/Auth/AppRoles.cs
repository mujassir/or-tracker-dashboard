using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Auth;

/// <summary>The app's roles. Admin wins when a user has both.</summary>
public static class AppRoles
{
    public const string Admin = "admin";
    public const string Doctor = "doctor";
    public static readonly string[] All = [Admin, Doctor];

    /// <summary>What a doctor's pages are about: surgeries ("or"), the emergency department ("er"), or both. Admins have both.</summary>
    public const string Or = "or";
    public const string Er = "er";
    public const string ModuleClaim = "module";
    public static readonly string[] Modules = [Or, Er];

    /// <summary>The user's modules. A sign-in from before the ER module says nothing of modules: a doctor of it is an OR doctor.</summary>
    public static IReadOnlyList<string> ModulesOf(System.Security.Claims.ClaimsPrincipal user)
    {
        if (user.IsInRole(Admin)) return Modules;
        var own = Modules.Where(m => user.HasClaim(ModuleClaim, m)).ToList();
        return own.Count > 0 ? own : [Or];
    }

    /// <summary>"admin" and/or "doctor" for a role id or name in Vida:AdminRoles / Vida:DoctorRoles or Vida:ErDoctorRoles (case and spaces ignored).</summary>
    public static IReadOnlyList<string> Matches(VidaOptions o, params string?[] idOrNames)
    {
        var m = new List<string>();
        if (In(o.AdminRoles, idOrNames)) m.Add(Admin);
        if (In(o.DoctorRoles, idOrNames) || In(o.ErDoctorRoles, idOrNames)) m.Add(Doctor);
        return m;
    }

    private static bool In(string[] list, string?[] values) =>
        values.Any(v => !string.IsNullOrWhiteSpace(v) && list.Any(l => string.Equals(l.Trim(), v.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <summary>The modules of a doctor, from their SENTRY roles that count here.</summary>
    public static IReadOnlyList<string> ModulesOf(VidaOptions o, IEnumerable<HisRole> roles, int projectId)
    {
        var here = roles.Where(r => CountsHere(r, projectId)).Select(r => new string?[] { r.RoleId.ToString(), r.RoleName }).ToList();
        var m = new List<string>();
        if (here.Any(r => In(o.DoctorRoles, r))) m.Add(Or);
        if (here.Any(r => In(o.ErDoctorRoles, r))) m.Add(Er);
        return m;
    }

    /// <summary>A SENTRY role counts when it is global or for this hospital (His:ProjectId); roles in other hospitals do not.</summary>
    public static bool CountsHere(HisRole r, int projectId) => r.ProjectId is null || r.ProjectId == projectId;

    /// <summary>The user's app role from their SENTRY roles: admin, doctor, or null (neither).</summary>
    public static string? Of(VidaOptions o, IEnumerable<HisRole> roles, int projectId)
    {
        var all = roles.Where(r => CountsHere(r, projectId)).SelectMany(r => Matches(o, r.RoleId.ToString(), r.RoleName)).ToHashSet();
        return all.Contains(Admin) ? Admin : all.Contains(Doctor) ? Doctor : null;
    }
}

/// <summary>
/// What the role check made of a HIS user: their app role, or why they may not sign in; DoctorId: their HIS doctor. NoRole: their
/// roles were read and none is listed (not an error): the sign-in page says so and shows All, every role they have.
/// </summary>
public sealed record RoleVerdict(string? Role, string? Refusal, IReadOnlyList<string> Roles, int? DoctorId = null,
    IReadOnlyList<HisRole>? All = null, bool NoRole = false, IReadOnlyList<string>? Modules = null);

/// <summary>A member's SENTRY roles, the HIS doctor linked to them (HIS_Doctor.MemberID), and errors when some could not be read.</summary>
public sealed record HisRoleRead(IReadOnlyList<HisRole> Roles, IReadOnlyList<string> Errors, int? DoctorId);

/// <summary>Where a HIS user's roles come from (SENTRY); replaced in tests.</summary>
public interface IHisRoleSource
{
    Task<HisRoleRead> ReadAsync(int memberId, CancellationToken ct);
}

public sealed class SentryRoleSource(HisUsers users) : IHisRoleSource
{
    public async Task<HisRoleRead> ReadAsync(int memberId, CancellationToken ct)
    {
        var u = await users.ReadAsync(memberId, ct);
        return new(u.Roles, u.Errors, u.Doctor is { DoctorId: > 0 } d ? d.DoctorId : null);
    }
}

/// <summary>
/// The app role of a HIS user who signed in at VIDA, by their SENTRY roles and Vida:AdminRoles / Vida:DoctorRoles. With
/// Vida:EnforceRoles off, every HIS user is an admin (as before). Answers are kept for a few minutes per member, so SENTRY is not
/// read on every request; a role change applies within that time. When the roles cannot be read the user is refused, not let in.
/// </summary>
public sealed class RoleCheck(IHisRoleSource source, HisDb his, IOptions<VidaOptions> options, IMemoryCache cache, ILogger<RoleCheck> log)
{
    private readonly VidaOptions _o = options.Value;

    public async Task<RoleVerdict> CheckAsync(string userId, CancellationToken ct)
    {
        if (!_o.EnforceRoles) return new(AppRoles.Admin, null, []);
        if (!int.TryParse(userId, out var memberId)) return new(null, $"User {userId} is not a HIS member id: roles cannot be checked.", []);
        if (!his.IsConfigured) return new(null, "HIS is not set up on this server, so roles cannot be checked (Vida:EnforceRoles is on).", []);

        var key = $"app-role:{memberId}";
        if (cache.TryGetValue(key, out RoleVerdict? kept) && kept is not null) return kept;

        IReadOnlyList<HisRole> roles; IReadOnlyList<string> errors; int? doctorId;
        try { (roles, errors, doctorId) = await source.ReadAsync(memberId, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Roles of HIS user {MemberId} could not be read", memberId);
            return new(null, $"Your HIS roles could not be read ({(e is AppError ? e.Message : e.GetType().Name)}). Try again, or ask IT.", []);
        }
        var here = roles.Where(r => AppRoles.CountsHere(r, his.ProjectId)).Select(r => $"{r.RoleId} {r.RoleName}".Trim()).ToList();
        var role = AppRoles.Of(_o, roles, his.ProjectId);
        RoleVerdict verdict;
        if (role is not null) verdict = new(role, null, here, doctorId, Modules: role == AppRoles.Admin ? AppRoles.Modules : AppRoles.ModulesOf(_o, roles, his.ProjectId));
        else if (errors.Count > 0)
        {
            log.LogWarning("Roles of HIS user {MemberId} could not all be read: {Errors}", memberId, string.Join("; ", errors));
            return new(null, $"Your HIS roles could not be read: {string.Join("; ", errors)}", here); // not kept: may be passing
        }
        else verdict = new(null, $"User {memberId} has no admin or doctor role for this hospital (project {his.ProjectId})"
            + (here.Count > 0 ? $"; roles here: {string.Join(", ", here)}." : "; no roles here."), here, null, roles, NoRole: true);

        log.LogInformation("Role of HIS user {MemberId}: {Role}, HIS doctor {DoctorId}; roles here: {Roles}", memberId, role ?? "none (refused)",
            doctorId, string.Join(", ", here));
        cache.Set(key, verdict, TimeSpan.FromMinutes(role is null ? 1 : Math.Clamp(_o.RoleCacheMinutes, 1, 60)));
        return verdict;
    }
}
