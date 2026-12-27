# OR Tracker

A doctor's view of each surgical patient's journey, from admission request to post-op labs, read straight from HIS.
See the [issues](https://github.com/mujassir/or-tracker-dashboard/issues) for the plan (#1) and the screens (#2–#4).

- **One app:** a .NET 8 API (`src/OrTracker.Api`) that also serves the Angular 22 web app (`web/`).
- **Reads HIS directly** through `ConnectionStrings:His`, read-only. The app has no database of its own.
- **Sign-in:** one admin, from the `Auth` settings (default `admin` / `123`, for local use only).

## Screens

- **KPI Dashboard** (`/management`, admins only): the hospital's OR performance in totals, with no patients. Twenty-two counts (completed surgeries,
  cancelled, actual against booked time, wait for surgery, emergency share, antibiotic on time, same-day cancellations, stay after surgery, readmission, out-of-hours, operative report on time, surgical site infection, blood loss, deaths after surgery, left against advice, requests that reach surgery, anaesthesia check in advance, patients contacted, late bookings, day cases, discharge summary on time, anaesthesia to first cut), each against the period of the same
  length before, and graphs over time, by theatre, specialty, weekday and cancellation reason. A click on a bar or point filters the counts
  and the other graphs; the same click takes it back. See "KPI Dashboard figures" below.
- **Doctors** (`/doctors`, #2): the doctors with admission requests in the period, sortable. "View as doctor" makes the app show what that doctor sees.
- **Dashboard** (`/dashboard`, #1): for the doctor being viewed and the period, eight journey tiles (Planned, split into upcoming / overdue / ongoing / completed, then OT requested, Claims, split into cash / requested / approved / not requested, Fit for anaesthesia, Admitted, OT reserved, Operated, Back on ward: how many reached each, wait there, or are held up), and each patient's journey graph, in-progress journeys first. Every tile splits its patients into clickable parts that add up to its total (a step tile by where they stand on the step, e.g. Operated: operated / in theatre / not yet), or says All done. A tile lists the patients it counts; a part lists just those patients. Coming back to the dashboard shows the last data at once (kept a minute in the browser, refreshed in the background, cleared on sign-out).
- **Patients** (`/patients`, #3): the doctor's surgical patients, with the journey header's details and where each patient waits in the OR flow.
- **Missed opportunities** (`/missed`): missed opportunities, see below. The dashboard shows their count above the tiles (can be closed for the day).
- **Loaded ahead:** once signed in, the app loads the Dashboard (tiles and first page) and Missed opportunities of the doctor viewed in
  the background, on every change of doctor or period and every 5 minutes, so both open at once; data shown is refreshed quietly when
  older than a minute (dashboard) or 5 minutes (missed). The server logs these requests as `prefetched`, not `viewed`.
- **Doctors and Missed Summary** (every doctor, not the one viewed): going back to either shows it at once as it was left (search, sort,
  page, period tab, stage), refreshed quietly when older than a minute (Doctors) or 5 minutes (Missed Summary).
- **Insurance approval** of a surgery: the latest HIS_ApprovalMain linked to its request (AdmissionRequestNo), named by its admission
  (INP_Admission.ApprovalNo, as HIS's own admission reports join it) or naming its admission (HIS_ApprovalMain.AdmissionNo).
- **Journey screen:** each step of the Patient journey strip (list and wizard) shows its time; the date shows on the first step and
  again wherever it changes (date alone when HIS has no time).
- **Pre-op antibiotic** (Holding step): from the surgical site infection form (INP_SurgicalSiteInfection): given or not, which, when,
  and how long before incision; more than `Journey:AntibioticWindowMinutes` (60) before, or after incision, says so. The HIS login
  needs SELECT on INP_SurgicalSiteInfection.
- **1W** on both Missed pages: requests of the last 7 days, today included, without the 14-day age rule (a week holds no request that
  old), so it shows recent requests not yet booked, not only missed ones.
- **Missed Summary** (`/missed-doctors`, the Admin/Director menu's Missed Opportunities): every doctor's missed opportunities in counts, for the same periods: in all, by where they
  stopped, and by contact with the patient. A doctor's numbers are those of their own Missed opportunities page (a request counts for
  each doctor with a part in it). A stage tile keeps the doctors with requests stopped there; a doctor opens their page on the same period.
- **Journey** (`/journey?reservation=`, #4): one patient, with the journey graph at the top, the 10 steps of the SME's OR flow (#7) and the steps after surgery, and the pre-op vs post-op comparison.

### Period and doctor in the header

The top bar holds the **From / To** period and the doctor being viewed. The period is one choice for Doctors, Dashboard and Patients, kept for the browser tab. It defaults to the last 7 days. The Journey screen does not use it.

### SME OR flow (#7)

The steps follow the hospital's Surgical & OR workflow as the SME shared it, numbered in order. Two pairs of the SME's steps are
one step here: admission and booking confirmation (Admission & OT Booking), intra-procedure and recovery room (Operation Room).
The dashboard's Admitted, OT reserved and Operated tiles still count their own part of the merged step.
The rules are in `src/OrTracker.Api/Journey/OrFlow.cs`, used by both the journey page and the patient list.

| # | Step | Done when | HIS source |
|---|---|---|---|
| 1 | Admission request | the request has its OT booking request | `INP_AdmissionRequest`, `INP_OTBookingRequest` |
| 2 | OR coordinator follow-up | insurer decided (or cash), labs and radiology resulted, anaesthesia appointment booked | `HIS_ApprovalMain`, `LAB_*`, `HIS_RadReport`, OTID 999 reservation |
| 3 | Anaesthesia evaluation | a fit result (an unfit result is flagged in red) | `His_PreAnesthesiaII` (result, consent, `IsNPOPerGuidlines`) |
| 4 | Admission & OT Booking | admitted with the general consent, and the OR reservation confirmed | `INP_Admission.IsPatientConsentTaken`, `EMR_ConsentFormLog`, `INP_OTReservation.ConfirmedOn` |
| 5 | Ward handover and OR reception | OR received the ward's handover (or the patient arrived) | `HIS_PreOperativeCheckList` endorsed / received (item wording: `HIS_PreOperativeCheckListSupport`), `ArrivedOn` |
| 6 | Holding area / pre-op | surgeon and anaesthetist both confirmed (WHO sign-in) | `INP_SurgicalSafetyCheckList`, `HIS_AnesthesiaPreInduction`, care plan pre-medication |
| 7 | Operation Room | out of theatre (Room Time Out, else the end of surgery) and Aldrete at or above `Journey:AldreteDischargeMin` (9); out of theatre with no recovery record also counts | `HIS_AnesthesiaPreInduction.RoomInTime/RoomOutTime`, reservation times, `INP_RecoveryRoom*` |
| 8 | Handover to ward | transferred (or ward nurse recorded) and the operative report written | `INP_NursingOperativeReport`, `INP_RecoveryRoomNote`, `HIS_OperationalReport` |

Settings under `Journey`: `AldreteDischargeMin`, `AldreteCriteria` (names of the Aldrete criteria by `ScoreTypeID`; the default is the usual order: activity, respiration, circulation, consciousness, oxygen saturation), `IdVerificationItemIds` (pre-op checklist item of the ID check), `GeneralConsentIds`
(consent forms of the general consent), `RadiologyLookbackDays`. The ids differ per hospital: confirm them with the HIS team.
Not found in HIS yet (shown as "Not recorded in HIS"): IV access, "patient settled" on the ward.

### Journey graph

The same graph is on the patient list and at the top of the journey screen. Each dot is one OR-flow step: green done, amber waiting, red held up (unfit, rejected by the insurer), dashed nothing in HIS yet.
Hovering a step bolds its name, rings its dot and shows its full name with its status, when, who and what. On the journey screen, clicking a dot opens that step and scrolls to it.
The graph is one component, `web/src/app/shared/stage-strip.ts`.

### Missed opportunities

Surgery the doctor requested that never happened: surgical admission requests (`INP_AdmissionRequest`, `TypeOfAdmission` in
`MissedOpportunities:SurgicalAdmissionTypes`, or with an OT booking or reservation) made at least `StaleDays` (14) days ago, in the
last month (tabs: 1, 3, 6 or 12 months), with no surgery done and nothing ahead (no OR reservation or OT booking dated today or later, not in hospital on it).
Cancelled requests are included and shown apart.

No surgery done: no OR reservation of the request, or of the admission it led to, shows anything HIS records only once surgery happened,
whatever the reservation's status: an actual surgery start or end on the reservation, a surgery or room-out time on the pre-induction form
(`HIS_AnesthesiaPreInduction`), an operative report, a nursing operative report, or a recovery room note or Aldrete score.

Each request is listed as on the dashboard, with its journey graph: the steps it reached, the one where it stopped in red, and the
steps of surgery itself empty. A row opens the journey: of its OR reservation, else of the request (`/journey?request=`).

The dashboard's Missed opportunities alert has a close button: closed, it stays hidden for the rest of the day for that doctor (kept in the browser).

Each request is placed where it stopped, the furthest point it reached: no OT booking, no approval request (insured patients), insurer
pending, insurer rejected, never booked in the OR, OR booking cancelled, surgery date passed, request cancelled.

The contacts with the patient come from `INP_ORPatientCommunication` (the OR coordinator's calls and messages per admission request:
type, notes, whether the patient responded, their feedback). A request shows as not contacted, no response, or responded; within a stage
the requests nobody contacted come first. Their type labels are `MissedOpportunities:ContactTypes` (default 1 phone call, 2 SMS, 3 email,
4 in person): **confirm them, and that the coordinators record contacts in this table, with the HIS team.**

### KPI Dashboard figures

Reservations are the OR Book's: theatre 0 and 999 and status 5 (superseded) are left out, status 4 is cancelled, and a surgery is done when it
has an actual end time or HIS marks it done.

| KPI (id) | Worked out as |
|---|---|
| Completed surgeries (`completed`) | reservations done |
| Cancelled (`cancelled`) | cancelled ÷ all reservations dated in the period, including those still to come |
| Actual against booked (`overrun`) | average actual minutes less booked minutes, of surgeries with all four times |
| Wait for surgery (`wait`) | median days from the admission request to the day of surgery |
| Emergency share (`emergency`) | done with booking priority 1 ÷ done |
| Antibiotic on time (`antibiotic`) | given at most `Journey:AntibioticWindowMinutes` (60) before incision and not after it ÷ given with both times known. Recorded as not given is left out and shown apart (HIS does not say whether one was needed); no form or time counts as missing |
| Same-day cancellations (`same-day-cancelled`) | cancelled with the reason entered on the day of surgery or later ÷ all reservations; with no reason row the date is not known (missing) |
| Stay after surgery (`stay`) | median days from the day of surgery to the discharge |
| Readmission (`readmission`) | discharges after surgery followed by another admission of the patient within `FollowUpDays` (30) ÷ discharges after surgery. A stay counts once, for its last surgery. Not counted, and shown apart: an admission asked for before the discharge. HIS's continued admissions are not new ones |
| Out-of-hours (`out-of-hours`) | started before `NormalHoursFrom` (08:00), at or after `NormalHoursTo` (16:00), or on one of `WeekendDays` (Friday,Saturday) ÷ surgeries with a start. Public holidays are not known |
| Operative report on time (`report-on-time`) | report first saved within `ReportHours` (24) of the end of surgery ÷ surgeries whose hours are over or that have a report. No report after that is late |
| Surgical site infection (`infection`) | `SSI` ticked on the latest infection form ÷ forms where it is yes or no; an empty answer is missing, not "no" |
| Blood loss (`blood-loss`) | median ml, read from the operative report's text ("150 ml", "100-200cc", "1.5 L"), else the nursing report's amount; text with no amount is missing |
| Deaths after surgery (`deaths`) | stays with surgery whose latest discharge summary has `IsPatientDied` ÷ those with a summary (status 1 or 2). A stay counts once, for its last surgery. **Sensitive: agree with management who sees it** |
| Left against advice (`against-advice`) | the same, with `LAMA` |
| Requests that reach surgery (`reach-surgery`) | surgical admission requests made in the period and operated on within `RequestDays` (60) ÷ all of them, cancelled ones included. Surgical: `MissedOpportunities:SurgicalAdmissionTypes`, or with an OT booking or reservation. By the day of the request; the surgeon is the admitting doctor. Not measured with a theatre, procedure, anaesthesia, ASA or start hour picked |
| Anaesthesia check in advance (`pre-assessed`) | first evaluation (`EvaluatorDate1`, on the reservation or the request's anaesthesia clinic visit) dated before the day of surgery ÷ surgeries with one. Emergencies left out |
| Patients contacted before surgery (`contacted`) | first OR coordinator contact on or before the day of surgery ÷ surgeries with an admission request |
| Late bookings (`late-booking`) | OT booking request (`RequestDate`) less than 24 hours before the start ÷ surgeries with one. Emergencies left out |
| Day cases (`day-case`) | discharged on the day of admission ÷ stays with surgery that have ended |
| Discharge summary on time (`summary-on-time`) | first saved within `ReportHours` (24) of the discharge ÷ stays whose hours are over or that have a summary. A discharge with no time of day counts from the end of that day |
| Anaesthesia to first cut (`anaesthesia-lead`) | median minutes from the anaesthesia start (the reservation's, else the pre-induction form's) to the start of surgery; a start after it, or over 4 hours before, is left out as an entry error |
| Start hour, age, gender, top insurers | surgeries done, graphs only. Age on the day of surgery; insurers by the request's company |
| Insured or cash, top procedures, top surgeons, anaesthesia type, ASA grade | surgeries done, graphs only. Insured: the admission request names a company. Procedures: the surgical ones, as on the other pages. Anaesthesia names come from `AnesthesiaTypes`, else "Type 1" |
| Surgery hours (`hours`) | actual start to end, added up (graph only) |

A cancellation reason narrows the cancellation figures only. Steps are days up to 31 days, weeks (from Sunday) up to 26 weeks, then months.

Settings, under `Dashboard:Management`: `CacheMinutes` (10; a period is read from HIS once and kept that long for everyone, 0 turns it off),
`NormalHoursFrom`, `NormalHoursTo`, `WeekendDays`, `ReportHours`, `RequestDays`, `FollowUpDays` (30; also shown on the tiles as cases still within them, which are not compared with the period before),
`MinimumCases` (10; with fewer, a tile shows the numbers instead of a percentage) and `Targets` (none; by KPI id, for example
`"Targets": { "cancelled": 5, "wait": 14 }`, drawn on that KPI's graph).

## API

- `GET /api/management?from=&to=` (admins; default the last 30 days, at most 366 days; totals only; each view is logged); `theatre=`, `specialty=`,
  `priority=` (planned, emergency), `reason=`, `weekday=` (0 Sunday to 6 Saturday), `payer=`, `procedure=`, `surgeon=`, `anaesthesia=`, `asa=`, `insurer=`, `hour=`, `age=`, `gender=` and `step=` (the first day of a step of the graphs) filter it
- `GET /api/doctors?from=&to=`
- `GET /api/dashboard?doctorId=&from=&to=` (default: last 30 days, at most 366 days; each view is logged)
- `GET /api/patients?doctorId=&tab=&from=&to=` (every view is logged); the dashboard adds `openFirst=true` (in-progress journeys first, with the tiles' `milestones`), and `milestone=` (a tile's patients), `phase=` (upcoming, overdue, ongoing, completed), `claim=` (cash, requested, approved, not-requested), `part=` (any tile's part, `tile:part`, e.g. `operated:pending`) or `stage=` to filter; `pageSize=0` with `openFirst=true` gives the tiles only (the dashboard asks for them first, then the list)
- `GET /api/journey?doctorId=&reservationId=` (every view is logged); `admissionRequestNo=` instead of `reservationId` gives the journey of a surgery request with no OR reservation (a missed opportunity that stopped before the OR)
- `GET /api/missed/doctors?days=` (every doctor's missed opportunities in counts; at most 20,000 requests, and says so when it stops there; kept on the server for 10 minutes, then still shown at once for up to 2 hours while a new one is read; every view is logged)
- `GET /api/missed?doctorId=&days=` (missed opportunities; `days` 7, or 30 to 730, default `MissedOpportunities:LookbackDays`, 30; every view is logged)

Dashboard settings are under `Dashboard` in `appsettings.json` (HEWS threshold, late-start minutes, pre-op reason keywords, anaesthesia type labels).
`Patients:CacheSeconds` (default 60) keeps the dashboard's built patient list that long, so tile clicks and pages do not read HIS again; 0 turns it off.
Journey seed details: [docs/seed-journey.md](docs/seed-journey.md).

## Logs

The app writes one log file a day, `logs/ortracker-yyyy-MM-dd.log`, and keeps 30 days. Each line has the time, level, request reference, method, path and user.
Every server error the user sees carries a reference; search the log for it. In Docker the files are in `data/logs` on the machine (`LogFolder` in `docker-compose.yml`). On IIS they are in `logs` in the site folder.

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
After changing `dev/his-db/seed.py`, run `python3 dev/his-db/build.py --seed-only`, then `docker compose down -v && docker compose up -d` (or `./scripts/rebuild-dev-his.sh --seed-only`).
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
- Windows IIS: `./scripts/publish-iis.sh` builds `publish/or-tracker-iis.zip`. The package has no `appsettings` files: the server keeps its own `appsettings.Production.json` (HIS connection, `His`, and a new admin password). See [docs/iis.md](docs/iis.md).
