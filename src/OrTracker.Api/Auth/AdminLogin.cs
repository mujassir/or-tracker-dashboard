using System.Security.Cryptography;
using System.Text;

namespace OrTracker.Api.Auth;

/// <summary>The one sign-in for now: a single admin whose user name and password come from settings ("Auth" section).</summary>
public sealed class AuthOptions
{
    public string UserName { get; set; } = "admin";
    public string Password { get; set; } = "123";
    public string DisplayName { get; set; } = "Administrator";
}

public sealed class AdminLogin(Microsoft.Extensions.Options.IOptions<AuthOptions> options)
{
    public const string Role = "admin";
    private readonly AuthOptions _o = options.Value;

    public string UserName => _o.UserName;
    public string DisplayName => _o.DisplayName;

    /// <summary>True when both match. The password is compared in fixed time, so timing gives nothing away.</summary>
    public bool Check(string? userName, string? password)
    {
        var nameOk = string.Equals((userName ?? "").Trim(), _o.UserName, StringComparison.OrdinalIgnoreCase);
        var passOk = CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(password ?? "")),
            SHA256.HashData(Encoding.UTF8.GetBytes(_o.Password)));
        return nameOk & passOk;
    }
}
