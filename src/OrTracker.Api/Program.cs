using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using OrTracker.Api;
using OrTracker.Api.Api;
using OrTracker.Api.Auth;
using OrTracker.Api.Dashboard;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Patients;

var builder = WebApplication.CreateBuilder(args);
// Machine-specific settings, such as the HIS connection string. Never committed (.gitignore).
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

// The app has no database of its own: all data is read from HIS. Only the keys that sign the sign-in cookie
// are kept, in a folder ("DataFolder", default ./data), so a restart keeps people signed in.
var dataRoot = Path.GetFullPath(builder.Configuration["DataFolder"] ?? Path.Combine(builder.Environment.ContentRootPath, "data"));
Directory.CreateDirectory(dataRoot);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataRoot, "keys"))).SetApplicationName("OrTracker");

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.Configure<HisOptions>(builder.Configuration.GetSection("His"));
builder.Services.AddSingleton<AdminLogin>();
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
builder.Services.AddScoped<PatientListService>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

// Sign-in: a cookie that ends after 60 idle minutes or 8 hours after sign-in. The API answers 401/403, never a redirect.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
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

// Errors the user can act on come back as { error: { code, message } }, with their status.
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (AppError e) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = e.Status;
        await ctx.Response.WriteAsJsonAsync(new { error = new { code = e.Code, message = e.Message } });
    }
    catch (BadHttpRequestException e) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = e.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new { error = new { code = "INVALID", message = "The request could not be read." } });
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapApi();
app.MapFallback("/api/{**rest}", () => Results.NotFound(new { error = new { code = "NOT_FOUND", message = "No such API route." } }));
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
