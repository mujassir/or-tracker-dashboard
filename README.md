# OR Tracker

A doctor's view of each surgical patient's journey, from admission request to post-op labs, read straight from HIS.
See the [issues](https://github.com/mujassir/or-tracker-dashboard/issues) for the plan (#1) and the screens (#2–#4).

- **One app:** a .NET 8 API (`src/OrTracker.Api`) that also serves the Angular 22 web app (`web/`).
- **Reads HIS directly** through `ConnectionStrings:His`, read-only. The app has no database of its own.
- **Sign-in:** one admin, from the `Auth` settings (default `admin` / `123`, for local use only).

## Dashboard (issue #1)

`/dashboard` shows the five widgets for the doctor the admin is viewing (`GET /api/dashboard?doctorId=&from=&to=`, each view is logged):
needs my attention, post-op recovery trend, recent surgeries, cancellations and reschedules, booked against actual OR time.
Settings are under `Dashboard` in `appsettings.json` (HEWS threshold, late-start minutes, pre-op reason keywords, anaesthesia type labels).
After changing `dev/his-db/seed.py`, run `python3 dev/his-db/build.py --seed-only`, then `docker compose down -v && docker compose up -d` (or `./scripts/rebuild-dev-his.sh --seed-only`). Journey seed details: [docs/seed-journey.md](docs/seed-journey.md).

## Patients and journey (issues #3 and #4)

- `/patients` — the doctor's surgical patients with an 8-stage strip and time since the last step (`GET /api/patients?doctorId=&tab=&from=&to=`).
- `/journey?reservation=` — one patient's 11-step timeline and pre-op vs post-op comparison (`GET /api/journey?doctorId=&reservationId=`). Every view is logged.

## Run everything in Docker (with a dev copy of HIS)

```bash
python3 dev/his-db/build.py /path/to/HISGENX_script.sql   # once: builds the dev HIS scripts from the real HIS schema
docker compose up -d --build
```

Open http://localhost:5250 and sign in as `admin` / `123`.

- `his-db`: SQL Server with the **HISGENX** and **SENTRY** databases. It has every table, procedure and function the app uses (79 tables,
  21 procedures, 42 functions), copied exactly from the HIS schema script by `dev/his-db/build.py`, plus made-up test data
  (`dev/his-db/seed.py`: SetupID `DEV001`, ProjectID `15`, dates relative to the day it is created). Reachable on `localhost,14333`.
- `his-db-init`: creates the databases once, then a read-only login `or_tracker_ro` that the app uses, as it will on the real HIS.
- `or-tracker`: the app.

Start the data again from scratch: `docker compose down -v && docker compose up -d`.
`dev/his-db/generated/` holds the HIS vendor's schema and code: it is never committed.

## Run without Docker

```bash
dotnet run --project src/OrTracker.Api          # http://localhost:5250
cd web && npm ci && npx ng serve                # http://localhost:4250, proxies /api to 5250 (needs Node 22.22.3+ or 24.15+)
```

Put the HIS connection in `src/OrTracker.Api/appsettings.Local.json` (never committed), for example for the dev HIS in Docker:

```json
{
  "ConnectionStrings": { "His": "Server=localhost,14333;Database=HISGENX;User Id=or_tracker_ro;Password=ReadOnly!Passw0rd;TrustServerCertificate=True" },
  "His": { "SetupId": "DEV001", "ProjectId": 15 }
}
```

## Test

```bash
dotnet test
```

## Deploy

- Docker against a real HIS: set `HIS_CONNECTION`, `HIS_SETUP_ID` and `HIS_PROJECT_ID` in `.env` (see `docker-compose.yml`).
- Windows IIS: `./scripts/publish-iis.sh` builds `publish/or-tracker-iis.zip`. See [docs/iis.md](docs/iis.md).
