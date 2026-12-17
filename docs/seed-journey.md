# Seeding the dev HIS with patient journey data

The OR Tracker reads a simulated HIS (`HISGENX` + `SENTRY`) built from the real vendor schema. Journey (#4) and patient-list (#3) screens need clinical rows across the full key chain below. This note is the plan and the rebuild steps.

## Key chain

```
INP_AdmissionRequest
  └─ INP_OTBookingRequest
       └─ INP_OTReservation  (OTReservationID — journey key)
            ├─ INP_OTProcedureMapping / INP_OTMedicalStaffDetail
            ├─ His_PreAnesthesiaI (+ II/III when columns exist)
            ├─ INP_AnesthesiaCarePlan / HIS_AnestheticTechnique / INP_IntraOpAnesthesia
            ├─ His_POSTOPAnestethologistNotes
            ├─ HIS_PreOperativeCheckList / INP_SurgicalSafetyCheckList
            ├─ HIS_OperationalReport / INP_NursingOperativeReport
            ├─ INP_OTSpecimen / INP_ImplantDetail
            └─ INP_RecoveryRoom* (Aldrete, meds, airway, note)
  INP_Admission  ← INP_ProgNoteVitalSign, LAB_Order* / LAB_Result*
  EMR_ConsentFormLog (+ SENTRY.SEC_ConsentForm names)
```

## What `seed.py` already writes

For every completed surgery (`ActualSugeryStartTime` set):

| Step | Seeded |
|------|--------|
| 1 Admission request | Yes (diagnosis, plan, pre-op orders, history, cost) |
| 2 Admission | Yes (room/bed, consent, dates) |
| 3/11 Labs | Pre-op and post-op orders for HB, WBC, PLT, CREAT, UREA, NA, K, GLU |
| 4/10 Vitals | Two pre-op + three post-op readings with HEWS |
| 5 Readiness | Pre-op checklist; WHO safety checklist; consents (when columns exist) |
| 6 OR booking | Request, booked/confirmed, theatre, times |
| 7 Anaesthesia | Pre-anaesthesia I (+ II/III if present), care plan, technique, intra-op readings, post-op notes |
| 8 Surgery | Operational report, nursing report, team, specimens, implants (subset) |
| 9 PACU | Aldrete, airway/O₂, one med, recovery note |

`try_add(...)` only inserts columns that exist on the table copied from the HIS DDL, so a vendor rename does not break the whole seed: that form is simply skipped until the column map is updated.

## SME OR flow data (#7)

Also seeded for the SME's steps: pre-op radiology (`HIS_RadReport`, some still unreported), the anaesthetist's pre-induction record with
room in/out times and NPO (`HIS_AnesthesiaPreInduction`, left out for a few surgeries to show the fallback), NPO on the evaluation,
an unfit evaluation for some coming surgeries and one planned patient, general consents (form 3) with some admitted patients unsigned,
checklists handed over but not yet received in OR, a missing wristband, and the ward nurse on older surgeries.

## Missed opportunities data

- Requests `20262000xx`: one per stopping point (no OT booking, no approval request, insurer pending or rejected, never booked in the OR,
  OR booking cancelled, date passed, request cancelled), with the OR coordinator's contacts.
- Requests `20263000xx`, requested 15 to 29 days ago so they show on the page's default month:
  - Missed: approved with a fit anaesthesia evaluation but never reserved; admitted and reserved, then discharged without surgery;
    reserved with the actual start left at `00:00:00` (not a surgery).
  - Operated, so the page must leave them out: the surgery is recorded in one place only (the actual end time, the pre-induction form,
    the operative report or a recovery room note), or the OR was reserved under the admission rather than the request.

## Rebuild (after you have `HISGENX_script.sql`)

```bash
# 1. Extract the HIS objects the app uses + regenerate 30-seed.sql
python3 dev/his-db/build.py /path/to/HISGENX_script.sql

# 2. Or only refresh test data against an existing generated schema
python3 dev/his-db/build.py --seed-only

# 3. Recreate the Docker volume so init.sh loads SENTRY + HISGENX + seed + read-only login
docker compose down -v
docker compose up -d --build
```

Helper: `./scripts/rebuild-dev-his.sh /path/to/HISGENX_script.sql`

Sign in at http://localhost:5250 as `admin` / `123`, view as **Dr. Sara Malik** (1001), then open **Patients** or a dashboard journey link.

## Verify a journey

1. `GET /api/patients?doctorId=1001&tab=in-hospital` — stage strip shows done/pending/missing.
2. Pick a `reservationId`, `GET /api/journey?doctorId=1001&reservationId=…`.
3. Expect the 10 SME OR flow steps (numbered 1–8, 10, 11) and Post-Op; missing ones say **Not recorded in HIS**.
4. Comparison panel: latest pre-op vs post-op for the configured lab codes and vitals (Hb drop is typical in the seed).

## Column map to confirm on the next HIS upgrade

Run these against the real schema (or after `build.py`) and adjust `seed.py` / `JourneyQueries.cs` if names differ:

- `His_PreAnesthesiaII` / `III` — free-text notes column
- `INP_AnesthesiaCarePlan` — `CarePlanDate`, `CarePlan`
- `HIS_AnestheticTechnique` — technique / local / narcotic / additive
- `INP_IntraOpAnesthesia` — `Time`, `ReadingType`, `ReadingValue`, `Unit`
- `His_POSTOPAnestethologistNotes` — notes
- `INP_SurgicalSafetyCheckList` — `DoctorVerifyOn/By`, `AnesthtistVerifyOn/By` (HIS spelling)
- `INP_RecoveryRoomAldreteScore` — `TotalScore`, `RecoveryNurseId`
- `INP_RecoveryRoomMedication` — `Medication`, `Dosage`, `Route`, `MedicationDateTime`
- `INP_RecoveryRoomAirwayOxygenTherapy` — `Airway`, `OxygenTherapy`
- `INP_RecoveryRoomNote` — `Note`, `TransferredTo`, `RecoveryNurseId`
- `EMR_ConsentFormLog` — `ConsentID`, patient/admission keys
- `INP_ImplantDetail` — description / lot / quantity

## App settings (not in HIS)

```json
"Journey": {
  "ComparisonLabCodes": ["HB", "WBC", "PLT", "CREAT", "UREA", "NA", "K", "GLU"],
  "LabChangeThresholds": { "HB": 2.0, "WBC": 3.0, "PLT": 50, "CREAT": 20, "UREA": 3, "NA": 5, "K": 0.5, "GLU": 2.0 }
},
"Patients": {
  "WaitThresholdHours": {
    "request": 72, "labs": 24, "vitals": 12, "booking": 48,
    "anaesthesia": 6, "surgery": 4, "postop-vitals": 4, "postop-labs": 24
  }
}
```
