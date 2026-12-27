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
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ── Sign-in ──
        var auth = api.MapGroup("/auth");
        auth.MapSignIn(); // sign-in, sign-out, profile (Auth/SignInEndpoints.cs)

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
        // Search (doctor, specialty or clinic), sort and paging are done in SQL: page 1, 10 a page, most surgical requests first by default.
        app_.MapGet("/doctors", async (string? from, string? to, string? q, string? sort, bool? desc, int? page, int? pageSize,
            DoctorQueries doctors, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var sunday = today.AddDays(-(int)today.DayOfWeek);
            var f = ParseDate(from, "from") ?? sunday;
            var t = ParseDate(to, "to") ?? (from is null ? sunday.AddDays(6) : f.AddDays(6));
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var key = sort ?? "admissionRequests";
            if (!DoctorQueries.SortColumns.ContainsKey(key)) throw AppError.Invalid("Unknown sort column.");
            var size = pageSize ?? 10;
            if (size is < 1 or > 100) throw AppError.Invalid("The page size must be between 1 and 100.");
            var p = Math.Max(1, page ?? 1);
            var term = q?.Trim();
            if (term is { Length: > 100 }) throw AppError.Invalid("The search is too long.");
            var result = await doctors.ListAsync(f, t, term, key, desc ?? true, p, size, ct);
            if (result.Doctors.Count == 0 && p > 1) // past the last page (the list shrank): the first page instead
                result = await doctors.ListAsync(f, t, term, key, desc ?? true, p = 1, size, ct);
            return new
            {
                From = f.ToString("yyyy-MM-dd"), To = t.ToString("yyyy-MM-dd"),
                Doctors = result.Doctors, result.Total, Page = p, PageSize = size,
            };
        });

        // The dashboard of one doctor (issue #1). The admin names the doctor ("view as doctor"); every view is logged, as it shows patient data.
        // Default period: the last 7 days, today included. The period covers surgeries, cancellations, OR time and the lab results to review; the rest is as of now.
        // The page asks for the header first and each section on its own request, so a slow HIS query holds up only its own section.
        static async Task<(DoctorInfo Doctor, DateOnly From, DateOnly To)> DashboardArgs(int? doctorId, string? from, string? to,
            IDashboardQueries his, CancellationToken ct)
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            var today = DateOnly.FromDateTime(DateTime.Today);
            var t = ParseDate(to, "to") ?? today;
            var f = ParseDate(from, "from") ?? t.AddDays(-6);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var doctor = await his.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            return (doctor, f, t);
        }

        app_.MapGet("/dashboard", async (int? doctorId, string? from, string? to, ClaimsPrincipal user, IDashboardQueries his,
            DashboardService dashboard, ILoggerFactory logs, CancellationToken ct) =>
        {
            var (doctor, f, t) = await DashboardArgs(doctorId, from, to, his, ct);
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT dashboard viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), period {From} to {To}",
                user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, f, t);
            return new
            {
                Doctor = new OrTracker.Api.Dashboard.DoctorRef(doctor.DoctorId, doctor.DoctorName), From = f.ToString("yyyy-MM-dd"), To = t.ToString("yyyy-MM-dd"),
                GeneratedAt = DateTime.Now, dashboard.Settings,
            };
        });
        app_.MapGet("/dashboard/attention", async (int? doctorId, string? from, string? to, IDashboardQueries his, DashboardService dashboard, CancellationToken ct) =>
        {
            var (doctor, f, t) = await DashboardArgs(doctorId, from, to, his, ct);
            return await dashboard.AttentionAsync(doctor, f, t, DateTime.Now, ct);
        });
        app_.MapGet("/dashboard/recovery", async (int? doctorId, IDashboardQueries his, DashboardService dashboard, CancellationToken ct) =>
            await dashboard.RecoveryAsync((await DashboardArgs(doctorId, null, null, his, ct)).Doctor, DateTime.Now, ct));
        app_.MapGet("/dashboard/surgeries", async (int? doctorId, string? from, string? to, IDashboardQueries his, DashboardService dashboard, CancellationToken ct) =>
        {
            var (doctor, f, t) = await DashboardArgs(doctorId, from, to, his, ct);
            return await dashboard.SurgeryCardsAsync(doctor, f, t, ct);
        });
        app_.MapGet("/dashboard/disruptions", async (int? doctorId, string? from, string? to, IDashboardQueries his, DashboardService dashboard, CancellationToken ct) =>
        {
            var (doctor, f, t) = await DashboardArgs(doctorId, from, to, his, ct);
            return await dashboard.DisruptionsAsync(doctor, f, t, ct);
        });
        app_.MapGet("/dashboard/or-time", async (int? doctorId, string? from, string? to, IDashboardQueries his, DashboardService dashboard, CancellationToken ct) =>
        {
            var (doctor, f, t) = await DashboardArgs(doctorId, from, to, his, ct);
            return await dashboard.OrTimeAsync(doctor, f, t, ct);
        });

        // Patient list with stage strip (issue #3). Admin names the doctor; every view is logged.
        app_.MapGet("/patients", async (int? doctorId, string? from, string? to, string? tab, string? stage, string? theatre,
            bool? emergency, bool? openFirst, string? phase, string? milestone, string? claim, string? part, string? q, int? page, int? pageSize, bool? prefetch, bool? quick, bool? counts, ClaimsPrincipal user, IDashboardQueries doctors, PatientListService patients,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            // Search: an MRN, admission request number or admission number, digits only (looked up in HIS).
            int? number = null;
            if (!string.IsNullOrWhiteSpace(q))
            {
                if (!int.TryParse(q.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                    throw AppError.Invalid("Search by MRN, admission request number or admission number (digits only).");
                number = n;
            }
            var size = pageSize ?? 10;
            // 0: the dashboard's tiles only, with openFirst, or its plain counts (counts=true); no rows.
            if (size is < 0 or > 100 || (size == 0 && openFirst != true && counts != true)) throw AppError.Invalid("Pick a page size from 1 to 100.");
            var pageNo = Math.Max(1, page ?? 1);
            var today = DateOnly.FromDateTime(DateTime.Today);
            var t = ParseDate(to, "to") ?? today;
            var f = ParseDate(from, "from") ?? t.AddDays(-6);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            var which = string.IsNullOrWhiteSpace(tab) ? "all" : tab.Trim();
            // prefetch: the app loading the dashboard in the background, before anyone opens it (logged apart, not as a view).
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT patients {Action}: user {User} viewing as doctor {DoctorId} ({DoctorName}), tab {Tab}, period {From} to {To}",
                prefetch == true ? "prefetched" : "viewed", user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, which, f, t);
            if (phase is { Length: > 20 }) throw AppError.Invalid("Unknown phase.");
            if (!string.IsNullOrWhiteSpace(milestone) && milestone.Trim() != "planned" && !PatientListService.MilestoneSteps.ContainsKey(milestone.Trim()))
                throw AppError.Invalid("Unknown milestone.");
            if (claim is { Length: > 20 }) throw AppError.Invalid("Unknown claim state.");
            if (part is { Length: > 40 }) throw AppError.Invalid("Unknown tile part.");
            return await patients.BuildAsync(doctor, f, t, which, stage, theatre, emergency, number, pageNo, size, ct, openFirst == true, phase, milestone, claim, part,
                quick == true, counts == true);
        });

        // Detailed journey of one OR reservation (issue #4), or of a surgery request with no reservation (admissionRequestNo: a missed
        // opportunity that stopped before the OR). It must be one of the doctor's patients; every view is logged.
        app_.MapGet("/journey", async (int? doctorId, int? reservationId, int? admissionRequestNo, ClaimsPrincipal user, IDashboardQueries doctors,
            JourneyService journey, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            if (reservationId is null or <= 0 && admissionRequestNo is null or <= 0)
                throw AppError.Invalid("Pick an OR reservation (OTReservationID) or a surgery request (AdmissionRequestNo).");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT journey viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), reservation {ReservationId}, request {AdmissionRequestNo}",
                user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, reservationId, admissionRequestNo);
            return reservationId is > 0
                ? await journey.BuildAsync(doctorId.Value, reservationId.Value, ct)
                : await journey.BuildForRequestAsync(doctorId.Value, admissionRequestNo!.Value, ct);
        });

        // Surgery planning board: the doctor's open surgery requests, from the insurer's approval to ready for surgery. As of now.
        app_.MapGet("/planning", async (int? doctorId, ClaimsPrincipal user, IDashboardQueries doctors, OrTracker.Api.Planning.PlanningService planning,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT planning viewed: user {User} viewing as doctor {DoctorId} ({DoctorName})", user.Identity?.Name, doctor.DoctorId, doctor.DoctorName);
            return await planning.BuildAsync(doctor, ct);
        });

        // Missed opportunities: the doctor's surgery requests that never led to surgery, where each stopped, and the contacts with the
        // patient. Requests made in the last `days` days (default MissedOpportunities:LookbackDays) and old enough to count. As of now.
        // Missed opportunities of every doctor, in counts (as each doctor's own page counts them). Every view is logged.
        app_.MapGet("/missed/doctors", async (int? days, bool? prefetch, ClaimsPrincipal user, OrTracker.Api.Missed.MissedService missed, ILoggerFactory logs,
            CancellationToken ct) =>
        {
            if (days is not null and not 7 and (< 30 or > 730)) throw AppError.Invalid("Look back 7 days, or between 30 and 730 days.");
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT missed opportunities by doctor {Action}: user {User}, {Days} days",
                prefetch is true ? "prefetched" : "viewed", user.Identity?.Name, days);
            return await missed.ByDoctorAsync(days, ct);
        });

        // OR book: every operating room and its reservations in a period (default: this week, Sunday to Saturday), for the
        // read-only calendar. Admin/Director: every booking. With doctorId (a doctor's page): that doctor's bookings only, by the
        // rule of every doctor screen (MyPatients). Every view is logged, as it shows patient names.
        app_.MapGet("/or-book", async (string? from, string? to, int? doctorId, ClaimsPrincipal user, IDashboardQueries doctors,
            OrTracker.Api.OrBook.OrBookService book, ILoggerFactory logs, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var sunday = today.AddDays(-(int)today.DayOfWeek);
            var f = ParseDate(from, "from") ?? sunday;
            var t = ParseDate(to, "to") ?? f.AddDays(6);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber >= OrTracker.Api.OrBook.OrBookService.MaxDays)
                throw AppError.Invalid($"Pick a period of {OrTracker.Api.OrBook.OrBookService.MaxDays} days at most.");
            if (doctorId is <= 0) throw AppError.Invalid("Pick a doctor first.");
            var doctor = doctorId is { } id ? await doctors.FindDoctorAsync(id, ct) ?? throw AppError.NotFound("No such doctor in HIS.") : null;
            var audit = logs.CreateLogger("OrTracker.Audit");
            if (doctor is null)
                audit.LogInformation("AUDIT OR book viewed: user {User}, period {From} to {To}", user.Identity?.Name, f, t);
            else
                audit.LogInformation("AUDIT OR book viewed: user {User} viewing as doctor {DoctorId} ({DoctorName}), period {From} to {To}",
                    user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, f, t);
            return await book.BuildAsync(f, t, DateTime.Now, ct, doctor);
        });

        // Management: the hospital's OR performance in totals (no patients), for admins: a doctor is refused by DoctorScope.
        // Default period: the last 30 days, today included. Every view is logged.
        app_.MapGet("/management", async (string? from, string? to, int? theatre, int? specialty, string? priority, string? reason, string? step, int? weekday,
            string? payer, string? procedure, string? surgeon, string? anaesthesia, string? asa, string? insurer, string? hour, string? age, string? gender,
            ClaimsPrincipal user, OrTracker.Api.Management.ManagementService management, ILoggerFactory logs, CancellationToken ct) =>
        {
            var t = ParseDate(to, "to") ?? DateOnly.FromDateTime(DateTime.Today);
            var f = ParseDate(from, "from") ?? t.AddDays(-29);
            if (f > t) throw AppError.Invalid("The start date must not be after the end date.");
            if (t.DayNumber - f.DayNumber > 366) throw AppError.Invalid("Pick a period of one year at most.");
            bool? emergency = priority switch
            {
                null or "" => null, "emergency" => true, "planned" => false,
                _ => throw AppError.Invalid("The priority must be planned or emergency."),
            };
            if (weekday is < 0 or > 6) throw AppError.Invalid("The weekday must be 0 (Sunday) to 6 (Saturday).");
            if (reason is { Length: > 40 }) throw AppError.Invalid("Unknown cancellation reason.");
            var mix = new[] { ("payer", payer), ("procedure", procedure), ("surgeon", surgeon), ("anaesthesia", anaesthesia), ("asa", asa),
                    ("insurer", insurer), ("hour", hour), ("age", age), ("gender", gender) }
                .Where(m => !string.IsNullOrWhiteSpace(m.Item2)).ToDictionary(m => m.Item1, m => m.Item2!.Trim());
            if (mix.Values.Any(v => v.Length > 40)) throw AppError.Invalid("Unknown selection.");
            var filter = new OrTracker.Api.Management.ManagementFilter(theatre, specialty, emergency, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), ParseDate(step, "step"), weekday, mix);
            logs.CreateLogger("OrTracker.Audit").LogInformation("AUDIT management viewed: user {User}, period {From} to {To}", user.Identity?.Name, f, t);
            return await management.BuildAsync(f, t, filter, ct);
        });

        app_.MapGet("/missed", async (int? doctorId, int? days, bool? prefetch, ClaimsPrincipal user, IDashboardQueries doctors,
            OrTracker.Api.Missed.MissedService missed, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (doctorId is null or <= 0) throw AppError.Invalid("Pick a doctor first.");
            if (days is not null and not 7 and (< 30 or > 730)) throw AppError.Invalid("Look back 7 days, or between 30 and 730 days.");
            var doctor = await doctors.FindDoctorAsync(doctorId.Value, ct) ?? throw AppError.NotFound("No such doctor in HIS.");
            logs.CreateLogger("OrTracker.Audit").LogInformation(
                "AUDIT missed opportunities {Action}: user {User} viewing as doctor {DoctorId} ({DoctorName}), {Days} days",
                prefetch == true ? "prefetched" : "viewed", user.Identity?.Name, doctor.DoctorId, doctor.DoctorName, days);
            return await missed.BuildAsync(doctor, days, ct);
        });
    }

    private static DateOnly? ParseDate(string? s, string name) =>
        string.IsNullOrWhiteSpace(s) ? null
        : DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
        : throw AppError.Invalid($"'{name}' must be a date (yyyy-mm-dd).");
}
