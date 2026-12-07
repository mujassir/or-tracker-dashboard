using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using OrTracker.Api.Auth;
using OrTracker.Api.Dashboard;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Patients;

namespace OrTracker.Api.Api;

public static class Endpoints
{
    public sealed record LoginBody(string? UserName, string? Password);
    public sealed record Me(string UserName, string DisplayName, string Role);

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ── Sign-in ──
        var auth = api.MapGroup("/auth");
        auth.MapGet("/status", (HttpContext http) => new { User = http.User.Identity?.IsAuthenticated == true ? MeOf(http.User) : null });
        auth.MapPost("/login", async (LoginBody body, HttpContext http, AdminLogin admin) =>
        {
            if (!admin.Check(body.UserName, body.Password)) throw AppError.Unauthorized("User name or password is incorrect.");
            var id = new ClaimsIdentity([
                new Claim(ClaimTypes.Name, admin.UserName),
                new Claim("display", admin.DisplayName),
                new Claim(ClaimTypes.Role, AdminLogin.Role),
                new Claim("issued", DateTime.UtcNow.ToString("O")),
            ], CookieAuthenticationDefaults.AuthenticationScheme);
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(id));
            return new Me(admin.UserName, admin.DisplayName, AdminLogin.Role);
        });
        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });
        auth.MapGet("/me", (ClaimsPrincipal user) => MeOf(user)).RequireAuthorization();

        // ── Everything else needs the sign-in ──
        var app_ = api.MapGroup("").RequireAuthorization();

        app_.MapGet("/health", async (HisDb his, CancellationToken ct) =>
        {
            var c = await his.CheckAsync(ct);
            return new
            {
                App = "OR Tracker",
                Version = typeof(Endpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev",
                His = new
                {
                    Configured = his.IsConfigured, c.Reachable, c.Error, his.SetupId, his.ProjectId,
                    // Where the connection lands: the database must be the HIS one (HisTablesFound), with SENTRY on the same server.
                    ConnectedServer = c.Server, ConnectedDatabase = c.Database, ConnectedLogin = c.Login, c.HisTablesFound, c.SentryFound,
                    c.MissingPermissions, // grants the login lacks (SELECT on a table, EXECUTE on a function)
                },
            };
        });

        // Doctors with admission request counts for a period (default: the current week, Sunday to Saturday).
        app_.MapGet("/doctors", async (string? from, string? to, DoctorQueries doctors, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var sunday = today.AddDays(-(int)today.DayOfWeek);
            var f = ParseDate(from, "from") ?? sunday;
            var t = ParseDate(to, "to") ?? (from is null ? sunday.AddDays(6) : f.AddDays(6));
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var rows = await doctors.ListAsync(f, t, ct);
            return new { From = f.ToString("yyyy-MM-dd"), To = t.ToString("yyyy-MM-dd"), Doctors = rows };
        });

        // The dashboard of one doctor (issue #1). The admin names the doctor ("view as doctor"); every view is logged, as it shows patient data.
        // Default period: the last 7 days, today included. The period covers surgeries, cancellations and OR time; the rest is as of now.
        app_.MapGet("/dashboard", async (int? doctorId, string? from, string? to, ClaimsPrincipal user, IDashboardQueries his, DashboardService dashboard,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            var today = DateOnly.FromDateTime(DateTime.Today);
            var t = ParseDate(to, "to") ?? today;
            var f = ParseDate(from, "from") ?? t.AddDays(-6);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var doctor = await his.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT dashboard viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), period {From} to {To}",
                user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, f, t);
            return await dashboard.BuildAsync(doctor, f, t, ct);
        });

        // Patient list with stage strip (issue #3). Admin names the doctor; every view is logged.
        app_.MapGet("/patients", async (int? doctorId, string? from, string? to, string? tab, string? stage, string? theatre,
            bool? emergency, string? q, ClaimsPrincipal user, IDashboardQueries doctors, PatientListService patients,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            var today = DateOnly.FromDateTime(DateTime.Today);
            var t = ParseDate(to, "to") ?? today;
            var f = ParseDate(from, "from") ?? t.AddDays(-6);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            var which = string.IsNullOrWhiteSpace(tab) ? "all" : tab.Trim();
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT patients viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), tab {Tab}, period {From} to {To}",
                user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, which, f, t);
            return await patients.BuildAsync(doctor, f, t, which, stage, theatre, emergency, q, ct);
        });

        // Detailed journey of one OR reservation (issue #4). The reservation must be one of the doctor's patients; every view is logged.
        app_.MapGet("/journey", async (int? doctorId, int? reservationId, ClaimsPrincipal user, IDashboardQueries doctors,
            JourneyService journey, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            if (reservationId is null or <= 0) throw AppError.Invalid("Pick an OR reservation (OTReservationID).");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT journey viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), reservation {ReservationId}",
                user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, reservationId);
            return await journey.BuildAsync(doctorId.Value, reservationId.Value, ct);
        });
    }

    private static Me MeOf(ClaimsPrincipal u) =>
        new(u.Identity!.Name!, u.FindFirstValue("display") ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "");

    private static DateOnly? ParseDate(string? s, string name) =>
        string.IsNullOrWhiteSpace(s) ? null
        : DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
        : throw AppError.Invalid($"'{name}' must be a date (yyyy-mm-dd).");
}
