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
4. Give the pool identity (`IIS AppPool\<pool name>`) **Modify** rights on the data folder (default `<site folder>\data`; it only holds the sign-in keys) and on the logs folder (default `<site folder>\logs`).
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

- The login needs SELECT on the HIS tables and EXECUTE on the HIS functions the app reads. After signing in, `/api/health` lists
  any it lacks under `missingPermissions`.
- Use a **read-only** SQL login. The app only reads HIS (queries with `NOLOCK`, and later calls to read-only HIS procedures and functions). It never writes to HIS.
- `SetupId` and `ProjectId` pick the organisation and the hospital branch; every query is filtered by them.
- Procedure lists show **surgical procedures only**. By default a procedure is surgical when its category description
  (`HIS_ProcedureCategory`) has "surg" or "operat" in it. If the hospital names its categories otherwise, list the surgical
  `HIS_Procedure.CategoryID` codes instead: `"His": { ..., "SurgicalProcedureCategories": [ "07" ] }`.
  A reservation with no surgical procedure by this rule shows all of its procedures.
- **Change the admin password.** `admin` / `123` is the default for local use only.
- After signing in, `/api/health` shows whether HIS is reachable, and which server, database and login the app is connected with.

## Sign-in with HIS users (VIDA)

HIS users sign in with their own HIS user name and password, which the app sends to the VIDA authentication API (`Vida` section).
The settings login (`Auth`) is checked first and stays as a backup. For now every HIS user who signs in is an **admin**.

```json
"Vida": {
  "ServerUrl": "http://10.201.205.60:8060/api",
  "LoginPath": "accounts/authenticate",
  "UserNameField": "userId", "UserNameAsNumber": true, "PasswordField": "password",
  "SetupIdField": "facilityGroupId", "ProjectIdField": "facilityId",
  "ExtraFields": { },
  "AdminRoles": [ ], "DoctorRoles": [ ]
}
```

The login request is `{"userId": 2804, "password": "…", "facilityGroupId": "010266", "facilityId": 15}`: the user is the HIS
MemberID (sent as a number), the hospital comes from `His:SetupId` and `His:ProjectId`. VIDA answers `success`, an `access_token`
(a JWT whose claims hold the user's id, name, email, employee and doctor ids), `refresh_token` and `expiry_date`. The app reads
the token's claims for the profile and log (as `jwt.*`) and the MemberID from its `id`; it never keeps or logs the tokens.

- An empty `SetupIdField` / `ProjectIdField` leaves that one out.
- `LoginPath`, the field names and `ExtraFields` (more fields sent with every login, as strings) follow the VIDA API's
  login request; change them here if VIDA expects another shape. VIDA refuses with a non-2xx status or an answer flag such as
  `"isSuccess": false`. Each attempt logs the HTTP status and the answer's field names (never values or the password).
- The server must trust VIDA's HTTPS certificate. `AllowUntrustedCertificate: true` skips the check: for testing only.
- Roles are read from SENTRY (`SEC_MemberRoleRelation`, `SEC_ProjectMemberRole`, `SEC_Role`), so the SQL login needs SELECT on
  them (listed in `/api/health` under `missingPermissions` until granted).
- **One-time code (OTP).** When VIDA's login answer has a flag such as `isOtpRequired: true` (`Vida:Otp:RequiredFlags`, any depth),
  the sign-in page asks for the code. The app sends it to `Vida:Otp:VerifyPath` (`Mode: "verify"`) with the user name, the hospital,
  `Vida:Otp:OtpField` and the first answer's reference fields (`Vida:Otp:CarryFields`, such as `otpToken`; kept on the server, never
  in the browser). With `Mode: "resubmit"` the login is posted again with the password and the code instead. A code expires after
  `ExpiryMinutes` (5) and allows `MaxAttempts` (5) tries; "Send a new code" repeats the first step. Values added to `RequiredFlags`
  or `CarryFields` in settings are added to the built-in names.
- **Logs.** Every VIDA call logs the URL, what was sent (the password and code only as their length, tokens hidden), the HTTP
  status, time, VIDA's message and answer; failures log the cause (DNS, refused connection, TLS certificate, time-out). Every
  attempt also logs an `AUDIT sign-in <outcome>` line. `Vida:LogAnswerValues` (on) logs a successful answer's values (the user's
  details), not just its field names: turn it off once sign-in works.
- **Profile → Diagnostics** (click your name at the bottom of the menu): the last sign-in's VIDA call, how the SENTRY member was
  found, the HIS connection and missing grants, the VIDA settings, SENTRY read times and visible columns, the last 100 sign-in
  attempts on the server (with outcome and VIDA's message or error), and **Check VIDA connection** (DNS, certificate, HTTP from
  the server). **Copy diagnostics** copies it all as JSON. When VIDA is down, sign in with the settings login to see it.
- `AdminRoles` / `DoctorRoles`: SENTRY role ids or names (or roles in VIDA's answer). The **Profile** page (click your name at the
  bottom of the menu) shows the user's VIDA answer, SENTRY record, roles, and which list they match. Not enforced yet.

## Deploy or update

1. Stop the site (or drop an `app_offline.htm` in the site folder) so the DLLs are not locked.
2. Unzip `or-tracker-iis.zip` into the site folder, over the old files. Keep `data\`, `logs\` and `appsettings.Production.json`.
3. Start the site and open it.

## Logs and troubleshooting

The app writes one log file a day, `logs\ortracker-yyyy-MM-dd.log` in the site folder, and deletes files older than 30 days.
Each line has the time, level, source, the request's reference, method, path and signed-in user, then the message and, for errors, the full exception:

```
2026-12-07 10:42:13.512 ERROR OrTracker.Errors Ref=3FA2C91B Method=GET Path=/api/journey/12345 User=admin | Unhandled error
System.InvalidOperationException: ...
```

- **Every error the user sees for a server fault carries a reference** ("... reference 3FA2C91B"). Search the log for it: `findstr 3FA2C91B logs\ortracker-*.log`.
- HIS errors name the query that failed, the SQL error number and the ids it was called with (no patient names).
- **To collect the logs**, zip the `logs` folder (or the days in question) and send it. The files can be copied while the site runs.
- To keep them elsewhere, set `LogFolder` (in `web.config` or `appsettings.Production.json`); the pool identity needs Modify rights on it. `Logging:File:RetainDays` changes how long files are kept, `Logging:LogLevel` how much is written.
- If the logs folder is not writable the app still runs, but writes no log: check the folder rights first when the folder stays empty.
- **HTTP 500.19, error code `0x8007000d`, empty Config Source**: IIS does not know the `<aspNetCore>` section, so the
  **ASP.NET Core 8 Hosting Bundle** is missing (or was installed before IIS). Install it, or run it again and choose **Repair**,
  then `iisreset`. Only the Hosting Bundle adds the IIS module, not the plain .NET runtime. Check: IIS Manager → server → Modules
  lists **AspNetCoreModuleV2**, and `C:\Program Files\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll` exists. The app's own
  log stays empty here, since the app never starts.
- HTTP 500.19 with other codes: `0x80070021` is a section locked at the server level (unlock the section the page names with
  `appcmd unlock config -section:system.webServer/<section>`); `0x80070005` is folder rights (give `IIS_IUSRS` and
  `IIS AppPool\<pool name>` Read on the site folder; search the local machine, not the domain, when adding them).
- A 500.30 or 502.5 error on start: set `stdoutLogEnabled="true"` in `web.config`, reload, and read `logs\stdout_*.log`. Turn it off again afterwards.
- "HIS could not be read" with **SQL error 229** (permission denied on a HIS table or function): the login lacks a grant.
  `/api/health` lists every missing one under `missingPermissions`, for the DBA to grant.
- "HIS could not be read" with **SQL error 208** (invalid object name, e.g. `dbo.INP_AdmissionRequest`) while the table is there in
  SSMS: the app is connected to another database. Open `/api/health`: `connectedDatabase` must be the HIS database and
  `hisTablesFound` true. Set `Database=` in the connection string to the name `SELECT DB_NAME()` gives in the SSMS window where the
  table is found (without `Database=`, SQL Server uses the login's default database, usually `master`). The app also reads `SENTRY`
  on the same server (`sentryFound`).
- "HIS could not be read": check the connection string, that the server reaches the HIS SQL Server, and that the login can read the HIS tables.
