using System.Security.Cryptography;
using System.Text;

namespace OrTracker.Api.Auth;

/// <summary>
/// The backup sign-in from settings ("Auth" section): the admin (UserName, Password), and more users in Users, each with a role
/// (admin or doctor), for testing roles without VIDA. They work wherever the settings have them: keep Users out of production.
/// </summary>
public sealed class AuthOptions
{
    public string UserName { get; set; } = "admin";
    public string Password { get; set; } = "123";
    public string DisplayName { get; set; } = "Administrator";
    public List<SettingsUser> Users { get; set; } = [];
    /// <summary>The Profile page (admins only): its menu link, page and API. Off: hidden from everyone, the API answers 404.</summary>
    public bool ProfilePage { get; set; } = true;
}

public sealed class SettingsUser
{
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>"admin" or "doctor".</summary>
    public string Role { get; set; } = AppRoles.Doctor;
    /// <summary>
    /// The user's HIS doctor (HIS_Doctor.DoctorID). A doctor sees only that doctor's data, and needs one. An admin with one sees it by
    /// default on the Doctor pages and can still pick any doctor.
    /// </summary>
    public int? DoctorId { get; set; }
    /// <summary>A doctor's pages: "or" (surgeries, the default), "er" (emergency), or "both". An admin has both.</summary>
    public string Module { get; set; } = AppRoles.Or;
}

/// <summary>A settings user who signed in.</summary>
public sealed record SettingsAccount(string UserName, string DisplayName, string Role, int? DoctorId, IReadOnlyList<string> Modules);

public sealed class AdminLogin(Microsoft.Extensions.Options.IOptions<AuthOptions> options)
{
    public const string Role = AppRoles.Admin;
    private readonly AuthOptions _o = options.Value;

    public string UserName => _o.UserName;
    public string DisplayName => _o.DisplayName;

    /// <summary>True when both match the admin. The password is compared in fixed time, so timing gives nothing away.</summary>
    public bool Check(string? userName, string? password) => Find(userName, password)?.UserName == _o.UserName;

    /// <summary>
    /// The settings user (the admin, or one of Users) with this user name and password, or null. Users with an empty password or an
    /// unknown role, or a doctor with no DoctorId, never sign in.
    /// </summary>
    public SettingsAccount? Find(string? userName, string? password)
    {
        var name = (userName ?? "").Trim();
        var accounts = new[] { new SettingsUser { UserName = _o.UserName, Password = _o.Password, DisplayName = _o.DisplayName, Role = Role } }
            .Concat(_o.Users);
        SettingsAccount? found = null;
        foreach (var u in accounts)
        {
            var nameOk = u.UserName.Length > 0 && string.Equals(name, u.UserName.Trim(), StringComparison.OrdinalIgnoreCase);
            var passOk = CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(password ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(u.Password)));
            var role = u.Role.Trim().ToLowerInvariant();
            var doctorOk = role != AppRoles.Doctor || u.DoctorId > 0; // a doctor without a HIS doctor never signs in
            if (nameOk & passOk && u.Password.Length > 0 && AppRoles.All.Contains(role) && doctorOk && found is null)
                found = new(u.UserName.Trim(), u.DisplayName.Length > 0 ? u.DisplayName : u.UserName.Trim(), role, u.DoctorId > 0 ? u.DoctorId : null,
                    role == AppRoles.Admin || u.Module.Trim().Equals("both", StringComparison.OrdinalIgnoreCase) ? AppRoles.Modules
                    : u.Module.Trim().Equals(AppRoles.Er, StringComparison.OrdinalIgnoreCase) ? [AppRoles.Er] : [AppRoles.Or]);
        }
        return found;
    }
}
