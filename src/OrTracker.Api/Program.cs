using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using OrTracker.Api;
using OrTracker.Api.Api;
using OrTracker.Api.Auth;
using OrTracker.Api.Dashboard;
using OrTracker.Api.Er;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Logging;
using OrTracker.Api.Patients;

var builder = WebApplication.CreateBuilder(args);
// Machine-specific settings, such as the HIS connection string. Never committed (.gitignore).
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

// Log files: one a day in "LogFolder" (default: the "logs" folder next to the app), kept "Logging:File:RetainDays" days.
// On IIS this is the log to collect: the console goes nowhere. Levels follow "Logging:LogLevel".
var fileLog = new FileLogOptions();
builder.Configuration.GetSection("Logging:File").Bind(fileLog);
var logFolder = Path.GetFullPath(builder.Configuration["LogFolder"] ?? fileLog.Folder, builder.Environment.ContentRootPath);
builder.Logging.AddProvider(new FileLoggerProvider(logFolder, fileLog.RetainDays));

// The app has no database of its own: all data is read from HIS. Only the keys that sign the sign-in cookie
// are kept, in a folder ("DataFolder", default ./data), so a restart keeps people signed in.
var dataRoot = Path.GetFullPath(builder.Configuration["DataFolder"] ?? Path.Combine(builder.Environment.ContentRootPath, "data"));
Directory.CreateDirectory(dataRoot);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataRoot, "keys"))).SetApplicationName("OrTracker");

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.Configure<HisOptions>(builder.Configuration.GetSection("His"));
builder.Services.AddSingleton<AdminLogin>();
// HIS users sign in with their own credentials, checked by the VIDA API ("Vida" section); their roles are read from SENTRY.
builder.Services.Configure<VidaOptions>(builder.Configuration.GetSection("Vida"));
builder.Services.AddHttpClient<VidaLogin>().ConfigurePrimaryHttpMessageHandler(sp =>
{
    var handler = new HttpClientHandler();
    if (sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<VidaOptions>>().Value.AllowUntrustedCertificate)
        handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    return handler;
});
builder.Services.AddSingleton<SignInLog>();      // the last sign-in attempts, for the profile
builder.Services.AddScoped<HisUsers>();
builder.Services.AddScoped<UserProfiles>();
builder.Services.AddScoped<IHisRoleSource, SentryRoleSource>(); // a HIS user's roles, for their app role
builder.Services.AddScoped<RoleCheck>();
builder.Services.AddSingleton<HisDb>();
builder.Services.Configure<DashboardOptions>(builder.Configuration.GetSection("Dashboard"));
builder.Services.Configure<JourneyOptions>(builder.Configuration.GetSection("Journey"));
builder.Services.Configure<PatientListOptions>(builder.Configuration.GetSection("Patients"));
builder.Services.AddScoped<DoctorQueries>();
builder.Services.AddScoped<IDashboardQueries, DashboardQueries>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<IJourneyQueries, JourneyQueries>();
builder.Services.AddScoped<JourneyService>();
builder.Services.AddScoped<IPatientListQueries, PatientListQueries>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<PatientListService>();
builder.Services.Configure<OrTracker.Api.Planning.PlanningOptions>(builder.Configuration.GetSection("Planning"));
builder.Services.AddScoped<IPlanningQueries, PlanningQueries>();
builder.Services.AddScoped<OrTracker.Api.Planning.PlanningService>();
builder.Services.Configure<OrTracker.Api.Missed.MissedOptions>(builder.Configuration.GetSection("MissedOpportunities"));
builder.Services.AddScoped<IMissedQueries, MissedQueries>();
builder.Services.AddScoped<OrTracker.Api.Missed.MissedService>();
builder.Services.AddScoped<IOrBookQueries, OrBookQueries>();
builder.Services.AddScoped<OrTracker.Api.OrBook.OrBookService>();
builder.Services.AddScoped<IManagementQueries, ManagementQueries>();
builder.Services.AddScoped<OrTracker.Api.Management.ManagementService>();
builder.Services.Configure<OrTracker.Api.Er.ErOptions>(builder.Configuration.GetSection("Er"));
builder.Services.AddScoped<IErQueries, ErQueries>();
builder.Services.AddScoped<OrTracker.Api.Er.ErService>();
builder.Services.AddScoped<OrTracker.Api.Er.ErKpiService>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

// Sign-in: a cookie that ends after 60 idle minutes or 8 hours after sign-in. The API answers 401/403, never a redirect.
// Two ways in: a VIDA token in "Authorization: Bearer" (HIS users; this API signs them in at VIDA), or the cookie of the backup
// login from settings. A request with a bearer token is judged by the token alone.
builder.Services.AddAuthentication("app")
.AddPolicyScheme("app", "VIDA token or sign-in cookie", o => o.ForwardDefaultSelector = ctx =>
    VidaTokenAuth.HasBearer(ctx.Request) ? VidaTokenAuth.SchemeName : CookieAuthenticationDefaults.AuthenticationScheme)
.AddScheme<AuthenticationSchemeOptions, VidaTokenAuth>(VidaTokenAuth.SchemeName, null)
.AddCookie(o =>
{
    o.Cookie.Name = "ortracker.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromMinutes(60);
    o.SlidingExpiration = true;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    o.Events.OnValidatePrincipal = async ctx =>
    {
        var issued = DateTime.TryParse(ctx.Principal?.FindFirstValue("issued"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
        if (DateTime.UtcNow - issued > TimeSpan.FromHours(8))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
});
builder.Services.AddAuthorization();

var app = builder.Build();
var startLog = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("OrTracker");
startLog.LogInformation("OR Tracker {Version} starting ({Environment}); logs in {LogFolder}",
    typeof(Program).Assembly.GetName().Version, app.Environment.EnvironmentName, logFolder);
{
    // How HIS users' VIDA tokens are checked: said once at start, loudly when it is not safe.
    var vidaToken = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<VidaOptions>>().Value.Token;
    if (vidaToken.Mode == "expiry only")
        startLog.LogWarning("SECURITY: VIDA tokens are accepted by their expiry alone (Vida:Token:AcceptUnsignedTokens): their signature is NOT checked, so a made-up token is accepted. Set Vida:Token:SigningKey or Vida:Token:ValidateUrl and turn this off.");
    else if (vidaToken.Mode == "off")
        startLog.LogWarning("VIDA tokens are refused: no Vida:Token:SigningKey or Vida:Token:ValidateUrl is set. Only the settings login works.");
    else
        startLog.LogInformation("VIDA tokens are checked by {Mode}", vidaToken.Mode);
}
app.LogHisCheckOnStart(startLog);
OrTracker.Api.Caching.SharedBuild.Log = startLog;
AppDomain.CurrentDomain.UnhandledException += (_, e) => startLog.LogCritical(e.ExceptionObject as Exception, "Unhandled exception; the app is stopping");
TaskScheduler.UnobservedTaskException += (_, e) => { startLog.LogError(e.Exception, "Unobserved task exception"); e.SetObserved(); };

// The page (index.html) is checked with the server on every load, so a new version is used as soon as it is deployed; the scripts and
// styles it names carry a hash in their file name, so they can be kept.
var pageFiles = new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            c.Context.Response.Headers.CacheControl = "no-cache";
    },
};
app.UseDefaultFiles();
app.UseStaticFiles(pageFiles);
app.UseAuthentication();
app.UseErrorHandling(); // after sign-in, so every log line of a request carries its user
app.UseDoctorScope();   // a doctor's requests: their own doctor only
app.UseAuthorization();
app.MapApi();
app.MapEr();
app.MapClientErrors();
app.MapFallback("/api/{**rest}", () => Results.NotFound(new { error = new { code = "NOT_FOUND", message = "No such API route." } }));
app.MapFallbackToFile("index.html", pageFiles);

app.Run();

public partial class Program;
