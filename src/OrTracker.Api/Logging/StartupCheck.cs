using Microsoft.Extensions.Options;
using OrTracker.Api.Auth;
using OrTracker.Api.His;

namespace OrTracker.Api.Logging;

/// <summary>Said once in the log after the app starts: where the HIS connection lands and what is missing, so a bad setup shows before a user meets it. Holds up nothing.</summary>
public static class StartupCheck
{
    public static void LogHisCheckOnStart(this WebApplication app, ILogger log) => app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
    {
        try
        {
            var c = await app.Services.GetRequiredService<HisDb>().CheckAsync(app.Lifetime.ApplicationStopping);
            if (c.Reachable && c.MissingPermissions.Count == 0)
                log.LogInformation("HIS check: connected to {HisServer}/{HisDatabase} as {HisLogin}; every table and function the app reads is there", c.Server, c.Database, c.Login);
            else
                log.LogError("HIS check failed: {HisError} Server {HisServer}, database {HisDatabase}, login {HisLogin}. Missing: {MissingPermissions}",
                    c.Error, c.Server ?? "-", c.Database ?? "-", c.Login ?? "-", c.MissingPermissions.Count == 0 ? "-" : string.Join("; ", c.MissingPermissions));
            if (app.Services.GetRequiredService<IOptions<VidaOptions>>().Value.ErDoctorRoles.Count() == 0)
                log.LogWarning("Vida:ErDoctorRoles is empty: no ER doctor can sign in, only admins see the ER pages");
        }
        catch (Exception e) when (app.Lifetime.ApplicationStopping.IsCancellationRequested) { _ = e; }
        catch (Exception e) { log.LogError(e, "HIS check could not be run"); }
    }));
}
