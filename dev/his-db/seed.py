"""
Test data for the dev HIS database. Made up: no real patients, doctors or staff.

Dates are relative to the day the database is created (GETDATE()), so the data always looks current.
Every NOT NULL column the data below does not set gets a neutral value for its type (0, '', today), so
the rows fit the real HIS tables as they are.

SetupID DEV001, ProjectID 15: put these in His:SetupId / His:ProjectId.
"""
import random
import re

SETUP = "DEV001"
PROJECT = 15
PATIENT_TYPE = 1


class Raw(str):
    """A SQL expression, written as is."""


def day(offset: int, hh: int = 0, mm: int = 0) -> Raw:
    """A date and time `offset` days from today."""
    return Raw(f"DATEADD(minute, {hh * 60 + mm}, DATEADD(day, {offset}, CAST(CAST(GETDATE() AS date) AS datetime)))")


# ── Table structure, read from the HIS DDL ────────────────────────────────────────────────────────────────

COL = re.compile(r"^\s*\[(\w+)\]\s+(?:\[(\w+)\]\.)?\[?(\w+)\]?(\([^)]*\))?(\s+IDENTITY\([^)]*\))?.*?(NOT NULL|NULL)", re.I)
COMPUTED = re.compile(r"^\s*\[(\w+)\]\s+AS\s", re.I)
NUMERIC = {"int", "bigint", "smallint", "tinyint", "bit", "float", "real", "decimal", "numeric", "money", "smallmoney"}
TEXT = {"char", "varchar", "nchar", "nvarchar", "text", "ntext", "xml", "sysname"}
DATES = {"date", "datetime", "datetime2", "smalldatetime", "datetimeoffset"}


class Table:
    def __init__(self, name: str, ddl: str, defaults: list[str]):
        self.name = name
        self.cols: dict[str, tuple[str, bool, bool]] = {}   # lower name -> (type, not_null, identity)
        self.names: dict[str, str] = {}
        body = ddl[ddl.index("(") + 1:]
        for line in body.split("\n"):
            if COMPUTED.match(line):
                continue
            m = COL.match(line)
            if not m:
                continue
            col, typ = m.group(1), m.group(3).lower()
            self.cols[col.lower()] = (typ, m.group(6).upper() == "NOT NULL", bool(m.group(5)))
            self.names[col.lower()] = col
        self.has_default = set()
        for d in defaults:
            m = re.search(r"FOR\s+\[(\w+)\]", d, re.I)
            if m:
                self.has_default.add(m.group(1).lower())

    @staticmethod
    def filler(typ: str):
        if typ in NUMERIC:
            return 0
        if typ in DATES:
            return day(0)
        if typ == "time":
            return Raw("'00:00'")
        if typ == "uniqueidentifier":
            return Raw("NEWID()")
        if typ in ("varbinary", "binary", "image"):
            return Raw("0x")
        return ""

    def literal(self, col: str, v) -> str:
        typ = self.cols[col][0]
        if v is None:
            return "NULL"
        if isinstance(v, Raw):
            return str(v)
        if isinstance(v, bool):
            return "1" if v else "0"
        if isinstance(v, (int, float)):
            return f"'{v}'" if typ in TEXT else str(v)
        if typ in NUMERIC:
            raise ValueError(f"{self.name}.{self.names[col]} is {typ}, not text: {v!r}")
        s = str(v).replace("'", "''")
        return f"N'{s}'" if typ.startswith("n") else f"'{s}'"

    def insert(self, values: dict) -> str:
        vals = {k.lower(): v for k, v in values.items()}
        unknown = [k for k in vals if k not in self.cols]
        if unknown:
            raise ValueError(f"{self.name} has no column {unknown}")
        out = dict(vals)
        for c, (typ, not_null, ident) in self.cols.items():
            if c in out or ident or not not_null or c in self.has_default or typ in ("timestamp", "rowversion"):
                continue
            out[c] = self.filler(typ)
        identity = any(self.cols[c][2] for c in out)
        cols = ", ".join(f"[{self.names[c]}]" for c in out)
        row = ", ".join(self.literal(c, v) for c, v in out.items())
        sql = f"INSERT INTO dbo.[{self.name}] ({cols}) VALUES ({row});"
        if identity:
            sql = f"SET IDENTITY_INSERT dbo.[{self.name}] ON; {sql} SET IDENTITY_INSERT dbo.[{self.name}] OFF;"
        return sql


# ── The data ──────────────────────────────────────────────────────────────────────────────────────────────

SPECIALITIES = {1: "General Surgery", 2: "Orthopaedics", 3: "Obstetrics and Gynaecology", 4: "ENT", 5: "Urology", 6: "Anaesthesia", 7: "Paediatrics"}
CLINICS = {101: "General Surgery Clinic", 102: "Orthopaedic Clinic", 103: "OB/GYN Clinic", 104: "ENT Clinic", 105: "Urology Clinic", 106: "Anaesthesia Clinic", 107: "Paediatrics Clinic"}
THEATRES = {1: "OR 1", 2: "OR 2", 3: "OR 3"}

# DoctorID, name, speciality, clinic, member id, active, dummy, weight (how often they raise requests)
DOCTORS = [
    (1001, "Dr. Sara Malik", 1, 101, 5001, True, False, 9),
    (1002, "Dr. Omar Haddad", 2, 102, 5002, True, False, 7),
    (1003, "Dr. Lina Farouk", 3, 103, 5003, True, False, 8),
    (1004, "Dr. Yusuf Rahman", 4, 104, 5004, True, False, 4),
    (1005, "Dr. Hana Saleh", 5, 105, 5005, True, False, 5),
    (1006, "Dr. Karim Nasser", 1, 101, 5006, True, False, 3),
    (1007, "Dr. Retired Example", 2, 102, 5007, False, False, 2),
    (1008, "Dr. Noor Physician", 7, 107, 5008, True, False, 0),           # medical admissions only: left out of the doctor list          # inactive: left out of the doctor list
    (1090, "General Surgery Clinic (billing)", 1, 101, 0, True, True, 2),  # HIS dummy doctor: left out of the doctor list
]
ANAESTHETISTS = [(1101, "Dr. Maya Aziz", 6, 106, 5101), (1102, "Dr. Faisal Qureshi", 6, 106, 5102)]
NURSES = [(6001, "Nurse Aisha Noor"), (6002, "Nurse John Mathew"), (6003, "Nurse Mariam Ali"), (6004, "Nurse Grace Thomas")]
STAFF_USER = (7001, "Front Desk Clerk")

PROCEDURES = [
    ("030101", "Laparoscopic cholecystectomy", 1), ("030102", "Inguinal hernia repair", 1), ("030103", "Appendectomy", 1),
    ("030201", "Total knee replacement", 2), ("030202", "Arthroscopic meniscectomy", 2),
    ("030301", "Caesarean section", 3), ("030302", "Hysterectomy", 3),
    ("030401", "Tonsillectomy", 4), ("030402", "Septoplasty", 4),
    ("030501", "TURP", 5), ("030502", "Ureteroscopy", 5),
]
# Procedure categories (HIS_ProcedureCategory). Surgical procedures are in "Surgical Operations"; the app shows only those.
PROCEDURE_CATEGORIES = {"02": "Laboratory", "03": "Radiology", "05": "Procedures", "07": "Surgical Operations"}
# Items booked with a surgery that are not surgical procedures: the app leaves them out of the procedure lists.
OTHER_PROCEDURES = [("050101", "General anaesthesia", "05"), ("030901", "Intra-operative X-ray", "03")]

FIRST = ["Ahmed", "Fatima", "Ali", "Noura", "Khalid", "Reem", "Hassan", "Mona", "Tariq", "Dana", "Samir", "Huda", "Rami", "Laila", "Bilal",
         "Salma", "Fahad", "Yara", "Nabil", "Rania"]
LAST = ["Example", "Sample", "Test", "Demo", "Placeholder"]

LAB_TESTS = [  # TestID, code, name, unit, low, high, normal range, post-op shift
    (1, "HB", "Haemoglobin", "g/dL", 12.0, 16.0, (12.5, 15.0), -2.2),
    (2, "WBC", "White cell count", "x10^9/L", 4.0, 11.0, (5.0, 9.0), 3.5),
    (3, "PLT", "Platelets", "x10^9/L", 150, 400, (180, 320), -30),
    (4, "CREAT", "Creatinine", "umol/L", 60, 110, (65, 95), 12),
    (5, "UREA", "Urea", "mmol/L", 2.5, 7.8, (3.0, 6.5), 1.2),
    (6, "NA", "Sodium", "mmol/L", 135, 145, (136, 144), -2.0),
    (7, "K", "Potassium", "mmol/L", 3.5, 5.1, (3.8, 4.6), 0.2),
    (8, "GLU", "Glucose (random)", "mmol/L", 3.9, 7.8, (4.5, 7.0), 1.5),
]


HISTO_TEST = 9
EVAL_RESULTS = {1: "Fit for anaesthesia", 2: "Fit with precautions", 3: "Not fit, deferred"}
ANAESTHESIA_CLINIC_OT = 999
REASON_TYPE = 9   # made up: the real parameter type of the OR cancel and reschedule reasons is to be confirmed with the HIS team
REASONS = {1: "Pre-op labs not done", 2: "Anaesthesia assessment pending", 3: "Patient not fit for surgery", 4: "Consent not signed",
           5: "Surgeon unavailable", 6: "OR not available", 7: "Patient request", 8: "Emergency case took the slot"}
PRE_OP_REASONS = [1, 2, 4]
OTHER_REASONS = [3, 5, 6, 7, 8]
# Extra cases that always exist, so the dashboard has something to show on any day: surgery day relative to today.
FORCED_DAYS = [0, 0, 1, 1, 1, 2, -1, -1, -2, -2, -3, -1, -2, -3]


def hews(line: int, post: bool, op_day: int, case: int) -> int:
    """HEWS 1-4 after surgery; in every other recent case it climbs after surgery, so the dashboard has a patient to flag."""
    if not post:
        return 0
    if op_day >= -3 and case % 2 == 0:
        return {3: 3, 4: 5, 5: 7}[line]
    return 1 + (case + line) % 4


def hm(minutes: int) -> str:
    """HIS keeps OR times as text, hh:mm."""
    h, m = divmod(minutes, 60)
    return f"{h:02d}:{m:02d}"


def build(tables: dict[str, str], defaults: dict[str, list[str]]) -> str:
    T = {n.lower(): Table(re.search(r"\[dbo\]\.\[(\w+)\]", ddl).group(1), ddl, defaults.get(n, [])) for n, ddl in tables.items()}
    rows: list[str] = []
    rng = random.Random(15)
    rng2 = random.Random(26)       # for the data the dashboard needs: the first 60 cases keep the data they had before
    specimen_no, histo_order = 1, 880001

    def add(table: str, **v):
        t = T[table.lower()]
        given = {k.lower() for k in v}
        full: dict = {}
        if "setupid" in t.cols:
            full[t.names["setupid"]] = SETUP
        if "projectid" in t.cols and "projectid" not in given:
            full[t.names["projectid"]] = PROJECT
        if "createdby" in t.cols and "createdby" not in given:
            full["CreatedBy"] = STAFF_USER[0]
        if "createdon" in t.cols and "createdon" not in given:
            full["CreatedOn"] = day(-60)
        if "isactive" in t.cols and "isactive" not in given:
            full["IsActive"] = 1
        full.update(v)
        rows.append(t.insert(full))

    def try_add(table: str, **v) -> bool:
        """Insert only the columns that exist on the HIS table. Skip when the table is absent from the schema build."""
        key = table.lower()
        if key not in T:
            return False
        t = T[key]
        known = {k: val for k, val in v.items() if k.lower() in t.cols}
        if not known:
            return False
        add(table, **known)
        return True

    # ── Masters ──
    for code, name in SPECIALITIES.items():
        add("STP_Parameter", ParameterGroup=1, ParameterType=10, ParameterCode=code, Description=name, DescriptionN=name)
    for cid, name in CLINICS.items():
        add("HIS_Clinic", ClinicID=cid, ClinicDescription=name, ClinicDescriptionN=name, GroupID=1)
    for otid, name in THEATRES.items():
        add("INP_OTMain", OTID=otid, BuildingID=1, FloorID=2, Description=name, DescriptionN=name, OTtype=1)
    for cat, name in PROCEDURE_CATEGORIES.items():
        add("HIS_ProcedureCategory", CategoryID=cat, CategoryDescription=name, CategoryDescriptionN=name, Alias=name[:30])
    for pid, name, spec in PROCEDURES:
        add("HIS_Procedure", ProcedureID=pid, ProcedureName=name, ProcedureNameN=name, CategoryID="07", GroupID=spec, SubGroupID=1,
            Price=5000, IsInpatient=1)
    for pid, name, cat in OTHER_PROCEDURES:
        add("HIS_Procedure", ProcedureID=pid, ProcedureName=name, ProcedureNameN=name, CategoryID=cat, GroupID=0, SubGroupID=1,
            Price=500, IsInpatient=1)
    for tid, code, name, _unit, _lo, _hi, _n, _s in LAB_TESTS:
        add("LAB_TestMain", TestID=tid, TestCode=code, Description=name, TestSequence=tid, ModuleID=1, ResultTypeID=1, TemplateID=0,
            NumberOfDecimal=1, IsReferenceRangeAvailable=1, SectionID=1, SiteID=1, SpecimenID=1)

    add("LAB_TestMain", TestID=HISTO_TEST, TestCode="HISTO", Description="Histopathology", TestSequence=HISTO_TEST, ModuleID=2, ResultTypeID=2,
        TemplateID=1, NumberOfDecimal=0, IsReferenceRangeAvailable=0, SectionID=2, SiteID=1, SpecimenID=2)
    for code, name in REASONS.items():
        add("STP_Parameter", ParameterGroup=1, ParameterType=REASON_TYPE, ParameterCode=code, Description=name, DescriptionN=name)
    # Anaesthesia evaluation results (His_PreAnesthesiaII.EvaluationResult): HIS parameter group 1, type 143. Labels made up.
    for code, name in EVAL_RESULTS.items():
        add("STP_Parameter", ParameterGroup=1, ParameterType=143, ParameterCode=code, Description=name, DescriptionN=name)
    # HIS books the anaesthesia evaluation as a reservation in this pseudo-theatre (as INP_GetORJourneySummary reads it).
    add("INP_OTMain", OTID=ANAESTHESIA_CLINIC_OT, BuildingID=1, FloorID=1, Description="Anaesthesia clinic", DescriptionN="Anaesthesia clinic", OTtype=2)

    everyone = DOCTORS + [(a[0], a[1], a[2], a[3], a[4], True, False, 0) for a in ANAESTHETISTS]
    NAMES = {d[0]: d[1] for d in everyone}
    member_of = {d[0]: d[4] for d in everyone}  # CreatedBy/EditedBy columns hold the user (SEC_Member) id, not the DoctorID
    for did, name, spec, clinic, member, active, dummy, _w in everyone:
        alias = name.split()[-1]
        add("HIS_Doctor", DoctorID=did, MemberID=member, DoctorName=name, DoctorNameN=name, Alias=alias, AliasN=alias,
            IsDoctorDummy=1 if dummy else 0, IsActive=1 if active else 0, EmailInternal=f"doctor{did}@example.test")
        add("HIS_DoctorSpeciality", DoctorID=did, SpecialityID=spec)
        add("HIS_DoctorClinic", DoctorID=did, ClinicID=clinic, IsDefaultClinic=1)

    # ── Patients (made up) ──
    patients = []
    for i in range(40):
        pid = 300001 + i
        add("HIS_Patient", PatientType=PATIENT_TYPE, PatientID=pid, RegistrationDate=day(-400 + i), FirstName=FIRST[i % len(FIRST)],
            MiddleName="", LastName=LAST[i % len(LAST)], Gender=1 if i % 2 == 0 else 2, DateofBirth=day(-365 * (25 + i % 45)), Status=1)
        patients.append(pid)

    # ── Medical admissions (no operation, so no OR booking or reservation): the OR Tracker leaves them out everywhere ──
    for i in range(14):
        did, clinic = (1008, 107) if i < 10 else (1001, 101)   # mostly the physician; a few of a surgeon's patients admitted for treatment
        req_day, rno = -rng2.randint(0, 20), 2026500001 + i
        add("INP_AdmissionRequest", AdmissionRequestNo=rno, AdmissionRequestDate=day(req_day, 11), AppointmentNo=450000 + i,
            ExpectedAdmissionDate=day(req_day, 14), PatientType=PATIENT_TYPE, PatientID=patients[(i * 7) % len(patients)], ClinicID=clinic,
            DoctorID=did, AdmittingClinicID=clinic, AdmittingDoctorID=did, RoomCategoryID=1, DaysToStay=3, EmergencyAdmissionReq=0, FloorID=3,
            Diagnosis="Community-acquired pneumonia", PlanofCare="IV antibiotics", MainLineOfTreatement="Medical management",
            TypeOfAdmission="Medical", Status=2 if i % 3 else 1, IsAnesthesiaReferred=0)
        if i % 3:
            add("INP_Admission", AdmissionNo=950001 + i, AdmissionDate=day(req_day, 15), AdmissionRequestNo=rno, AdmissionType=1,
                PatientType=PATIENT_TYPE, PatientID=patients[(i * 7) % len(patients)], ClinicID=clinic, DoctorID=did, AdmittingClinicID=clinic,
                AdmittingDoctorID=did, PerformingClinicID=clinic, PerformingDoctorID=did, CategoryID=1, RoomID="PAED-3", BedID=f"B{i}",
                Status=2, AdmissionStatus=1, IsPatientConsentTaken=1)

    # ── Admission requests, admissions, OR bookings, reservations, and what happens around each surgery ──
    surgeons = [d for d in DOCTORS for _ in range(d[7])]
    procs_by_spec: dict[int, list[str]] = {}
    for pid_, _name, spec in PROCEDURES:
        procs_by_spec.setdefault(spec, []).append(pid_)

    req_no, adm_no, book_no, res_no, lab_order = 2026000001, 900001, 50001, 70001, 800001
    for i in range(60 + len(FORCED_DAYS)):
        forced = FORCED_DAYS[i - 60] if i >= 60 else None
        doc = rng.choice(surgeons)
        did, spec, clinic = doc[0], doc[2], doc[3]
        patient = patients[i % len(patients)]
        req_day = -rng.randint(0, 44)
        emergency = rng.random() < 0.15
        expected = req_day if emergency else req_day + rng.randint(1, 7)
        r = rng.random()
        status = 4 if r < 0.12 else (1 if expected >= 0 or r < 0.30 else 2)   # 1 requested, 2 admitted, 4 cancelled
        if forced is not None:
            doc, emergency, req_day = DOCTORS[i % 3], False, forced - rng2.randint(3, 5)
            did, spec, clinic = doc[0], doc[2], doc[3]
            expected, status = forced - 1, (2 if forced < 0 else 1)
        anaesthetist = rng.choice(ANAESTHETISTS)[0]
        add("INP_AdmissionRequest", AdmissionRequestNo=req_no, AdmissionRequestDate=day(req_day, 9 + i % 8, 15), AppointmentNo=400000 + i,
            ExpectedAdmissionDate=day(expected, 8), PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did,
            AdmittingClinicID=clinic, AdmittingDoctorID=did, RoomCategoryID=1, DaysToStay=rng.choice([1, 2, 3, 5]),
            EmergencyAdmissionReq=1 if emergency else 0, FloorID=2, Diagnosis="Planned surgery", PlanofCare="Surgery",
            MainLineOfTreatement="Operative management", TypeOfAdmission="Surgical",
            PreOperativeOrders="CBC, creatinine, urea, electrolytes, glucose",
            PastMedicalHistory="Hypertension" if i % 3 == 0 else "None significant",
            PastSurgicalHistory="Appendectomy (2012)" if i % 5 == 0 else "None",
            OtherRiskFactors="Anticoagulant" if emergency else "", EstimatedCost=rng.choice([8000, 12000, 18000, 25000]),
            Status=status, IsAnesthesiaReferred=1)

        admitted = status == 2
        this_adm = adm_no if admitted else 0
        if admitted:
            add("INP_Admission", AdmissionNo=adm_no, AdmissionDate=day(expected, 8, 30), AdmissionRequestNo=req_no, AdmissionType=1,
                PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did, AdmittingClinicID=clinic, AdmittingDoctorID=did,
                PerformingClinicID=clinic, PerformingDoctorID=did, CategoryID=1, RoomID=("STAY ROOM" if i % 5 == 0 else f"W2-{200 + i}"), BedID=("" if i % 7 == 0 else f"B{1 + i % 4}"),
                DischargeDate=day(expected + 3, 12) if expected + 3 < 0 else None, Status=2, AdmissionStatus=1, IsPatientConsentTaken=1)
            adm_no += 1
        if status == 4:
            req_no += 1
            continue

        proc_ids = rng.sample(procs_by_spec[spec], k=min(len(procs_by_spec[spec]), rng.choice([1, 1, 2])))
        op_day = expected + (0 if emergency else 1)
        done = admitted and op_day < 0
        cancelled = (not done) and rng.random() < 0.1 and forced is None
        # Some upcoming requests have no confirmed reservation yet (booking status 79, requested).
        unconfirmed = op_day >= 0 and not cancelled and (rng2.random() < 0.3 if forced is None else i - 60 in (1, 4))
        rescheduled = not done and not unconfirmed and not cancelled and rng2.random() < 0.3
        past_resched = done and rng2.random() < 0.15
        start_h = rng.choice([8, 9, 10, 11, 13, 14])
        dur = rng.choice([60, 90, 120, 150])
        add("INP_OTBookingRequest", OTBookingRequestNo=book_no, AdmissionRequestNo=req_no, PatientType=PATIENT_TYPE, PatientID=patient,
            RequestDate=day(req_day, 10), DoctorID=did, SurgeryPriority=1 if emergency else 2, PlannedSurgeryDateTime=day(op_day, start_h),
            AssistanceDoctorIDs="", Remarks="", Status=4 if cancelled else (79 if unconfirmed else 42))

        if (admitted or op_day >= 0) and not unconfirmed:
            late = rng.choice([0, 0, 10, 25, 40])
            s_start = start_h * 60 + late
            s_end = s_start + dur + rng.choice([-15, 0, 10, 30])
            add("INP_OTReservation", OTReservationID=res_no, OTReservationDate=day(req_day + 1, 11), OTReservationDateN="",
                OTID=rng.choice(list(THEATRES)), AdmissionRequestNo=req_no, AdmissionNo=this_adm, PrimaryDoctorID=did,
                PatientType=PATIENT_TYPE, PatientID=patient, PatientStatusType=43 if done else 42, ClinicID=clinic, DoctorID=did,
                OperationDate=day(op_day), OperationType=1, EndDate=day(op_day), TimeStart=hm(start_h * 60), TimeEnd=hm(start_h * 60 + dur),
                ActualSugeryStartTime=hm(s_start) if done else None, ActualSurgeryEndTime=hm(s_end) if done else None,
                AnesthesiaStartTime=hm(s_start - 15) if done else None, AnesthesiaEndTime=hm(s_end + 10) if done else None,
                AnesthesiaType=(anes_type := rng.choice([1, 1, 2]) if done else None), ASA=rng.choice(["1", "2", "2", "3"]), ReservationStatus=2 if done else 1,
                BookedBy=STAFF_USER[0], BookedOn=day(req_day + 1, 11), ConfirmedBy=STAFF_USER[0], ConfirmedOn=day(req_day + 1, 12),
                ArrivedOn=day(op_day, start_h - 1) if done else None, Remarks="", Status=4 if cancelled else 2, OTBookingRequestNo=book_no,
                RescheduledBy=STAFF_USER[0] if rescheduled or past_resched else None,
                RescheduledOn=day(-rng2.randint(1, 20), 15) if rescheduled or past_resched else None)
            if cancelled or rescheduled or past_resched:
                code = rng2.choice(PRE_OP_REASONS if rng2.random() < 0.45 else OTHER_REASONS)
                add("INP_OTReservationReason", ReservationNo=res_no, ParameterType=REASON_TYPE, ParameterCode=code)
                add("INP_OTReservationReasonLog", ReservationNo=res_no, LineItemNo=1, ParameterType=REASON_TYPE, ParameterCode=code)
            # What is ready before surgery: the pre-anaesthesia assessment and the pre-op checklist (not all of it, as in a real ward)
            ready = 1.0 if done else 0.6
            if rng2.random() < ready:
                add("His_PreAnesthesiaI", OTReservationID=res_no,
                    Allergies="Penicillin rash" if i % 4 == 0 else "None known",
                    CurrentMedication="Amlodipine 5 mg" if i % 3 == 0 else "",
                    PreviousAnesthesia="Uneventful GA" if i % 5 == 0 else "None",
                    LabResults="CBC and chemistry within limits", ECG="Normal sinus rhythm", CXR="Clear", Echo="Not indicated")
                # The evaluation: half on an anaesthesia-clinic reservation (OTID 999) of the same request, as HIS keeps it,
                # half on the surgery's own reservation. Done surgeries have a result; some coming ones are still waiting on it.
                eval_res = res_no
                if i % 2 == 0:
                    eval_res = 79001 + i
                    add("INP_OTReservation", OTReservationID=eval_res, OTReservationDate=day(op_day - 3, 9), OTReservationDateN="",
                        OTID=ANAESTHESIA_CLINIC_OT, AdmissionRequestNo=req_no, AdmissionNo=this_adm, PrimaryDoctorID=anaesthetist,
                        PatientType=PATIENT_TYPE, PatientID=patient, PatientStatusType=42, ClinicID=106, DoctorID=anaesthetist,
                        OperationDate=day(op_day - 2), OperationType=1, EndDate=day(op_day - 2), TimeStart="10:00", TimeEnd="10:30",
                        ReservationStatus=1, BookedBy=STAFF_USER[0], BookedOn=day(op_day - 3, 9), Remarks="", Status=2)
                result = 1 if done else (rng2.choice([1, 1, 2]) if rng2.random() < 0.7 else None)
                add("His_PreAnesthesiaII", OTReservationID=eval_res, ASAPhysicalStatus=f"ASA {rng2.choice([1, 2, 2, 3])}",
                    Evalutor=NAMES[anaesthetist], EvaluatorDate1=day(op_day - 2, 10, 15), Evaluator2="",
                    EvaluatorComment1="Airway Mallampati II, neck mobility normal" if result else "Awaiting ECG review",
                    EvaluationResult=result, AnesthesiaConsentFormTaken=1 if result else 0, HighRiskConsentFormTaken=0,
                    IsActive=1, CreateBy=member_of[anaesthetist], CreatedOn=day(op_day - 2, 10, 15))
            if rng2.random() < ready:
                for n in (1, 2, 3):
                    add("HIS_PreOperativeCheckList", OTReservationID=res_no, LineItemID=n, Comments="", IsYes=1, EndorsedBy=NURSES[i % 4][0],
                        EndorsedOn=day(op_day - 1, 18), ReceivedBy=NURSES[(i + 2) % 4][0], ReceivedOn=day(op_day, 7))
            if done and rng2.random() < 0.5:
                add("INP_OTSpecimen", LineItemNo=specimen_no, Specimen=rng2.choice(["Gallbladder", "Appendix", "Hernia sac", "Tissue biopsy"]),
                    OTID=1, OTReservationID=res_no, Status=1)
                specimen_no += 1
                back = rng2.random() < 0.6
                add("LAB_OrderMain", OrderNo=histo_order, OrderDate=day(op_day, 16), PatientType=PATIENT_TYPE, PatientID=patient,
                    ClinicId=clinic, DoctorId=did, AdmissionNo=this_adm, Status=2)
                add("LAB_OrderDetail", OrderNo=histo_order, LineItemNo=1, TestID=HISTO_TEST, Status=2)
                add("LAB_ResultTextBased", OrderNo=histo_order, OrderLineItemNo=1, LineItemNo=1, TestID=HISTO_TEST, TemplateID=1,
                    ResultData="Benign tissue, no malignancy seen." if back else "", HistopathBarcodeNo=f"HP{histo_order}", Status=2 if back else 1,
                    ResultedBy=STAFF_USER[0] if back else None, ResultedOn=day(op_day + 3, 11) if back else None,
                    VerifiedBy=STAFF_USER[0] if back else None, VerifiedOn=day(op_day + 3, 12) if back else None)
                histo_order += 1
            if not done and rng2.random() < 0.7:
                # Pre-op labs for a coming surgery: ordered the day before; most are resulted, some are still waiting
                resulted = rng2.random() < 0.6
                add("LAB_OrderMain", OrderNo=lab_order, OrderDate=day(op_day - 1, 7), PatientType=PATIENT_TYPE, PatientID=patient,
                    ClinicId=clinic, DoctorId=did, AdmissionNo=this_adm, Status=2 if resulted else 1)
                for n, (tid, _c, _n, unit, lo, hi, (nlo, nhi), _s) in enumerate(LAB_TESTS, 1):
                    add("LAB_OrderDetail", OrderNo=lab_order, LineItemNo=n, TestID=tid, Status=2 if resulted else 1,
                        SampleCollectedBy=NURSES[n % 4][0], SampleCollectedOn=day(op_day - 1, 7, 20))
                    if resulted:
                        v = rng2.uniform(nlo, nhi)
                        add("LAB_ResultValueBased", OrderNo=lab_order, OrderLineItemNo=n, LineItemNo=1, TestID=tid, ResultValue=f"{v:.1f}",
                            ReferenceRange=f"{lo} - {hi} {unit}"[:30], ResultValueFlag="", Status=2, ResultedBy=STAFF_USER[0],
                            ResultedOn=day(op_day - 1, 9), VerifiedBy=STAFF_USER[0], VerifiedOn=day(op_day - 1, 9, 30),
                            ReviewedBy=did, ReviewedOn=day(op_day - 1, 10))
                lab_order += 1
            # Every other surgery also has non-surgical items booked with it, first in line, as some HIS users enter them.
            booked = ([OTHER_PROCEDURES[i % 2][0]] if i % 2 == 0 else []) + list(proc_ids)
            for n, p in enumerate(booked, 1):
                add("INP_OTProcedureMapping", OTReservationID=res_no, LineItemNo=n, ProcedureID=p, Remarks="")
            for n, (staff, typ) in enumerate([(did, 1), (anaesthetist, 2), (NURSES[i % 4][0], 3), (NURSES[(i + 1) % 4][0], 4)], 1):
                add("INP_OTMedicalStaffDetail", OTReservationID=res_no, LineItemNo=n, MedicalStaffID=staff, MedicalStaffType=typ)

            if done:
                nurse = rng.choice(NURSES)[0]
                recovery_nurse = NURSES[(i + 2) % 4][0]
                # The surgeon's operative report (the post-operative note): some very recent surgeries are still waiting on it.
                if not (op_day >= -3 and rng2.random() < 0.5):
                  add("HIS_OperationalReport", ReservationNo=res_no, PatientID=patient, AdmissionID=this_adm, SurgeryDate=day(op_day),
                    CreatedBy=member_of[did], CreatedOn=day(op_day, (s_end // 60 + 1) % 24, 30),
                    PreOpDiagnosis="As on the admission request", PostOpDiagnosis="As pre-op", Surgeon=NAMES[did], Assistant="", Anasthetist=NAMES[anaesthetist],
                    Operation=", ".join(proc_ids), Inasion="Standard", Finding="As expected", SurgeryProcedure="Completed without event",
                    PostOpInstruction="Routine post-op care", ComplicationDetail="None", BloodLossDetail=f"{rng.choice([50, 100, 150, 300])} ml",
                    ScrubNurse=NURSES[i % 4][1], CirculatingNurse=NURSES[(i + 1) % 4][1])
                # Full journey clinical forms (issue #4), with the HIS tables' real columns.
                spinal = anes_type == 2
                t_out = (s_end // 60 + 1) % 24
                for n, code in enumerate((1, 2, 3), 1):
                    add("INP_SurgicalSafetyCheckList", OTReservationID=res_no, ParameterType=1, ParameterCode=code, Status=1, Remark="",
                        CreatedBy=member_of[did], CreatedOn=day(op_day, start_h - 1), DoctorVerifyOn=day(op_day, start_h - 1), DoctorVerifyBy=member_of[did],
                        AnesthtistVerifyOn=day(op_day, start_h - 1, 10), AnesthtistVerifyBy=member_of[anaesthetist])
                # Consents: Status 2 = signed (EditedBy/EditedOn are the signature, as EMR_SignConsentDetail sets them)
                for n, (consent, by, mins) in enumerate([(1, member_of[did], 0), (2, member_of[anaesthetist], 10)], 1):
                    add("EMR_ConsentFormLog", PatientID=patient, TransactionNo=res_no * 10 + n, ConsentID=consent,
                        FilePath=f"/consents/{res_no}-{consent}.pdf", ConsentType="Surgical" if consent == 1 else "Anaesthesia",
                        CreatedBy=by, CreatedOn=day(op_day - 1, 16, mins), EditedBy=by, EditedOn=day(op_day - 1, 16, mins + 5), Status=2)
                add("INP_AnesthesiaCarePlan", OTReservationID=res_no, LineItemNo=1, AdmissionNo=this_adm, AdmissionRequestNo=req_no,
                    PatientID=patient, AnesthesiaCarePlanDate=day(op_day - 1), AnesthesiaCarePlanTime="15:00", ASAStatus=2, ASAModifier=0,
                    AnesthesiaPlan="Spinal anaesthesia; multimodal analgesia" if spinal else "GA with endotracheal tube; multimodal analgesia",
                    AdministrationMethods="IV induction" if not spinal else "Intrathecal", PreAnesthesiaMedication="None",
                    MonitoringPlan="Standard ASA monitoring", PostAnaesthesiaCarePlan="PACU, then ward", Status=1,
                    CreatedBy=member_of[anaesthetist], CreatedOn=day(op_day - 1, 15))
                add("HIS_AnestheticTechnique", OTReservationID=res_no, IsGa=0 if spinal else 1, IsPreO2=0 if spinal else 1,
                    IsIntravenous=0 if spinal else 1, IsSAB=1 if spinal else 0,
                    IsLocal=1 if spinal else 0, LocalAnaesthetic="Bupivacaine 0.5%" if spinal else "",
                    IsNarcotic=1, Narcotic="Fentanyl", IsAdditive=1 if spinal else 0, Additive="Morphine 0.1 mg" if spinal else "",
                    IsActive=1, CreatedBy=member_of[anaesthetist], CreatedOn=day(op_day, start_h))
                for reading_n, (mins, rtype, rval, unit) in enumerate([
                    (s_start - 10, "BP", "128/78", "mmHg"), (s_start + 20, "HR", "74", "bpm"),
                    (s_start + 40, "SpO2", "99", "%"), (s_end - 5, "BP", "118/70", "mmHg"),
                ], 1):
                    add("INP_IntraOpAnesthesia", OTReservationID=res_no, LineItemNo=reading_n, Time=hm(mins), SheetType=1,
                        ReadingType=rtype, ReadingValue=rval, Unit=unit, Createdby=member_of[anaesthetist], CreatedOn=day(op_day, (mins // 60) % 24, mins % 60))
                add("His_POSTOPAnestethologistNotes", OTReservationID=res_no,
                    AnestethologistNotes="Stable emergence. Pain controlled. Transferred to PACU.", IsActive=1,
                    CreatedOn=day(op_day, (s_end // 60) % 24, s_end % 60), CreatedBy=member_of[anaesthetist])
                add("INP_NursingOperativeReport", OTReservationID=res_no, Comments="Counts correct. Patient transferred to recovery.",
                    IsSpongesCorrectFirst=1, IsSpongesCorrectSecond=1, IsSpongesCorrectThird=1,
                    IsNeedlesCorrectFirst=1, IsNeedlesCorrectSecond=1, IsNeedlesCorrectThird=1, WoundClass=1,
                    ScrubNurseID=NURSES[i % 4][0], CirculatingNurseID=NURSES[(i + 1) % 4][0], RecoveryNurseId=recovery_nurse,
                    AnesthetistID=anaesthetist, Transferred_Ward=1, Status=1, CreatedBy=NURSES[i % 4][0], CreatedOn=day(op_day, t_out))
                if rng2.random() < 0.25:
                    add("INP_ImplantDetail", OTReservationID=res_no, LineItemNo=1, Barcode=f"LOT{res_no}",
                        Description="Mesh / implant as per procedure", Quantity=1,
                        ScrubNurse=NURSES[i % 4][0], CirculatingNurse=NURSES[(i + 1) % 4][0], Createdby=NURSES[i % 4][0], CreatedOn=day(op_day, t_out))
                # Aldrete: five criteria (ScoreTypeID 1-5) per assessment (LineItemNo); on arrival 8, at discharge 10
                for round_n, (mins, scores) in enumerate([(0, (2, 2, 2, 1, 1)), (45, (2, 2, 2, 2, 2))], 1):
                    for score_type, score in enumerate(scores, 1):
                        add("INP_RecoveryRoomAldreteScore", OTReservationID=res_no, ScoreTypeID=score_type, LineItemNo=round_n,
                            Time=hm(s_end + 15 + mins), Score=score, Status=1, CreatedBy=recovery_nurse,
                            CreatedOn=day(op_day, ((s_end + 15 + mins) // 60) % 24, (s_end + 15 + mins) % 60))
                add("INP_RecoveryRoomAirwayOxygenTherapy", OTReservationID=res_no, LineItemNo=1, AirwayTypeID=1,
                    AirwayIn=hm(s_end + 15), AirwayOut=hm(s_end + 30), OxygenTherapyRouteID=1, LMin=2, Off=hm(s_end + 60),
                    Status=1, CreatedBy=recovery_nurse, CreatedOn=day(op_day, t_out))
                add("INP_RecoveryRoomMedication", OTReservationID=res_no, LineItemNo=1, Medication="Paracetamol", Dosage="1 g",
                    Route=1, MedicationDateTime=day(op_day, t_out, 20), Status=1, CreatedBy=recovery_nurse, CreatedOn=day(op_day, t_out, 20))
                add("INP_RecoveryRoomNote", OTReservationID=res_no, NursesNote="Recovered uneventfully. Ready for ward.",
                    AnesthesiologistNote="Fit for discharge from PACU.", DischargeAldreteScore=10, Status=1,
                    CreatedBy=recovery_nurse, CreatedOn=day(op_day, (s_end // 60 + 2) % 24))
                # Vitals: two readings before surgery, three after
                for line, (off_day, hh, post) in enumerate([(op_day - 1, 18, False), (op_day, start_h - 1, False), (op_day, start_h + 4, True),
                                                            (op_day + 1, 8, True), (op_day + 1, 20, True)], 1):
                    sys_ = rng.randint(110, 135) + (8 if post else 0)
                    add("INP_ProgNoteVitalSign", AdmissionNo=this_adm, LineItemNo=line, PatientType=PATIENT_TYPE, PatientID=patient,
                        VitalSignDate=day(off_day, hh), ActualTimeTaken=hm(hh * 60 + 5), WeightKg=rng.randint(55, 95), HeightCm=rng.randint(150, 185),
                        TemperatureCelcius=round(36.6 + rng.random() * (1.2 if post else 0.5), 1), PulseBeatPerMinute=rng.randint(64, 88) + (10 if post else 0),
                        RespirationBeatPerMinute=rng.randint(14, 20), BloodPressureHigher=sys_, BloodPressureLower=sys_ - rng.randint(35, 50),
                        SAO2=rng.randint(95, 99), PainScore=rng.randint(3, 6) if post else 0, HEWSScore=hews(line, post, op_day, i),
                        Status=1, CreatedBy=nurse)
                # Labs: one order the day before surgery, one the day after
                for off_day, post in [(op_day - 1, False), (op_day + 1, True)]:
                    add("LAB_OrderMain", OrderNo=lab_order, OrderDate=day(off_day, 7), PatientType=PATIENT_TYPE, PatientID=patient,
                        ClinicId=clinic, DoctorId=did, AdmissionNo=this_adm, Status=2)
                    for n, (tid, _code, _name, unit, lo, hi, (nlo, nhi), shift) in enumerate(LAB_TESTS, 1):
                        add("LAB_OrderDetail", OrderNo=lab_order, LineItemNo=n, TestID=tid, Status=2,
                            SampleCollectedBy=NURSES[n % 4][0], SampleCollectedOn=day(off_day, 7, 20),
                            SampleReceivedBy=STAFF_USER[0], SampleReceivedOn=day(off_day, 7, 50))
                        v = rng.uniform(nlo, nhi) + (shift if post else 0)
                        reviewed = not post or rng2.random() < 0.5
                        add("LAB_ResultValueBased", OrderNo=lab_order, OrderLineItemNo=n, LineItemNo=1, TestID=tid, ResultValue=f"{v:.1f}",
                            ReferenceRange=f"{lo} - {hi} {unit}"[:30], ResultValueFlag="H" if v > hi else ("L" if v < lo else ""),
                            ResultCriticalFlag="H" if v > hi * 1.08 else ("L" if v < lo * 0.93 else ""), Status=2,
                            ResultedBy=STAFF_USER[0], ResultedOn=day(off_day, 9), VerifiedBy=STAFF_USER[0], VerifiedOn=day(off_day, 9, 30),
                            ReviewedBy=did if reviewed else None, ReviewedOn=day(off_day, 10) if reviewed else None,
                            SampleCollectedOn=day(off_day, 7, 20), SampleReceivedOn=day(off_day, 7, 50))
                    lab_order += 1
            res_no += 1
        book_no += 1
        req_no += 1

    hisgenx = "USE HISGENX;\nGO\nSET NOCOUNT ON;\n" + "\n".join(rows) + "\nGO\n"

    # SENTRY: the HIS users behind the IDs above (doctors, nurses, the clerk who books).
    sentry = ["USE SENTRY;", "GO", "SET NOCOUNT ON;"]
    for did, name, _s, _c, member, _a, dummy, _w in everyone:
        if not dummy:
            sentry.append("INSERT INTO dbo.SEC_Member (SetupID, MemberID, MemberName, MemberNameN, LoginName, Email, EmployeeID, IsActive) "
                          f"VALUES ('{SETUP}', {member}, N'{name}', N'{name}', 'doctor{did}', 'doctor{did}@example.test', {did}, 1);")
    for mid, name in NURSES + [STAFF_USER]:
        sentry.append("INSERT INTO dbo.SEC_Member (SetupID, MemberID, MemberName, MemberNameN, LoginName, EmployeeID, IsActive) "
                      f"VALUES ('{SETUP}', {mid}, N'{name}', N'{name}', 'user{mid}', 0, 1);")
    sentry.append(f"INSERT INTO dbo.SEC_ConsentForm (SetupID, ConsentID, ConsentName) VALUES ('{SETUP}', 1, 'General surgical consent'), "
                  f"('{SETUP}', 2, 'Anaesthesia consent');")
    return hisgenx + "\n".join(sentry) + "\nGO\n"
