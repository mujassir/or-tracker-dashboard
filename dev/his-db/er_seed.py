"""
Emergency (ER) test data for the dev HIS database. Made up: no real patients, doctors or staff.

Apart from seed.py: its rows have their own numbers (below), so it can be deleted and written again without touching the rest.
Times are relative to the moment the script runs, because the ER board shows who is in the ER now: run it again when the board looks
old (`docker compose up his-db-init` does).
"""
from __future__ import annotations

import random
import re

from seed import PATIENT_TYPE, PROJECT, SETUP, Raw, Table

CLINIC = 120
# Doctor id, name, member id. Role 25 is made up: Vida:ErDoctorRoles in docker-compose.yml.
DOCTORS = [(1201, "Dr. Salim Emergency", 5201), (1202, "Dr. Amal Emergency", 5202), (1203, "Dr. Jonas Emergency", 5203)]
ER_ROLE = 25
NURSES = [6001, 6002, 6003, 6004]
CLERK = 7001
# Specialties of seed.py that admit from the ER or are consulted: clinic, doctor, ward.
SPECIALTIES = [(101, 1001, "W2"), (102, 1002, "W3"), (105, 1005, "W2"), (107, 1008, "PAED")]
COMPLAINTS = {1: ["Cardiac arrest", "Major trauma"], 2: ["Chest pain", "Severe breathlessness", "Stroke symptoms"],
              3: ["Abdominal pain", "High fever", "Fracture of the wrist"], 4: ["Ankle sprain", "Laceration of the hand", "Earache"],
              5: ["Sore throat", "Repeat prescription", "Mild rash"]}
FIRST = ["Adam", "Basma", "Celine", "Daoud", "Elias", "Farah", "Ghassan", "Hiba", "Idris", "Jana", "Kamal", "Lamia"]
LAST = ["Example", "Sample", "Test", "Demo", "Placeholder"]

PATIENTS, VISITS, APPOINTMENTS = (310001, 319999), (910001, 919999), (610001, 619999)
REQUESTS, ADMISSIONS, LAB = (2026700001, 2026709999), (970001, 979999), (890001, 899999)
APPROVALS, RESERVATIONS, RADIOLOGY = (610001, 619999), (89001, 89999), (995001, 999999)
DISPOSITION = {1: "Discharged home", 2: "Admitted to inpatient", 3: "Transferred to another hospital", 4: "Discharged against medical advice"}
# Table, number column and range of the rows written here, for deleting them first.
OWN = [("HIS_NursingTransfer", "AppointmentNo", APPOINTMENTS), ("LAB_ResultValueBased", "OrderNo", LAB), ("LAB_OrderDetail", "OrderNo", LAB),
       ("LAB_OrderMain", "OrderNo", LAB), ("HIS_RadReport", "InvoiceNo", RADIOLOGY), ("HIS_ApprovalMain", "ApprovalNo", APPROVALS),
       ("INP_OTProcedureMapping", "OTReservationID", RESERVATIONS), ("INP_OTReservation", "OTReservationID", RESERVATIONS),
       ("INP_Admission", "AdmissionNo", ADMISSIONS), ("INP_AdmissionRequest", "AdmissionRequestNo", REQUESTS),
       ("ER_ReferralDoctorDetail", "AssessmentNo", VISITS), ("INP_ERDoctorAssign", "AssessmentNo", VISITS),
       ("HIS_ProgNoteTriageScore", "TransactionNumber", VISITS), ("HIS_ProgNoteVitalSign", "AppointmentNo", APPOINTMENTS),
       ("HIS_ProgNoteApptEpisodeMapping", "AppointmentNo", APPOINTMENTS), ("INP_ERAssessment", "AssessmentNo", VISITS),
       ("HIS_Patient", "PatientID", PATIENTS), ("HIS_DoctorClinic", "DoctorID", (1201, 1203)), ("HIS_DoctorSpeciality", "DoctorID", (1201, 1203)),
       ("HIS_Doctor", "DoctorID", (1201, 1203)), ("HIS_Clinic", "ClinicID", (CLINIC, CLINIC)), ("HIS_AdaptedMachesterSupport", "LevelID", (1, 5))]


def ago(minutes: int) -> Raw:
    """That many minutes before the script runs (@now)."""
    return Raw(f"DATEADD(minute, {-minutes}, @now)")


def build(tables: dict[str, str], defaults: dict[str, list[str]]) -> str:
    T = {n.lower(): Table(re.search(r"\[dbo\]\.\[(\w+)\]", ddl).group(1), ddl, defaults.get(n, [])) for n, ddl in tables.items()}
    rng = random.Random(120)
    rows: list[str] = []

    def add(table: str, **v):
        t = T[table.lower()]
        full = {t.names[k]: val for k, val in (("setupid", SETUP), ("projectid", PROJECT), ("isactive", 1), ("createdby", CLERK)) if k in t.cols}
        full = {k.lower(): val for k, val in full.items()}
        full.update({k.lower(): val for k, val in v.items() if val is not None})
        rows.append(t.insert(full))

    def clock(minutes: int, form: int = 108) -> Raw:
        return Raw(f"CONVERT(varchar(5), {ago(minutes)}, {form})")

    add("HIS_Clinic", ClinicID=CLINIC, ClinicDescription="Emergency Department", ClinicDescriptionN="Emergency Department", GroupID=1)
    for did, name, member in DOCTORS:
        alias = name.split()[1]
        add("HIS_Doctor", DoctorID=did, MemberID=member, DoctorName=name, DoctorNameN=name, Alias=alias, AliasN=alias, IsDoctorDummy=0)
        add("HIS_DoctorSpeciality", DoctorID=did, SpecialityID=1)
        add("HIS_DoctorClinic", DoctorID=did, ClinicID=CLINIC, IsDefaultClinic=1)
    for level in range(1, 6):
        add("HIS_AdaptedMachesterSupport", LevelID=level, Level=f"Level {level}", TriageLevelID=level, TriageType=1, IsCheck=0)
    for code, label in DISPOSITION.items():
        rows.append(f"IF NOT EXISTS (SELECT 1 FROM dbo.STP_Parameter WHERE SetupID = '{SETUP}' AND ParameterGroup = 7 AND ParameterType = 415 AND ParameterCode = {code}) "
                    + T["stp_parameter"].insert({"setupid": SETUP, "parametergroup": 7, "parametertype": 415, "parametercode": code,
                                                 "description": label, "descriptionn": label, "isactive": 1}))
    for i in range(400):
        add("HIS_Patient", PatientType=PATIENT_TYPE, PatientID=PATIENTS[0] + i, RegistrationDate=ago(1440 * 200), FirstName=FIRST[i % 12], MiddleName="",
            LastName=LAST[i % 5], Gender=1 + i % 2, DateofBirth=ago(1440 * 365 * (3 + (i * 7) % 80)), Status=2, MobileNumber=f"0551{i:06d}")

    n = {"visit": 0, "request": 0, "lab": 0, "approval": 0, "reservation": 0, "rad": 0, "referral": 0}

    def visit(arrived: int, active: bool, patient: int, level: int | None = None, seen: bool | None = None, admit: bool | None = None, bed: bool | None = None,
              approved: bool | None = None, consult: str | None = None, labs: str | None = None, surgery: bool | None = None, waits: dict | None = None):
        """One ER visit, `arrived` minutes ago. Whatever is not given is drawn. A step only happened when its time is not in the future."""
        i = n["visit"]
        n["visit"] += 1
        no, appt = VISITS[0] + i, APPOINTMENTS[0] + i
        waits = waits or {}
        level = level or rng.choices([1, 2, 3, 4, 5], [2, 13, 45, 28, 12])[0]
        doctor = DOCTORS[i % 3]
        nurse = NURSES[i % 4]
        triage = waits.get("triage", rng.randint(2, 14))
        target = {1: 3, 2: 15, 3: 30, 4: 60, 5: 120}[level]
        to_doctor = waits.get("doctor", max(triage + 1, triage + int(target * rng.uniform(.2, 1.5))) if level > 1 else 3)
        left_unseen = not active and level >= 3 and rng.random() < .05
        seen = (not left_unseen) if seen is None else seen
        admit = seen and rng.random() < {1: .9, 2: .55, 3: .25, 4: .05, 5: .01}[level] if admit is None else admit
        labs = labs or ("done" if seen and rng.random() < (.9 if level <= 3 else .25) else "none")
        lab_at, lab_done = to_doctor + rng.randint(3, 15), to_doctor + rng.randint(45, 130)
        consult = consult or ("done" if admit or (seen and rng.random() < .12) else "none")
        clinic, specialist, ward = SPECIALTIES[rng.choices(range(4), [4, 3, 2, 3])[0]]
        if surgery:
            clinic, specialist, ward = SPECIALTIES[0]
        ref_at, ref_done = lab_done + rng.randint(2, 15), lab_done + rng.randint(25, 120)
        decided = waits.get("decided", max(lab_done, ref_done) + rng.randint(5, 30))
        insurer = rng.choice([0, 301, 301, 302, 303])
        ok_at = decided + rng.randint(10, 150)
        bed_at = max(ok_at, decided) + rng.randint(15, 240)
        moved = bed_at + rng.randint(10, 60)
        end = moved if admit else (to_doctor + rng.randint(20, 90) if labs == "none" else lab_done + rng.randint(15, 60)) if seen else rng.randint(60, 200)
        if not admit and seen and consult == "done":
            end = max(end, ref_done + rng.randint(5, 30))   # nobody goes home before the consultant answered
        if not active and arrived - end < 0:
            return
        at = lambda m: ago(arrived - m)  # noqa: E731
        disposition = None if active else 2 if admit else 1 if seen and rng.random() > .05 else rng.choice([3, 4]) if seen else None
        add("INP_ERAssessment", AssessmentNo=no, AssessmentDate=at(2), PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=CLINIC, DoctorID=doctor[0],
            AppointmentID=appt, BedID=f"ER-{1 + i % 24:02d}" if triage <= arrived and (i % 5 or not active) else "", ArrivalTime=clock(arrived),
            Remarks="", Status=2 if active else 6, ERStatus=1, ChiefComplaint=rng.choice(COMPLAINTS[level]), IsSmsSent=0,
            DischargeTime=None if active else at(end), ERDepartmentDisposition=disposition, IsDAMA=1 if disposition == 4 else 0,
            SignInDoctorId=doctor[0] if seen and i % 2 else None, SignInTime=at(to_doctor) if seen and i % 2 else None,
            CreatedOn=at(2), EditedOn=None if active else at(end), EditedBy=nurse)
        if triage <= arrived:
            add("HIS_ProgNoteTriageScore", TransactionType=2, TransactionNumber=no, LineItemNo=1, Level=level, ExampleNo=level, Example=f"Level {level}",
                IsCheck=1, CreatedBy=nurse, CreatedOn=at(triage), EditedBy=nurse, EditedOn=at(triage), TriageType=1)
            add("HIS_ProgNoteVitalSign", AppointmentNo=appt, PatientType=PATIENT_TYPE, PatientID=patient, TriageCategory=level, Status=1, CreatedBy=nurse, CreatedOn=at(triage))
        if seen:
            add("HIS_ProgNoteApptEpisodeMapping", PatientType=PATIENT_TYPE, PatientId=patient, AppointmentNo=appt, EpisodeID=appt, Status=1,
                CreatedBy=doctor[2], CreatedOn=at(to_doctor), EditedBy=doctor[2], EditedOn=at(to_doctor))
        if labs != "none" and lab_at <= arrived:
            order, done = LAB[0] + n["lab"], labs == "done" and lab_done <= arrived
            n["lab"] += 1
            add("LAB_OrderMain", OrderNo=order, OrderDate=at(lab_at), PatientType=PATIENT_TYPE, PatientID=patient, ClinicId=CLINIC, DoctorId=doctor[0],
                Status=2 if done else 1, CreatedOn=at(lab_at))
            for line, test in enumerate((1, 2, 4), 1):
                add("LAB_OrderDetail", OrderNo=order, LineItemNo=line, TestID=test, Status=2 if done else 1)
                if done:
                    add("LAB_ResultValueBased", OrderNo=order, OrderLineItemNo=line, LineItemNo=1, TestID=test, ResultValue="13.0", ResultValueFlag="",
                        Status=2, ResultedBy=CLERK, ResultedOn=at(lab_done))
            if done and i % 3 == 0:
                add("HIS_RadReport", InvoiceNo=RADIOLOGY[0] + n["rad"], InvoiceLineItemNo=1, PatientType=PATIENT_TYPE, PatientID=patient, ProcedureID="031001",
                    ResultFindings="No acute finding.", StudyConductedOn=at(lab_at + 10), CreatedOn=at(lab_done), EditedOn=at(lab_done))
                n["rad"] += 1
        if consult != "none" and ref_at <= arrived:
            done = consult == "done" and ref_done <= arrived
            n["referral"] += 1
            add("ER_ReferralDoctorDetail", AssessmentNo=no, LineItemNo=1, PatientType=PATIENT_TYPE, PatientID=patient, ReferralClinic=clinic, ReferralDoctor=specialist,
                ReferringClinic=CLINIC, ReferringDoctor=doctor[0], ReferralStatus=2 if done else 1, ReferralResponseOn=at(ref_done) if done else None,
                Priority=1, ToDateTime=at(ref_at), CreatedBy=doctor[2], CreatedOn=at(ref_at))
        if not admit or decided > arrived:
            return
        request, admission, reservation = REQUESTS[0] + n["request"], ADMISSIONS[0] + n["request"], RESERVATIONS[0] + n["reservation"]
        n["request"] += 1
        approved = (ok_at <= arrived) if approved is None else approved
        bed = (bed_at <= arrived) if bed is None else bed
        bed_time = min(bed_at, arrived)
        surgery = clinic == 101 and rng.random() < .12 if surgery is None else surgery
        add("INP_AdmissionRequest", AdmissionRequestNo=request, AdmissionRequestDate=at(decided), AppointmentNo=appt, ExpectedAdmissionDate=at(decided), PatientType=PATIENT_TYPE,
            PatientID=patient, CompanyID=insurer, AssessmentNo=0, ClinicID=CLINIC, DoctorID=doctor[0], AdmittingClinicID=clinic, AdmittingDoctorID=specialist, RoomCategoryID=1,
            DaysToStay=3, EmergencyAdmissionReq=1, FloorID=2, Diagnosis="Acute appendicitis" if surgery else "Acute illness, for inpatient care",
            TypeOfAdmission="Surgical" if surgery else "Medical", Status=2 if bed else 1, CreatedBy=doctor[2], CreatedOn=at(decided))
        if insurer:
            add("HIS_ApprovalMain", ApprovalNo=APPROVALS[0] + n["approval"], ApprovalDate=at(decided + 2), PatientType=PATIENT_TYPE, PatientID=patient, CompanyID=insurer,
                SubCategoryID=1, DoctorID=specialist, SubmitOn=at(decided + 2), ReceiptOn=at(min(ok_at, arrived)) if approved else None, Status=9 if approved else 67,
                AdmissionRequestNo=request, CreatedOn=at(decided + 2), EditedBy=CLERK, EditedOn=at(decided + 2))
            n["approval"] += 1
        if bed:
            add("INP_Admission", AdmissionNo=admission, AdmissionDate=at(bed_time), AdmissionRequestNo=request, AdmissionType=1, PatientType=PATIENT_TYPE, PatientID=patient,
                ClinicID=clinic, DoctorID=specialist, AdmittingClinicID=clinic, AdmittingDoctorID=specialist, PerformingClinicID=clinic, PerformingDoctorID=specialist,
                CategoryID=1, RoomID=f"{ward}-{1 + i % 9}", BedID=f"B{1 + i % 4}", IsPatientConsentTaken=1, IsPatientAdmittedFromER=1, Status=2, AdmissionStatus=1, CreatedOn=at(bed_time),
                DischargeDate=ago(arrived - moved - 1440 * 3) if arrived - moved > 1440 * 3 else None)
        if surgery:
            n["reservation"] += 1
            start = moved + 30
            # HIS is not always filled in the same way: no OR arrival entered (1), tied by the admission alone (2) or by the booking's time alone (3), a handover received on the way to the OR (4).
            how = 0 if active or not bed else n["reservation"] % 5
            add("INP_OTReservation", OTReservationID=reservation, OTID=1 + i % 3, AdmissionRequestNo=0 if how in (2, 3) else request, AdmissionNo=admission if bed and how != 3 else 0, PatientType=PATIENT_TYPE,
                PatientID=patient, ClinicID=clinic, DoctorID=specialist, PrimaryDoctorID=specialist, OperationDate=Raw(f"CAST({at(start)} AS date)"), TimeStart=clock(arrived - start),
                TimeEnd=clock(arrived - start - 60), Status=1, ArrivedOn=None if active or how == 1 else at(moved), ActualSugeryStartTime=clock(arrived - start) if how == 1 else None, BookedBy=CLERK, BookedOn=at(decided + 5), CreatedOn=at(decided + 5))
            add("INP_OTProcedureMapping", OTReservationID=reservation, LineItemNo=1, ProcedureID="030103")
        if not active and (how == 4 if surgery else i % 9):   # now and then the ward's receiving time was not entered
            received = moved - 5 if surgery else moved
            add("HIS_NursingTransfer", NursingTransferFormId=i + 1, AppointmentNo=appt, PatientType=PATIENT_TYPE, PatientID=patient, TransferDate=Raw(f"CAST({at(moved - 10)} AS date)"),
                TransferTime=clock(arrived - moved + 10), TransferFromUnitID=CLINIC, TransferToUnitID=clinic, TransferBy=nurse, ReceivedBy=NURSES[(i + 1) % 4],
                ReceviedDate=Raw(f"CAST({at(received)} AS date)"), ReceviedTime=clock(arrived - received), Status=2, CreatedOn=at(moved - 10))

    # 65 days of finished visits: the KPI page compares 30 days with the 30 before.
    for d in range(65, -1, -1):
        for _ in range(rng.randint(12, 22)):
            hour = rng.choices(range(24), [2, 1, 1, 1, 1, 2, 3, 4, 6, 7, 8, 8, 7, 7, 7, 7, 8, 9, 10, 10, 9, 7, 5, 3])[0]
            arrived = d * 1440 + hour * 60 + rng.randint(0, 59)
            visit(arrived, False, PATIENTS[0] + rng.randint(0, 369))
    # In the ER now: every kind of wait, some within target and some past it. Patients of their own, so nobody is here twice.
    now = [dict(arrived=4, seen=False), dict(arrived=9, seen=False, waits={"triage": 30}), dict(arrived=22, level=2, seen=False), dict(arrived=26, level=3, seen=False),
           dict(arrived=48, level=4, seen=False), dict(arrived=50, level=3, seen=False), dict(arrived=95, level=5, seen=False),
           dict(arrived=60, level=3, seen=True, labs="waiting", admit=False), dict(arrived=170, level=3, seen=True, labs="waiting", admit=False),
           dict(arrived=90, level=2, seen=True, labs="waiting", admit=False), dict(arrived=200, level=3, seen=True, labs="done", consult="waiting", admit=False),
           dict(arrived=290, level=2, seen=True, labs="done", consult="waiting", admit=False), dict(arrived=240, level=4, seen=True, labs="done", consult="done", admit=False),
           dict(arrived=330, level=2, seen=True, labs="done", admit=True, approved=False, bed=False, waits={"decided": 270}),
           dict(arrived=420, level=3, seen=True, labs="done", admit=True, approved=True, bed=False, waits={"decided": 300}),
           dict(arrived=640, level=2, seen=True, labs="done", admit=True, approved=True, bed=False, waits={"decided": 290}),
           dict(arrived=900, level=3, seen=True, labs="done", admit=True, approved=True, bed=False, waits={"decided": 280}),
           dict(arrived=520, level=2, seen=True, labs="done", admit=True, approved=True, bed=True, waits={"decided": 280}),
           dict(arrived=430, level=2, seen=True, labs="done", admit=True, approved=True, bed=True, surgery=True, waits={"decided": 285})]
    for k, v in enumerate(now):
        visit(active=True, patient=PATIENTS[0] + 370 + k, **{"surgery": False, **v})

    wipe = [f"DELETE FROM dbo.[{t}] WHERE [{c}] BETWEEN {lo} AND {hi}{'' if t == 'HIS_AdaptedMachesterSupport' else f' AND SetupID = {chr(39)}{SETUP}{chr(39)}'};" for t, c, (lo, hi) in OWN]
    head = "USE HISGENX;\nGO\nSET NOCOUNT ON;\n" + "\n".join(wipe) + "\nGO\n"
    # GETDATE() once a batch; batches of 400 rows keep the server's parser quick.
    parts = [f"SET NOCOUNT ON;\nDECLARE @now datetime = (SELECT At FROM #er_now);\n" + "\n".join(rows[k:k + 400]) + "\nGO\n" for k in range(0, len(rows), 400)]
    sentry = ["USE SENTRY;\nGO\nSET NOCOUNT ON;", f"DELETE FROM dbo.SEC_ProjectMemberRole WHERE RoleID = {ER_ROLE};", f"DELETE FROM dbo.SEC_Role WHERE RoleID = {ER_ROLE};",
              "DELETE FROM dbo.SEC_Member WHERE MemberID BETWEEN 5201 AND 5203;",
              f"INSERT INTO dbo.SEC_Role (SetupID, RoleID, RoleName, IsActive) VALUES ('{SETUP}', {ER_ROLE}, 'EMERGENCY PHYSICIANS', 1);"]
    for did, name, member in DOCTORS:
        sentry.append("INSERT INTO dbo.SEC_Member (SetupID, MemberID, MemberName, MemberNameN, LoginName, Email, EmployeeID, IsActive) "
                      f"VALUES ('{SETUP}', {member}, N'{name}', N'{name}', 'doctor{did}', 'doctor{did}@example.test', {did}, 1);")
        sentry.append(f"INSERT INTO dbo.SEC_ProjectMemberRole (SetupID, ProjectID, MemberID, RoleID, IsAllowed) VALUES ('{SETUP}', {PROJECT}, {member}, {ER_ROLE}, 1);")
    return head + "SELECT CAST(GETDATE() AS datetime) AS At INTO #er_now;\nGO\n" + "".join(parts) + "\n".join(sentry) + "\nGO\n"
