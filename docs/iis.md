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

HIS users sign in with their HIS user ID and password. The sign-in page sends them to this app's API, and **the server calls VIDA's
login API**; the browser never calls VIDA. The browser keeps VIDA's token and sends it with every request (`Authorization:
Bearer …`), and the API checks it each time. The settings login (`Auth`, a user name that is not a number) stays as a backup and uses a
cookie. A HIS user signs in as **admin** or **doctor** by their HIS roles (below); one with neither is refused.

```json
"Vida": {
  "ServerUrl": "http://10.201.205.60:8060/api",
  "LoginPath": "accounts/authenticate",
  "UserNameField": "userId", "UserNameAsNumber": true, "PasswordField": "password",
  "SetupIdField": "facilityGroupId", "ProjectIdField": "facilityId",
  "ExtraFields": { },
  "TokenField": "access_token",
  "Token": { "SigningKey": "", "ValidateUrl": "", "AcceptUnsignedTokens": true, "MaxSessionHours": 8, "CheckHospital": true },
  "EnforceRoles": true, "RoleCacheMinutes": 5,
  "AdminRoles": [ "99999", "100076" ],
  "DoctorRoles": [ "23", "24", "100052", "100134", "100403", "100710" ]
}
```

The login request is `{"userId": 2804, "password": "…", "facilityGroupId": "010266", "facilityId": 15}`: the user is the HIS
MemberID (sent as a number), the hospital comes from `His:SetupId` and `His:ProjectId`. VIDA answers `success` and an
`access_token`, a JWT whose claims hold the user's id, name, email, employee and doctor ids, and the hospital.

**What the network must allow.** Only the server calls VIDA, so:
- The IIS server must reach `Vida:ServerUrl`. Users' machines need not, and VIDA needs no CORS settings for this site.
- The site can be on HTTPS while VIDA is on HTTP. Passwords then travel unencrypted between the server and VIDA, so keep that on the
  internal network. Put the site itself on HTTPS: passwords go from the browser to it.
- If VIDA is on HTTPS, the server must trust its certificate: install its CA on the server (`Vida:AllowUntrustedCertificate: true`
  skips the check, for testing only).
- VIDA sees every sign-in coming from the server's address. The app allows 30 VIDA sign-in calls a minute from one user address.

**How the API checks the token** (`Vida:Token`), the first that is set:
1. `SigningKey`: VIDA's JWT signing key (HS256), from the VIDA team. The signature, expiry, and (when set) `Issuer`/`Audience` are
   checked. A secret: put it only in the server's `appsettings.Production.json`.
2. `ValidateUrl`: a VIDA endpoint (absolute or relative to `ServerUrl`) the API calls with the token; 2xx means valid. Answers are
   reused for `CacheMinutes`.
3. `AcceptUnsignedTokens: true`: **expiry only, for now, because VIDA has no validation endpoint yet.** The token's signature is
   not checked, so someone who knows the claims could make a token that is accepted. The app logs a SECURITY warning at start and
   the profile shows it. Switch to 1 or 2 as soon as possible.
4. None: every VIDA token is refused; only the settings login works.

In every mode the token must not be expired, must be for this hospital (`FacilityGroupId`/`FacilityId` equal `His:SetupId`/
`His:ProjectId`, unless `CheckHospital: false`), and must have been issued within `MaxSessionHours` (8). After that the user signs
in again. A refused token answers 401 with the reason in the `X-Auth-Error` header, which the sign-in page shows.

- **One-time code (OTP).** When VIDA's login answer has a flag such as `isOtpRequired: true` (`Vida:Otp:RequiredFlags`), the
  sign-in page asks for the code and the server posts it to `Vida:Otp:VerifyPath` (`Mode: "verify"`) with the user, the hospital,
  `Vida:Otp:OtpField` and the first answer's reference fields (`Vida:Otp:CarryFields`). With `Mode: "resubmit"` it posts the login
  again with the password and the code. The path and field names are guesses until VIDA's OTP API is known.
- **Logs.** Every VIDA call is logged as `AUDIT sign-in <outcome>` with its address, HTTP status, time and VIDA's message:
  `signed-in-at-vida`, `otp-required`, `otp-wrong`, `vida-refused`, `vida-unreachable` (with the cause: DNS, refused connection,
  certificate, time-out). Then `AUDIT sign-in signed-in` when the API accepts the new token, and `VIDA token refused: … <reason>` on
  each refusal. Passwords, codes and tokens are never logged.
- **Profile** (admins only; click your name at the bottom of the menu; `Auth:ProfilePage: false` turns it off for everyone, and its
  API then answers 404): the user's HIS record and roles, the token's claims and
  expiry, how the token is checked, the last VIDA call, **Check VIDA from the server** (can the server reach it),
  SENTRY reads, and the last 100 sign-in attempts.
- **No role.** A user VIDA accepts but with no role in `AdminRoles` or `DoctorRoles` is told their role is not set up for
  OR Tracker and to contact IT, with their user ID and all their HIS roles (this hospital's and others'); logged as
  `AUDIT sign-in no-role`.
- **Roles.** The user's roles are read from SENTRY (`SEC_MemberRoleRelation` global, `SEC_ProjectMemberRole` per hospital,
  `SEC_Role` names), so the SQL login needs SELECT on them. A role counts when it is global or for `His:ProjectId`; roles in other
  hospitals do not. A role id (or name) in `AdminRoles` makes the user an admin, in `DoctorRoles` a doctor; admin wins. Users with
  neither, or whose roles cannot be read (HIS down, a missing grant), are refused with the reason, which the sign-in page shows and
  the log records (`VIDA user refused`). A user's role is kept for `RoleCacheMinutes`, so a role change in HIS applies within that
  time. `EnforceRoles: false` makes every HIS user an admin, as before.
- **Slow pages on HIS.** The log times every read: search it for `was slow`. HIS keys its large tables by their own number only, so finding rows
  by request, admission or date reads the whole table. If a page is still slow, ask the HIS DBA whether these indexes exist, or can be added
  (after `SetupID, ProjectID`): `INP_AdmissionRequest (AdmissionRequestDate)`, `INP_OTBookingRequest (AdmissionRequestNo)`,
  `INP_OTReservation (AdmissionRequestNo)` and `(AdmissionNo)`, `INP_Admission (AdmissionRequestNo)`, `HIS_ApprovalMain (AdmissionRequestNo)`
  and `(AdmissionNo)`. The app only reads HIS and never adds them.
- **KPI Dashboard** (`/or-kpi-dashboard`)**.** Admins only. It needs no settings and no new grants. To change its defaults or set targets, add
  `Dashboard:Management` to the server's `appsettings.Production.json` (README, "KPI Dashboard figures"). On first use, check the log for slow
  `ReservationsAsync` reads with a one-year period, outside busy hours.
- **Emergency (ER) pages.** Admins see them without any setting. For ER doctors, add their role ids as `Vida:ErDoctorRoles` in the server's
  `appsettings.Production.json`: it is empty by default, and until it is set no one signs in as an ER doctor. The targets have defaults
  and can be changed in an `Er` section (README, "Emergency (ER)"). The login needs SELECT on the ER tables too: after the first start,
  the log's `HIS check` line names any it lacks. Before relying on the figures, confirm with the HIS team the points listed in the README.
- **What a doctor sees.** The Doctor pages (Dashboard, OR Book, Missed opportunities, Patients, journeys) with their own data only:
  what an admin sees after picking that doctor on the Doctors page. Their doctor is the HIS doctor linked to their member
  (`HIS_Doctor.MemberID`), else the VIDA token's `DoctorId`; a doctor with neither is refused. The API holds them to it: another
  doctor's data and the Admin/Director pages (Surgeries, the all-doctors OR Book, Missed summary) answer 403, logged as
  `AUDIT refused`. Admins see everything, as before.
- **Test users.** `Auth:Users` adds settings logins with a role, for trying roles without VIDA:
  `[{ "UserName": "test.admin", "Password": "…", "DisplayName": "Test Admin", "Role": "admin" }, …]`. Role is `admin` or `doctor`;
  a doctor also needs `DoctorId` (the HIS doctor whose data they see). A user with no password never signs in. They work on any server that has them in its settings: leave them out of
  production, or remove them once testing is done.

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
- After every start, the `HIS check` line says which server, database and login the app reached, and what the login cannot read.
- What else to search for (`HIS query … failed`, `ER visit …`, `Browser error on …`) is in the README, "Logs". The files hold patient and
  visit numbers, and a HIS error can quote a value: treat them as confidential.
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
