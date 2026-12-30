using System.Globalization;
using System.Security.Claims;
using OrTracker.Api.Auth;

namespace OrTracker.Api.Er;

/// <summary>
/// The ER module's API, apart from the OR's. DoctorScope lets an ER doctor use the board and the journey, with their own doctorId pinned;
/// the KPIs are for admins. Every view is logged.
/// </summary>
public static class ErEndpoints
{
    public static void MapEr(this WebApplication app)
    {
        var er = app.MapGroup("/api/er").RequireAuthorization();

        // Without doctorId: the whole department (an admin; a doctor always has theirs). With it: that doctor's patients.
        er.MapGet("/board", async (int? doctorId, bool? refresh, ClaimsPrincipal user, ErService service, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is <= 0) throw AppError.Invalid("Pick a doctor first.");
            // refresh: the open page asking again by itself, logged apart from someone opening it.
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT ER board {Action}: user {User}, doctor {DoctorId}",
                refresh == true ? "refreshed" : "viewed", user.Identity?.Name, doctorId?.ToString(CultureInfo.InvariantCulture) ?? "all");
            return await service.BoardAsync(doctorId, AppRoles.ModulesOf(user).Contains(AppRoles.Or), ct);
        });

        // The patients who arrived in the period, finished visits too: one doctor's, or without doctorId the department's (an admin; a doctor always has theirs),
        // which visitDoctorId narrows to the doctor on the visit (0: visits with none). Default: the last 7 days.
        er.MapGet("/patients", async (int? doctorId, int? visitDoctorId, string? from, string? to, string? step, int? level, int? page, bool? refresh, ClaimsPrincipal user, ErService service, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is <= 0 || visitDoctorId is < 0) throw AppError.Invalid("Pick a doctor first.");
            if (level is < 1 or > 5) throw AppError.Invalid("The triage level is 1 to 5.");
            var (f, t) = Range(from, to, 7);
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT ER patients {Action}: user {User}, doctor {DoctorId}, period {From} to {To}",
                refresh == true ? "refreshed" : "viewed", user.Identity?.Name, (doctorId ?? visitDoctorId)?.ToString(CultureInfo.InvariantCulture) ?? "all", f, t);
            var (at, orPages) = (string.IsNullOrEmpty(step) ? "arrived" : step, AppRoles.ModulesOf(user).Contains(AppRoles.Or));
            return doctorId is { } own ? await service.PatientsAsync(own, f, t, at, level, page ?? 1, orPages, ct)
                : await service.DepartmentPatientsAsync(f, t, at, level, visitDoctorId, page ?? 1, orPages, ct);
        });

        er.MapGet("/journey", async (int? assessmentNo, int? doctorId, ClaimsPrincipal user, ErService service, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (assessmentNo is null or <= 0) throw AppError.Invalid("Pick an ER visit.");
            if (doctorId is <= 0) throw AppError.Invalid("Pick a doctor first.");
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT ER journey viewed: user {User}, doctor {DoctorId}, ER visit {AssessmentNo}",
                user.Identity?.Name, doctorId?.ToString(CultureInfo.InvariantCulture) ?? "all", assessmentNo);
            return await service.JourneyAsync(assessmentNo.Value, doctorId, AppRoles.ModulesOf(user).Contains(AppRoles.Or), ct);
        });

        // Every ER doctor in figures (admins: not one of DoctorScope's ER paths). Default: arrivals of the last 7 days, as the header's period.
        er.MapGet("/doctors", async (string? from, string? to, ClaimsPrincipal user, ErKpiService kpis, ILoggerFactory logs, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, 7);
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT ER doctors viewed: user {User}, period {From} to {To}", user.Identity?.Name, f, t);
            return await kpis.DoctorsAsync(f, t, ct);
        });

        // Default: arrivals of the last 30 days, today included.
        er.MapGet("/kpi", async (string? from, string? to, int? level, int? clinic, ClaimsPrincipal user, ErKpiService kpis, ILoggerFactory logs, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, 30);
            if (level is < 1 or > 5) throw AppError.Invalid("The triage level is 1 to 5.");
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT ER KPIs viewed: user {User}, period {From} to {To}", user.Identity?.Name, f, t);
            return await kpis.BuildAsync(f, t, new(level, clinic), ct);
        });
    }

    private static (DateOnly From, DateOnly To) Range(string? from, string? to, int days)
    {
        var t = Day(to, "to") ?? DateOnly.FromDateTime(DateTime.Today);
        var f = Day(from, "from") ?? t.AddDays(1 - days);
        if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
        if (t.DayNumber - f.DayNumber >= ErKpiService.MaxDays) throw AppError.Invalid($"Pick a period of {ErKpiService.MaxDays} days at most.");
        return (f, t);
    }

    private static DateOnly? Day(string? s, string name) =>
        string.IsNullOrWhiteSpace(s) ? null
        : DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
        : throw AppError.Invalid($"'{name}' must be a date like 2026-07-13.");
}
