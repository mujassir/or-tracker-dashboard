using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.Primitives;

namespace OrTracker.Api.Auth;

/// <summary>
/// A doctor sees the doctor pages with their own data only: what an admin sees after picking that doctor on the Doctors page.
/// Every API request of a doctor is pinned to their HIS doctor (the "doctorId" claim): a missing doctorId is filled in, another
/// doctor's is refused (403), and the Admin/Director APIs (the doctors list, Missed summary, every doctor's OR Book) are refused.
/// Admins are not touched.
/// </summary>
public static class DoctorScope
{
    public const string DoctorClaim = "doctorId";

    /// <summary>The API paths a doctor may use (under /api). Anything else (the doctors list, the Missed summary, health) is admin only.</summary>
    private static readonly string[] DoctorPaths = ["/dashboard", "/patients", "/journey", "/planning", "/or-book", "/missed"];

    public static int? DoctorOf(ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(DoctorClaim), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static bool IsDoctor(ClaimsPrincipal user) => user.IsInRole(AppRoles.Doctor) && !user.IsInRole(AppRoles.Admin);

    public static IApplicationBuilder UseDoctorScope(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        var path = http.Request.Path;
        if (http.User.Identity?.IsAuthenticated == true && IsDoctor(http.User)
            && path.StartsWithSegments("/api", out var rest) && !rest.StartsWithSegments("/auth"))
        {
            var own = DoctorOf(http.User) ?? throw AppError.Forbidden("Your sign-in is not linked to a HIS doctor.");
            if (!DoctorPaths.Any(p => p == "/missed"
                    ? rest.Equals(p, StringComparison.OrdinalIgnoreCase) // not /missed/doctors, the summary of every doctor
                    : rest.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
                throw AppError.Forbidden("This page is for admins and directors.");

            var q = http.Request.Query;
            var asked = q["doctorId"].ToString();
            if (asked.Length > 0 && asked != own.ToString(CultureInfo.InvariantCulture))
            {
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("OrTracker.Audit")
                    .LogWarning("AUDIT refused: doctor user {User} (doctor {Own}) asked for doctor {Asked} at {Path}", http.User.Identity.Name, own, asked, path);
                throw AppError.Forbidden("You can only see your own data.");
            }
            if (asked.Length == 0)
            {
                var values = q.ToDictionary(k => k.Key, k => k.Value);
                values["doctorId"] = new StringValues(own.ToString(CultureInfo.InvariantCulture));
                http.Request.QueryString = QueryString.Create(values);
            }
        }
        await next();
    });
}
