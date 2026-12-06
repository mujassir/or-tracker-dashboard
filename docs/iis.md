# Running OR Tracker on Windows IIS

## Build the package

On a machine with the .NET 8 SDK and Docker:

```bash
./scripts/publish-iis.sh
```

This writes the site folder to `publish/iis/` and the same thing zipped to `publish/or-tracker-iis.zip`.
The web app is built in a `node:24-alpine` container. To use this machine's Node instead (Angular needs 22.22.3+ or 24.15+), run `WEB_BUILD=local ./scripts/publish-iis.sh`.

The package is framework-dependent for win-x64. It contains no HIS connection and no data.

## Server, once

1. Install the **ASP.NET Core 8 Hosting Bundle**, then run `iisreset`.
2. Create an application pool with **.NET CLR version: No Managed Code**.
3. Create a **site** (not a sub-application: the app calls `/api` from the site root) pointing at the folder you unzip into, using that pool. Add an HTTPS binding.
4. Give the pool identity (`IIS AppPool\<pool name>`) **Modify** rights on the data folder (default `<site folder>\data`; it only holds the sign-in keys).
5. The server must reach the HIS SQL Server.

## Connect to HIS

Create `appsettings.Production.json` in the site folder (it is never in the package, so redeploys keep it):

```json
{
  "ConnectionStrings": {
    "His": "Server=HIS-SQL;Database=HISGENX;User Id=or_tracker_ro;Password=...;TrustServerCertificate=True;ApplicationIntent=ReadOnly"
  },
  "His": { "SetupId": "......", "ProjectId": 15 },
  "Auth": { "UserName": "admin", "Password": "change-me" }
}
```

- Use a **read-only** SQL login. The app only reads HIS (queries with `NOLOCK`, and later calls to read-only HIS procedures and functions). It never writes to HIS.
- `SetupId` and `ProjectId` pick the organisation and the hospital branch; every query is filtered by them.
- **Change the admin password.** `admin` / `123` is the default for local use only.
- After signing in, `/api/health` shows whether HIS is reachable.

## Deploy or update

1. Stop the site (or drop an `app_offline.htm` in the site folder) so the DLLs are not locked.
2. Unzip `or-tracker-iis.zip` into the site folder, over the old files. Keep `data\` and `appsettings.Production.json`.
3. Start the site and open it.

## Logs and troubleshooting

- A 500.30 or 502.5 error on start: set `stdoutLogEnabled="true"` in `web.config`, reload, and read `logs\stdout_*.log`. Turn it off again afterwards.
- "HIS could not be read": check the connection string, that the server reaches the HIS SQL Server, and that the login can read the HIS tables.
