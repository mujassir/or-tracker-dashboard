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


def rich(*lines: str) -> str:
    """Free text as HIS's rich text boxes keep it (RTF, as on the discharge summary): one paragraph per line."""
    body = "".join(f"{line} \\par " for line in lines)
    return ("{\\rtf1\\ansi\\ansicpg1252\\deff0\\deflang2057{\\fonttbl{\\f0\\fnil\\fcharset0 Verdana;}}"
            " \\viewkind4\\uc1\\pard\\f0\\fs17 " + body + "}")


def day_plus(at: Raw, minutes: int) -> Raw:
    """`at` (a day() value) plus some minutes."""
    return Raw(f"DATEADD(minute, {minutes}, {at})")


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
# Discharge (journey step 11): dispositions and the ICD-10 codes of the discharge diagnoses.
DISPOSITIONS = {1: "Home", 2: "Home with home healthcare", 3: "Transferred to another facility"}
DISCHARGE_ICD = {"K80.20": "Calculus of gallbladder without cholecystitis", "I10": "Essential (primary) hypertension",
                 "K40.90": "Unilateral inguinal hernia, without obstruction or gangrene", "Z48.81": "Aftercare following surgery"}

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
# Standard (needed) OR time of each surgical procedure, minutes (HIS_Procedure.ProcedureTime), and a speciality's own time for a
# procedure (HIS_DoctorSpecialityProcedureMapping.ProcedureNeededTime): orthopaedics does a knee replacement in 120, not 150.
PROCEDURE_MINUTES = {"030101": 90, "030102": 60, "030103": 60, "030201": 150, "030202": 60, "030301": 60, "030302": 120,
                     "030401": 45, "030402": 60, "030501": 60, "030502": 60}
SPECIALITY_PROCEDURE_MINUTES = [(2, "030201", 120)]
RAD_PROCEDURES = [("031001", "Chest X-ray (PA view)"), ("031002", "Ultrasound abdomen"), ("031003", "ECG-gated CT chest")]   # pre-op radiology
INSURERS = [(301, "Gulf Health Insurance"), (302, "Medicare Plus Co-op"), (303, "Unity Care Assurance")]   # made up
APPROVAL_STATUSES = [(7, "In process"), (67, "Submitted"), (59, "Further details requested"), (9, "Approved"), (8, "Partially approved"),
                     (10, "Disapproved"), (4, "Cancelled")]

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
    rng3 = random.Random(37)       # insurers and approvals (the planning board): drawn apart, so the data above stays as it was
    rng4 = random.Random(48)       # the SME OR flow (#7): radiology, room times, NPO, handovers; drawn apart for the same reason
    rad_invoice = 990001
    approval_no = 600001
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

    def add_set(table: str, **v):
        """add() with only the values that are set: an empty one gets the column's filler, as a column left out does."""
        add(table, **{k: val for k, val in v.items() if val is not None})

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
            Price=5000, IsInpatient=1, IsSurgeryProcedure=1, ProcedureTime=PROCEDURE_MINUTES[pid])
    for spec, pid, minutes in SPECIALITY_PROCEDURE_MINUTES:
        add("HIS_DoctorSpecialityProcedureMapping", TransactionType=1, SpecialityID=spec, ProcedureID=pid, IsActive=1,
            CreatedBy=STAFF_USER[0], CreatedOn=day(-200, 9), ProcedureNeededTime=minutes)
    for pid, name, cat in OTHER_PROCEDURES:
        add("HIS_Procedure", ProcedureID=pid, ProcedureName=name, ProcedureNameN=name, CategoryID=cat, GroupID=0, SubGroupID=1,
            Price=500, IsInpatient=1)
    for pid, name in RAD_PROCEDURES:
        add("HIS_Procedure", ProcedureID=pid, ProcedureName=name, ProcedureNameN=name, CategoryID="03", GroupID=0, SubGroupID=1,
            Price=300, IsInpatient=0)
    for tid, code, name, _unit, _lo, _hi, _n, _s in LAB_TESTS:
        add("LAB_TestMain", TestID=tid, TestCode=code, Description=name, TestSequence=tid, ModuleID=1, ResultTypeID=1, TemplateID=0,
            NumberOfDecimal=1, IsReferenceRangeAvailable=1, SectionID=1, SiteID=1, SpecimenID=1)

    add("LAB_TestMain", TestID=HISTO_TEST, TestCode="HISTO", Description="Histopathology", TestSequence=HISTO_TEST, ModuleID=2, ResultTypeID=2,
        TemplateID=1, NumberOfDecimal=0, IsReferenceRangeAvailable=0, SectionID=2, SiteID=1, SpecimenID=2)
    for code, name in REASONS.items():
        add("STP_Parameter", ParameterGroup=1, ParameterType=REASON_TYPE, ParameterCode=code, Description=name, DescriptionN=name)
    # Insurers (made up) and the insurance approval statuses (HIS_ApprovalMain.Status): HIS parameter group 4, type 2.
    # Codes as HIS's own code uses them; the labels are made up.
    for cid, cname in INSURERS:
        add("HIS_Company", CompanyID=cid, CompanyName=cname, CompanyNameN=cname, Status=1)
    for code, label in APPROVAL_STATUSES:
        add("STP_Parameter", ParameterGroup=4, ParameterType=2, ParameterCode=code, Description=label, DescriptionN=label)
    # Anaesthesia evaluation results (His_PreAnesthesiaII.EvaluationResult): HIS parameter group 1, type 143. Labels made up.
    for code, name in EVAL_RESULTS.items():
        add("STP_Parameter", ParameterGroup=1, ParameterType=143, ParameterCode=code, Description=name, DescriptionN=name)
    # Discharge disposition (STP_Parameter group 7, type 414) and the ICD-10 codes on the discharge diagnoses
    for code, label in DISPOSITIONS.items():
        add("STP_Parameter", ParameterGroup=7, ParameterType=414, ParameterCode=code, Description=label, DescriptionN=label)
    for code, name in DISCHARGE_ICD.items():
        add("HIS_ICD10_AM_DISEASE", code_id=code, Ascii_Desc=name, Ascii_Shor=name[:20], Valid=1)
    # The pre-op checklist's items (HIS_PreOperativeCheckList.LineItemID = SrNo), with their group. Wording made up; item 1 is the
    # patient ID check (Journey:IdVerificationItemIds).
    for no, header, item in [
        (1, "Patient identification", "Patient identity confirmed, ID band on"),
        (2, "Consent", "Surgical and anaesthesia consent signed"),
        (3, "Preparation", "NPO status, site marking and pre-op orders checked"),
        (4, "Preparation", "Jewellery, dentures and prosthesis removed"),
        (5, "Investigations", "Lab and radiology reports with the file"),
    ]:
        add("HIS_PreOperativeCheckListSupport", SrNo=no, CheckList=item, IsYes=1, Comments="", OperativeCheckListType=1,
            CheckListHeaderID={"Patient identification": 1, "Consent": 2, "Preparation": 3, "Investigations": 4}[header],
            CheckListHeader=header, IsCommentsMandatory=0, ErrorMessageToDisplay="")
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
            MiddleName="", LastName=LAST[i % len(LAST)], Gender=1 if i % 2 == 0 else 2, DateofBirth=day(-365 * (25 + i % 45)), Status=1,
            MobileNumber=f"0550{i:06d}")   # made up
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
        company = rng3.choice(INSURERS)[0] if rng3.random() < 0.75 else 0   # 0: a cash patient
        add("INP_AdmissionRequest", AdmissionRequestNo=req_no, CompanyID=company, AdmissionRequestDate=day(req_day, 9 + i % 8, 15), AppointmentNo=400000 + i,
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
                DischargeDate=day(expected + 3, 12) if expected + 3 < 0 else None, Status=2, AdmissionStatus=1,
                IsPatientConsentTaken=0 if (op_day_pre := expected + (0 if emergency else 1)) >= 0 and i % 3 == 0 else 1)
            # The general consent for admission and treatment (SENTRY consent form 3), signed with the admission.
            if not (op_day_pre >= 0 and i % 3 == 0):
                add("EMR_ConsentFormLog", PatientID=patient, TransactionNo=8000000 + i, ConsentID=3, FilePath=f"/consents/a{adm_no}.pdf",
                    ConsentType="General", CreatedBy=STAFF_USER[0], CreatedOn=day(expected, 8, 40), EditedBy=STAFF_USER[0],
                    EditedOn=day(expected, 8, 45), Status=2)
            # Discharge: a plan for every admission; once the stay is over, the doctor's summary, diagnoses, take-home medicines
            # and the nurse's discharge. A few still in hospital already have their summary written (discharge pending).
            out_day = expected + 3
            discharged = out_day < 0
            add("INP_DischargePlanning", AdmissionNo=adm_no, LineItemNo=1, DischargeTo="Home", ExpectedDate=day(out_day, 12),
                RequireFollowUp=1, CarePlan="Wound care, mobilise, analgesia as needed", InformedPatient=1,
                CreatedBy=NURSES[i % 4][0], CreatedOn=day(expected, 14))
            if discharged or i % 4 == 0:
                dno = 400001 + i
                add("INP_DischargeSummary", DischargeNo=dno, DischargeDate=day(out_day, 10), AdmissionNo=adm_no, PatientType=PATIENT_TYPE,
                    PatientID=patient, ClinicID=clinic, DoctorID=did, FinalDiagnosis="Planned surgery, uneventful post-op course",
                    # Every other summary as HIS's rich text boxes keep it (RTF), the rest as plain text.
                    ConditionOnDischarge=rich("stable", "afebrile, tolerating diet", "mobilising independently") if i % 2 else "Stable, afebrile, tolerating diet, mobilising independently",
                    SignificantFindings=rich("Post-op labs within normal limits", "") if i % 2 else "Post-op labs within normal limits",
                    PlanOfCare="Surgery",
                    FollowupPlan=rich("Surgical clinic in 1 week", "* Paracetamol 1 g as needed .") if i % 2 else "Surgical clinic in 1 week",
                    DischargeInstructions=rich("Keep wound dry for 48 hours .", "* No heavy lifting for 3 weeks", "* Return if fever or wound redness .")
                    if i % 2 else "Keep wound dry for 48 hours. Return if fever, wound redness or worsening pain.",
                    Remarks=rich("none") if i % 2 else None,
                    DaysStayed=3, Status=2, IsPatientDied=0, LAMA=0, DischargeDisposition=1 + i % 3,
                    ActualDischargeDate=day(out_day, 12) if discharged else None, ActualDischargeby=NURSES[(i + 2) % 4][0] if discharged else None,
                    ActualDischargeON=day(out_day, 12) if discharged else None,
                    CreatedBy=STAFF_USER[0], CreatedOn=day(out_day, 10) if discharged else day(-1, 16))
                # The surgery's diagnosis first (primary), and hypertension for every third patient.
                dx = ["K80.20" if i % 2 == 0 else "K40.90"] + (["I10"] if i % 3 == 0 else [])
                for seq, code in enumerate(dx, 1):
                    add("INP_DischargeDiagnosis", DischargeNo=dno, AdmissionNo=adm_no, CodeID=code, Sequence=seq, IsPrimaryDiagnosis=1 if seq == 1 else 0,
                        DiagnosisType=1, Type=1, CreatedOn=day(out_day, 10))
                for line, med in enumerate([1001, 1002], 1):
                    add("INP_DischargeMedicine", MedicineCode=med, DischargeNo=dno, LineItemNo=line, PatientType=PATIENT_TYPE, PatientID=patient,
                        StartDate=day(out_day), DoseDailyQuantity=1, DoseDurationDays=5, FrequencyID=2, RouteID=1, Status=1,
                        CreatedOn=day(out_day, 10))
            if discharged:
                add("INP_NursesDischarge", AdmissionNo=adm_no, PlanningLineItemNo=1, LineItemNo=1, DischargeStatus=1, SignedForm=1,
                    ConfirmedDate=day(out_day, 11, 30), RequireFollowUp=1, AppointmentDate=day(out_day + 7, 10), MedicationGiven=1,
                    MedicationExplained=1, EmergencyNoGiven=1, DischargeTo="Home", Status=1,
                    CreatedBy=NURSES[(i + 2) % 4][0], CreatedOn=day(out_day, 11, 30))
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

        # The insurer's approval of the request (planning board). Done surgeries were approved; open ones are at every stage.
        if company:
            open_case = not done and not cancelled
            pick = rng3.random()
            stage = "approved" if not open_case else ("none" if pick < 0.15 else "pending" if pick < 0.35 else "info" if pick < 0.45
                    else "rejected" if pick < 0.55 else "partial" if pick < 0.65 else "approved")
            if stage != "none":
                code = {"approved": 9, "pending": rng3.choice([7, 67]), "info": 59, "rejected": 10, "partial": 8}[stage]
                sent = req_day + rng3.randint(0, 1)
                decided = sent + rng3.randint(1, 3) if stage in ("approved", "rejected", "partial") else None
                valid_to = (decided + (2 if i % 9 == 0 else 30)) if decided is not None else None
                approved_amt = None if stage in ("pending", "info", "rejected") else 15000.0
                add_set("HIS_ApprovalMain", ApprovalNo=approval_no, ApprovalDate=day(sent, 10), PatientType=PATIENT_TYPE, PatientID=patient,
                    CompanyID=company, SubCategoryID=1, DoctorID=did, ClinicID=clinic, ApprovalType=2, ValidFrom=day(decided, 0) if decided is not None else None,
                    ValidTo=day(valid_to) if valid_to is not None else None, RequestedAmount=18000.0, ActualApprovedAmount=approved_amt,
                    CompanyApprovalNo=f"INS-{approval_no}" if decided is not None else "", SubmitOn=day(sent, 11),
                    ReceiptOn=day(decided, 14) if decided is not None else None, Remarks1="Medical necessity not established" if stage == "rejected" else
                    ("Operative notes and imaging report requested" if stage == "info" else ""), Remarks2="", Status=code,
                    AdmissionRequestNo=req_no, AdmissionNo=this_adm, CreatedOn=day(sent, 10))
                lines = ([OTHER_PROCEDURES[i % 2][0]] if i % 2 == 0 else []) + list(proc_ids)
                for n, p in enumerate(lines, 1):
                    refused = stage == "rejected" or (stage == "partial" and n == len(lines) and len(lines) > 1) \
                        or (stage == "partial" and len(lines) == 1)
                    add_set("HIS_ApprovalProcedure", ApprovalNo=approval_no, LineItemNo=n, OrderType=1, ProcedureID=p, Price=6000.0,
                        ApprovedAmount=0.0 if refused else (6000.0 if decided is not None else None),
                        DisapprovedRemarks=("Not covered by the policy" if stage == "partial" else "Medical necessity not established") if refused else "",
                        IsInvoiced=0)
                approval_no += 1
            # Some upcoming cases already have the surgical consent, signed or not yet signed.
            if open_case and rng3.random() < 0.5:
                signed = rng3.random() < 0.7
                add_set("EMR_ConsentFormLog", PatientID=patient, TransactionNo=9000000 + i, ConsentID=1, FilePath=f"/consents/r{req_no}.pdf",
                    ConsentType="Surgical", CreatedBy=member_of[did], CreatedOn=day(max(req_day + 1, -1), 12),
                    EditedBy=member_of[did] if signed else None, EditedOn=day(max(req_day + 1, -1), 12, 20) if signed else None, Status=2 if signed else 1)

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
            # Pre-op radiology for some cases (HIS_RadReport): done ones are reported; some coming ones still wait for the report.
            if rng4.random() < 0.5:
                rad_day = max(req_day, op_day - 2) if op_day - 2 >= req_day else req_day
                reported = done or rng4.random() < 0.6
                add_set("HIS_RadReport", InvoiceNo=rad_invoice, InvoiceLineItemNo=1, PatientType=PATIENT_TYPE, PatientID=patient,
                    ProcedureID=RAD_PROCEDURES[rad_invoice % len(RAD_PROCEDURES)][0], StudyConductedOn=day(rad_day, 11),
                    ReportData="Report: no acute abnormality." if reported else None, ResultFindings="No acute abnormality" if reported else None,
                    CreatedBy=STAFF_USER[0], CreatedOn=day(rad_day, 11), EditedBy=STAFF_USER[0] if reported else None,
                    EditedOn=day_plus(day(rad_day, 11), 180) if reported else None)
                rad_invoice += 1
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
                if not done and result and i % 7 == 2:
                    result = 3   # found unfit: the surgery cannot go ahead as booked
                add("His_PreAnesthesiaII", OTReservationID=eval_res, ASAPhysicalStatus=f"ASA {rng2.choice([1, 2, 2, 3])}",
                    IsNPOPerGuidlines=1 if result in (1, 2) else 0,
                    Evalutor=NAMES[anaesthetist], EvaluatorDate1=day(op_day - 2, 10, 15), Evaluator2="",
                    EvaluatorComment1="Airway Mallampati II, neck mobility normal" if result else "Awaiting ECG review",
                    EvaluationResult=result, AnesthesiaConsentFormTaken=1 if result else 0, HighRiskConsentFormTaken=0,
                    IsActive=1, CreateBy=member_of[anaesthetist], CreatedOn=day(op_day - 2, 10, 15))
            if rng2.random() < ready:
                # Item 1 is the patient ID / wristband check (Journey:IdVerificationItemIds in docker-compose.yml).
                # Coming surgeries: handed over by the ward the evening before, received in OR on the day.
                received = done or op_day < 0
                def check_note(n):
                    """(IsYes, Comments) of checklist item n: mostly Yes with no comment; some No, some with a note."""
                    if n == 1 and not done and i % 9 == 4: return 0, "Wristband missing"
                    if n == 1 and i % 5 == 1: return 1, "ID band re-printed, name spelling corrected"
                    if n == 2 and i % 4 == 1: return 1, "Consent signed by son as guardian"
                    if n == 3 and i % 6 == 3:
                        return (1, "Site marked in holding area") if done else (0, "Site not marked yet, surgeon informed")
                    return 1, ""
                for n in (1, 2, 3):
                    is_yes, note = check_note(n)
                    add_set("HIS_PreOperativeCheckList", OTReservationID=res_no, LineItemID=n,
                        Comments=note, IsYes=is_yes, EndorsedBy=NURSES[i % 4][0],
                        EndorsedOn=day(op_day - 1, 18), ReceivedBy=NURSES[(i + 2) % 4][0] if received else None,
                        ReceivedOn=day(op_day, 7) if received else None)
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
                # The anaesthetist's pre-induction record: the room times (in before anaesthesia, out after it) and the checks.
                # A few surgeries have none, as at a site that does not use the form: the flow falls back on the surgery times.
                if i % 8 != 5:
                    add("HIS_AnesthesiaPreInduction", OTReservationID=res_no, Date=day(op_day), Anesthetist=NAMES[anaesthetist],
                        Surgeons=NAMES[did], AnesthetistID=anaesthetist,
                        RoomInTime=day(op_day, 0, s_start - 25), RoomOutTime=day(op_day, 0, s_end + 20 + rng4.choice([0, 5, 10])),
                        AnesthesiaStartTime=day(op_day, 0, s_start - 15), AnesthesiaEndTime=day(op_day, 0, s_end + 10),
                        SurgeryStartTime=day(op_day, 0, s_start), SurgeryEndTime=day(op_day, 0, s_end),
                        IsPatientReassessedpriortoanesthesia=1, IsChartReviewed=1, IsConsentSigned=1, IsNPO=1,
                        IsNPOsince="Midnight" if start_h < 12 else "06:00", IsFullStomach=0,
                        Pulse=rng4.randint(64, 90), Resp=16, SpO2=rng4.randint(96, 99), BPH=(bph := rng4.randint(112, 138)), BPL=bph - 45, Temp="36.8",
                        IsActive=1, CreatedBy=member_of[anaesthetist], CreatedOn=day(op_day, 0, s_start - 30), Remarks="",
                        AnaesthesiaCondition="Stable", AnaesthesiaComplications="None")
                # The pre-op antibiotic, on the surgical site infection form. Mostly 20-50 min before incision; some more than an hour
                # before, some not given, some with the time alone (on 1900-01-01, as some HIS forms keep it), a few with no form.
                abx = i % 6
                if abx != 3:
                    given_min = s_start - (75 if abx == 0 else 20 + (i * 7) % 31)
                    given_at = (Raw(f"DATEADD(minute, {given_min}, CAST('1900-01-01' AS datetime))") if abx == 5
                                else day(op_day, 0, given_min))
                    add("INP_SurgicalSiteInfection", TransactionNo=res_no, TransactionDate=day(op_day), PatientType=PATIENT_TYPE, PatientID=patient,
                        AdmissionNo=this_adm or 0, OTReservationID=res_no, ProcedureID=proc_ids[0], ServiceID="OT", WoundClassification="1", ASA="2",
                        Antibiotic="" if abx == 4 else ["Cefazolin 2 g IV", "Cefuroxime 1.5 g IV", "Ceftriaxone 1 g IV"][i % 3],
                        PreOpAntibioticYes=0 if abx == 4 else 1, PreOpAntibioticNo=1 if abx == 4 else 0,
                        PreOpAntibioticTime=None if abx == 4 else given_at,
                        CreatedBy=NURSES[(i + 1) % 4][0], CreatedOn=day(op_day, 0, s_end + 30))
                add("INP_NursingOperativeReport", OTReservationID=res_no, Comments="Counts correct. Patient transferred to recovery.",
                    WardNurseId=NURSES[(i + 3) % 4][0] if op_day < -1 else None,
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
                    PostOperativeAnalgesiaPlan="Paracetamol 1 g IV 6-hourly; ondansetron 4 mg IV if nauseated",
                    AnesthesiologistReAssessment="Awake, pain 2/10, no nausea",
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

    # ── Surgery planning (the planning board): upcoming surgery requests at every step from the insurer's approval to ready ──
    # Each: (doctor index, days ago requested, days to surgery, approval, reservation, labs, evaluation, consent)
    #   approval: none | pending | info | rejected | partial | approved | cash;  reservation: none | unconfirmed | confirmed
    #   labs: none | waiting | resulted;  evaluation: none | form | done;  consent: none | unsigned | signed
    PLANNING = [
        (0, 2, 12, "none", "none", "none", "none", "none"),
        (1, 1, 20, "none", "none", "none", "none", "none"),
        (2, 6, 9, "pending", "none", "none", "none", "none"),
        (0, 8, 14, "pending", "unconfirmed", "none", "none", "none"),
        (1, 5, 10, "info", "none", "none", "none", "none"),
        (2, 10, 6, "rejected", "none", "none", "none", "none"),
        (0, 7, 11, "partial", "unconfirmed", "none", "none", "none"),
        (1, 9, 8, "approved", "unconfirmed", "none", "none", "none"),
        (2, 12, 5, "approved", "confirmed", "waiting", "form", "unsigned"),
        (0, 11, 4, "approved", "confirmed", "resulted", "none", "signed"),
        (1, 14, 3, "cash", "confirmed", "resulted", "done", "none"),
        (2, 15, 6, "approved", "confirmed", "resulted", "done", "signed"),
        (0, 13, 9, "approved", "confirmed", "resulted", "done", "signed"),
        (1, 4, 2, "pending", "confirmed", "resulted", "done", "signed"),
        (2, 3, 15, "cash", "none", "none", "none", "none"),
        (0, 6, 21, "info", "none", "none", "none", "none"),
    ]
    p_req, p_book, p_res, p_clinic, p_lab = 2026100001, 51001, 71001, 78001, 810001
    for k, (di, ago, ahead, appr, resv, labs_, evl, cons) in enumerate(PLANNING):
        doc = DOCTORS[di]
        did, spec, clinic = doc[0], doc[2], doc[3]
        patient = patients[(k * 3 + 1) % len(patients)]
        company = 0 if appr == "cash" else INSURERS[k % len(INSURERS)][0]
        req_day, op_day = -ago, ahead
        procs = procs_by_spec[spec][: 1 + k % 2]
        add("INP_AdmissionRequest", AdmissionRequestNo=p_req, CompanyID=company, AdmissionRequestDate=day(req_day, 10), AppointmentNo=460000 + k,
            ExpectedAdmissionDate=day(op_day - 1, 8), PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did,
            AdmittingClinicID=clinic, AdmittingDoctorID=did, RoomCategoryID=1, DaysToStay=2, EmergencyAdmissionReq=0, FloorID=2,
            Diagnosis="Planned surgery", PlanofCare="Surgery", MainLineOfTreatement="Operative management", TypeOfAdmission="Surgical",
            PreOperativeOrders="CBC, creatinine, urea, electrolytes, glucose", PastMedicalHistory="None significant", PastSurgicalHistory="None",
            OtherRiskFactors="", EstimatedCost=18000, Status=1, IsAnesthesiaReferred=1)
        add("INP_OTBookingRequest", OTBookingRequestNo=p_book, AdmissionRequestNo=p_req, PatientType=PATIENT_TYPE, PatientID=patient,
            RequestDate=day(req_day, 11), DoctorID=did, SurgeryPriority=2, PlannedSurgeryDateTime=day(op_day, 9), AssistanceDoctorIDs="",
            Remarks="", Status=42 if resv == "confirmed" else 79)
        if appr not in ("none", "cash"):
            code = {"pending": 67, "info": 59, "rejected": 10, "partial": 8, "approved": 9}[appr]
            sent, decided = req_day + 1, (req_day + 3 if appr in ("rejected", "partial", "approved") else None)
            lines = list(procs) + [OTHER_PROCEDURES[0][0]]
            add_set("HIS_ApprovalMain", ApprovalNo=approval_no, ApprovalDate=day(sent, 9), PatientType=PATIENT_TYPE, PatientID=patient,
                    CompanyID=company, SubCategoryID=1, DoctorID=did, ClinicID=clinic, ApprovalType=2,
                    ValidFrom=day(decided) if decided is not None else None, ValidTo=day(decided + 30) if decided is not None else None,
                    RequestedAmount=18000.0, ActualApprovedAmount=12000.0 if appr in ("approved", "partial") else 0.0,
                    CompanyApprovalNo=f"INS-{approval_no}" if decided is not None else "", SubmitOn=day(sent, 10),
                    ReceiptOn=day(decided, 15) if decided is not None else None,
                    Remarks1={"rejected": "Medical necessity not established", "info": "Operative plan and imaging report requested"}.get(appr, ""),
                    Remarks2="", Status=code, AdmissionRequestNo=p_req, AdmissionNo=0, CreatedOn=day(sent, 9))
            for n, pr in enumerate(lines, 1):
                refused = appr == "rejected" or (appr == "partial" and n == len(lines))
                add_set("HIS_ApprovalProcedure", ApprovalNo=approval_no, LineItemNo=n, OrderType=1, ProcedureID=pr, Price=6000.0,
                        ApprovedAmount=0.0 if refused or decided is None else 6000.0,
                        DisapprovedRemarks=("Not covered by the policy" if appr == "partial" else "Medical necessity not established") if refused else "",
                        IsInvoiced=0)
            approval_no += 1
        if resv != "none":
            add("INP_OTReservation", OTReservationID=p_res, OTReservationDate=day(req_day + 2, 11), OTReservationDateN="", OTID=1 + k % 3,
                AdmissionRequestNo=p_req, AdmissionNo=0, PrimaryDoctorID=did, PatientType=PATIENT_TYPE, PatientID=patient, PatientStatusType=42,
                ClinicID=clinic, DoctorID=did, OperationDate=day(op_day), OperationType=1, EndDate=day(op_day), TimeStart=hm(9 * 60 + 30 * (k % 6)),
                TimeEnd=hm(11 * 60 + 30 * (k % 6)), ASA="2", ReservationStatus=1, BookedBy=STAFF_USER[0], BookedOn=day(req_day + 2, 11),
                ConfirmedBy=STAFF_USER[0] if resv == "confirmed" else None, ConfirmedOn=day(req_day + 2, 12) if resv == "confirmed" else None,
                Remarks="", Status=2, OTBookingRequestNo=p_book)
            for n, pr in enumerate(procs, 1):
                add("INP_OTProcedureMapping", OTReservationID=p_res, LineItemNo=n, ProcedureID=pr, Remarks="")
            for n, (staff, typ) in enumerate([(did, 1), (ANAESTHETISTS[k % 2][0], 2)], 1):
                add("INP_OTMedicalStaffDetail", OTReservationID=p_res, LineItemNo=n, MedicalStaffID=staff, MedicalStaffType=typ)
        if evl != "none":
            anaes = ANAESTHETISTS[k % 2][0]
            add("INP_OTReservation", OTReservationID=p_clinic, OTReservationDate=day(req_day + 2, 9), OTReservationDateN="",
                OTID=ANAESTHESIA_CLINIC_OT, AdmissionRequestNo=p_req, AdmissionNo=0, PrimaryDoctorID=anaes, PatientType=PATIENT_TYPE,
                PatientID=patient, PatientStatusType=42, ClinicID=106, DoctorID=anaes, OperationDate=day(min(-1, op_day - 3)), OperationType=1,
                EndDate=day(min(-1, op_day - 3)), TimeStart="10:00", TimeEnd="10:30", ReservationStatus=1, BookedBy=STAFF_USER[0],
                BookedOn=day(req_day + 2, 9), Remarks="", Status=2)
            add("His_PreAnesthesiaI", OTReservationID=p_clinic, Allergies="None known", CurrentMedication="", PreviousAnesthesia="None",
                LabResults="", ECG="Normal sinus rhythm", CXR="Clear", Echo="Not indicated")
            if evl == "done":
                unfit = k == 12   # one planned patient was found unfit at the anaesthesia clinic
                add("His_PreAnesthesiaII", OTReservationID=p_clinic, ASAPhysicalStatus="ASA 3" if unfit else "ASA 2", Evalutor=NAMES[anaes],
                    EvaluatorDate1=day(min(-1, op_day - 3), 10, 15), Evaluator2="",
                    EvaluatorComment1="Uncontrolled hypertension: optimise and re-evaluate" if unfit else "Fit for surgery",
                    EvaluationResult=3 if unfit else 1, IsNPOPerGuidlines=0 if unfit else 1,
                    AnesthesiaConsentFormTaken=1, HighRiskConsentFormTaken=0, IsActive=1, CreateBy=member_of[anaes],
                    CreatedOn=day(min(-1, op_day - 3), 10, 15))
            p_clinic += 1
        if labs_ != "none" and k % 2 == 0:
            reported = labs_ == "resulted"
            add_set("HIS_RadReport", InvoiceNo=rad_invoice, InvoiceLineItemNo=1, PatientType=PATIENT_TYPE, PatientID=patient,
                ProcedureID=RAD_PROCEDURES[rad_invoice % len(RAD_PROCEDURES)][0], StudyConductedOn=day(req_day + 1, 9),
                ReportData="Report: no acute abnormality." if reported else None, ResultFindings="No acute abnormality" if reported else None,
                CreatedBy=STAFF_USER[0], CreatedOn=day(req_day + 1, 9), EditedBy=STAFF_USER[0] if reported else None,
                EditedOn=day_plus(day(req_day + 1, 9), 180) if reported else None)
            rad_invoice += 1
        if labs_ != "none":
            resulted = labs_ == "resulted"
            add("LAB_OrderMain", OrderNo=p_lab, OrderDate=day(req_day + 1, 8), PatientType=PATIENT_TYPE, PatientID=patient, ClinicId=clinic,
                DoctorId=did, AdmissionNo=0, Status=2 if resulted else 1)
            for n, (tid, _c, _n, unit, lo, hi, (nlo, nhi), _s) in enumerate(LAB_TESTS[:3], 1):
                add("LAB_OrderDetail", OrderNo=p_lab, LineItemNo=n, TestID=tid, Status=2 if resulted else 1,
                    SampleCollectedBy=NURSES[n % 4][0], SampleCollectedOn=day(req_day + 1, 8, 20))
                if resulted:
                    add("LAB_ResultValueBased", OrderNo=p_lab, OrderLineItemNo=n, LineItemNo=1, TestID=tid, ResultValue=f"{(nlo + nhi) / 2:.1f}",
                        ReferenceRange=f"{lo} - {hi} {unit}"[:30], ResultValueFlag="", Status=2, ResultedBy=STAFF_USER[0],
                        ResultedOn=day(req_day + 1, 11), VerifiedBy=STAFF_USER[0], VerifiedOn=day(req_day + 1, 11, 30),
                        ReviewedBy=did, ReviewedOn=day(req_day + 1, 12))
            p_lab += 1
        if cons != "none":
            signed = cons == "signed"
            add_set("EMR_ConsentFormLog", PatientID=patient, TransactionNo=9100000 + k, ConsentID=1, FilePath=f"/consents/p{p_req}.pdf",
                    ConsentType="Surgical", CreatedBy=member_of[did], CreatedOn=day(req_day + 2, 12),
                    EditedBy=member_of[did] if signed else None, EditedOn=day(req_day + 2, 12, 20) if signed else None, Status=2 if signed else 1)
        p_req += 1
        p_book += 1
        if resv != "none":
            p_res += 1

    # ── Missed opportunities: surgery requested weeks ago that never led to surgery, each stopped at a different point, with the
    # OR coordinator's contacts with the patient (INP_ORPatientCommunication; type 1 phone call, 2 SMS, 3 email, 4 in person) ──
    # Each: (doctor index, days ago requested, where it stopped, insured, contacts [(days after the request, type, responded, feedback, notes)])
    NO_ANSWER = "Called, no answer"
    MISSED = [
        (0, 21, "no-booking", True, []),
        (0, 35, "no-booking", True, [(3, 1, False, "", NO_ANSWER), (6, 2, False, "", "SMS sent: please call to book your surgery")]),
        (0, 48, "no-approval", True, [(4, 1, True, "Will come after Ramadan", "Patient wants to postpone")]),
        (0, 30, "rejected", True, [(9, 1, True, "Cannot pay without insurance", "Explained the cash option")]),
        (0, 26, "pending", True, []),
        (0, 60, "approved", True, [(12, 1, False, "", NO_ANSWER), (14, 1, False, "", NO_ANSWER), (18, 2, False, "", "SMS sent")]),
        (0, 75, "or-cancelled", True, [(20, 1, True, "Going to another hospital", "Patient declined")]),
        (0, 40, "not-operated", False, [(16, 1, True, "Was sick on the day, will call back", "")]),
        (0, 90, "request-cancelled", True, [(5, 1, True, "Does not want surgery now", "Doctor informed")]),
        (0, 55, "cash", False, []),
        (1, 33, "no-booking", True, [(2, 1, False, "", NO_ANSWER)]),
        (1, 44, "approved", True, []),
        (1, 70, "rejected", True, [(10, 4, True, "Will appeal with the insurer himself", "")]),
        (2, 28, "no-approval", True, []),
        (2, 52, "or-cancelled", False, [(22, 1, False, "", NO_ANSWER)]),
        (2, 65, "cash", False, [(8, 1, True, "Too expensive", "Gave the estimate")]),
        (3, 38, "no-booking", True, []),
        (4, 47, "pending", True, [(15, 3, False, "", "Email with the insurer's questions sent to the patient")]),
    ]
    m_req, m_book, m_res = 2026200001, 52001, 72001
    for k, (di, ago, where, insured, contacts) in enumerate(MISSED):
        doc = DOCTORS[di]
        did, spec, clinic = doc[0], doc[2], doc[3]
        patient = patients[(k * 7 + 5) % len(patients)]
        company = INSURERS[k % len(INSURERS)][0] if insured else 0
        req_day, planned = -ago, -ago + 10
        add("INP_AdmissionRequest", AdmissionRequestNo=m_req, CompanyID=company, AdmissionRequestDate=day(req_day, 10), AppointmentNo=470000 + k,
            ExpectedAdmissionDate=day(planned - 1, 8), PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did,
            AdmittingClinicID=clinic, AdmittingDoctorID=did, RoomCategoryID=1, DaysToStay=2, EmergencyAdmissionReq=0, FloorID=2,
            Diagnosis=["Inguinal hernia", "Gallstones", "Knee osteoarthritis", "Chronic tonsillitis"][k % 4], PlanofCare="Surgery",
            MainLineOfTreatement="Operative management", TypeOfAdmission="Surgical", PreOperativeOrders="", PastMedicalHistory="",
            PastSurgicalHistory="", OtherRiskFactors="", EstimatedCost=15000, Status=4 if where == "request-cancelled" else 1, IsAnesthesiaReferred=0)
        if where not in ("no-booking", "request-cancelled"):
            add("INP_OTBookingRequest", OTBookingRequestNo=m_book, AdmissionRequestNo=m_req, PatientType=PATIENT_TYPE, PatientID=patient,
                RequestDate=day(req_day + 1, 11), DoctorID=did, SurgeryPriority=2, PlannedSurgeryDateTime=day(planned, 9), AssistanceDoctorIDs="",
                Remarks="", Status=42 if where in ("or-cancelled", "not-operated") else 79)
            m_book += 1
        appr = {"rejected": 10, "pending": 67, "approved": 9, "or-cancelled": 9}.get(where) if insured else None
        if appr:
            sent, decided = req_day + 2, (req_day + 5 if appr != 67 else None)
            add_set("HIS_ApprovalMain", ApprovalNo=approval_no, ApprovalDate=day(sent, 9), PatientType=PATIENT_TYPE, PatientID=patient,
                    CompanyID=company, SubCategoryID=1, DoctorID=did, ClinicID=clinic, ApprovalType=2,
                    ValidFrom=day(decided) if decided is not None else None, ValidTo=day(decided + 30) if decided is not None else None,
                    RequestedAmount=15000.0, ActualApprovedAmount=15000.0 if appr == 9 else 0.0,
                    CompanyApprovalNo=f"INS-{approval_no}" if decided is not None else "", SubmitOn=day(sent, 10),
                    ReceiptOn=day(decided, 15) if decided is not None else None,
                    Remarks1="Medical necessity not established" if appr == 10 else "", Remarks2="", Status=appr,
                    AdmissionRequestNo=m_req, AdmissionNo=0, CreatedOn=day(sent, 9))
            approval_no += 1
        if where in ("or-cancelled", "not-operated"):
            add("INP_OTReservation", OTReservationID=m_res, OTReservationDate=day(req_day + 6, 11), OTReservationDateN="", OTID=1 + k % 3,
                AdmissionRequestNo=m_req, AdmissionNo=0, PrimaryDoctorID=did, PatientType=PATIENT_TYPE, PatientID=patient, PatientStatusType=42,
                ClinicID=clinic, DoctorID=did, OperationDate=day(planned), OperationType=1, EndDate=day(planned), TimeStart="10:00",
                TimeEnd="11:30", ASA="2", ReservationStatus=1, BookedBy=STAFF_USER[0], BookedOn=day(req_day + 6, 11),
                ConfirmedBy=STAFF_USER[0], ConfirmedOn=day(req_day + 6, 12), Remarks="",
                Status=4 if where == "or-cancelled" else 2, OTBookingRequestNo=m_book - 1)
            for n, pr in enumerate(procs_by_spec[spec][:1], 1):
                add("INP_OTProcedureMapping", OTReservationID=m_res, LineItemNo=n, ProcedureID=pr, Remarks="")
            m_res += 1
        for n, (after, typ, answered, feedback, notes) in enumerate(contacts, 1):
            who = NURSES[(k + n) % len(NURSES)][0]
            add("INP_ORPatientCommunication", AdmissionRequestNo=m_req, LineItemNo=n, PatientType=PATIENT_TYPE, PatientID=patient,
                ORCommunicationDateTime=day(req_day + after, 11, 30), ORCommunicationType=typ, ORCoordinatorID=who, ORCoordinatorNotes=notes,
                IsPatientResponsed=1 if answered else 0, PatientFeedback=feedback, Status=1, CreatedBy=who, CreatedOn=day(req_day + after, 11, 30))
        m_req += 1

    # ── Missed opportunities, further along and inside the page's default month (requested 15 to 29 days ago), and requests that WERE
    # operated with the surgery recorded only in one place: the page must leave those out (README, "No surgery done") ──
    # Each: (doctor index, days ago requested, kind, contacts)
    #   missed:  "eval-fit" (approved, anaesthesia appointment, fit, never reserved), "admitted-passed" (admitted, reserved, date passed,
    #            discharged without surgery), "midnight" (reserved, date passed, actual start left at 00:00:00: not a surgery)
    #   operated (hidden): "end-only" (actual end only), "preinduction" (times on the pre-induction form only), "op-report" (operative
    #            report only), "recovery" (recovery room note only), "by-admission" (reserved under the admission, not the request)
    MISSED_MORE = [
        (0, 16, "eval-fit", [(2, 1, False, "", NO_ANSWER), (5, 1, False, "", NO_ANSWER)]),
        (0, 19, "admitted-passed", [(9, 1, True, "Fever on the day, wants a new date", "Told the doctor")]),
        (0, 23, "midnight", []),
        (0, 27, "eval-fit", [(3, 4, True, "Wants to wait for the school holidays", "")]),
        (1, 18, "eval-fit", []),
        (1, 25, "admitted-passed", [(10, 2, False, "", "SMS sent")]),
        (2, 22, "midnight", [(8, 1, True, "Will call back", "")]),
        (0, 17, "end-only", []),
        (0, 20, "preinduction", []),
        (0, 24, "op-report", []),
        (1, 21, "recovery", []),
        (1, 26, "by-admission", []),
        (2, 18, "preinduction", []),
    ]
    x_req, x_book, x_res, x_adm, x_eval = 2026300001, 53001, 73001, 960001, 79501
    for k, (di, ago, kind, contacts) in enumerate(MISSED_MORE):
        doc = DOCTORS[di]
        did, spec, clinic = doc[0], doc[2], doc[3]
        patient = patients[(k * 5 + 3) % len(patients)]
        company = INSURERS[k % len(INSURERS)][0]
        anaes = ANAESTHETISTS[k % 2][0]
        req_day, planned = -ago, -ago + 8
        add("INP_AdmissionRequest", AdmissionRequestNo=x_req, CompanyID=company, AdmissionRequestDate=day(req_day, 10), AppointmentNo=471000 + k,
            ExpectedAdmissionDate=day(planned - 1, 8), PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did,
            AdmittingClinicID=clinic, AdmittingDoctorID=did, RoomCategoryID=1, DaysToStay=2, EmergencyAdmissionReq=0, FloorID=2,
            Diagnosis=["Umbilical hernia", "Carpal tunnel syndrome", "Fibroid uterus", "Renal stone"][k % 4], PlanofCare="Surgery",
            MainLineOfTreatement="Operative management", TypeOfAdmission="Surgical", PreOperativeOrders="", PastMedicalHistory="",
            PastSurgicalHistory="", OtherRiskFactors="", EstimatedCost=18000, Status=1, IsAnesthesiaReferred=1)
        add("INP_OTBookingRequest", OTBookingRequestNo=x_book, AdmissionRequestNo=x_req, PatientType=PATIENT_TYPE, PatientID=patient,
            RequestDate=day(req_day + 1, 11), DoctorID=did, SurgeryPriority=2, PlannedSurgeryDateTime=day(planned, 9), AssistanceDoctorIDs="",
            Remarks="", Status=42)
        add_set("HIS_ApprovalMain", ApprovalNo=approval_no, ApprovalDate=day(req_day + 2, 9), PatientType=PATIENT_TYPE, PatientID=patient,
                CompanyID=company, SubCategoryID=1, DoctorID=did, ClinicID=clinic, ApprovalType=2, ValidFrom=day(req_day + 4),
                ValidTo=day(req_day + 34), RequestedAmount=18000.0, ActualApprovedAmount=18000.0, CompanyApprovalNo=f"INS-{approval_no}",
                SubmitOn=day(req_day + 2, 10), ReceiptOn=day(req_day + 4, 15), Remarks1="", Remarks2="", Status=9,
                AdmissionRequestNo=x_req, AdmissionNo=0, CreatedOn=day(req_day + 2, 9))
        approval_no += 1
        # The anaesthesia appointment and a fit evaluation (anaesthesia clinic's reservation of the request).
        add("INP_OTReservation", OTReservationID=x_eval, OTReservationDate=day(req_day + 3, 9), OTReservationDateN="",
            OTID=ANAESTHESIA_CLINIC_OT, AdmissionRequestNo=x_req, AdmissionNo=0, PrimaryDoctorID=anaes, PatientType=PATIENT_TYPE,
            PatientID=patient, PatientStatusType=42, ClinicID=106, DoctorID=anaes, OperationDate=day(req_day + 5), OperationType=1,
            EndDate=day(req_day + 5), TimeStart="10:00", TimeEnd="10:30", ReservationStatus=1, BookedBy=STAFF_USER[0],
            BookedOn=day(req_day + 3, 9), Remarks="", Status=2)
        add("His_PreAnesthesiaII", OTReservationID=x_eval, ASAPhysicalStatus="ASA 2", IsNPOPerGuidlines=1, Evalutor=NAMES[anaes],
            EvaluatorDate1=day(req_day + 5, 10, 15), Evaluator2="", EvaluatorComment1="Airway Mallampati II", EvaluationResult=1,
            AnesthesiaConsentFormTaken=1, HighRiskConsentFormTaken=0, IsActive=1, CreateBy=member_of[anaes], CreatedOn=day(req_day + 5, 10, 15))
        x_eval += 1
        adm = 0
        if kind in ("admitted-passed", "by-admission"):
            adm = x_adm
            add("INP_Admission", AdmissionNo=adm, AdmissionDate=day(planned - 1, 8, 30), AdmissionRequestNo=x_req, AdmissionType=1,
                PatientType=PATIENT_TYPE, PatientID=patient, ClinicID=clinic, DoctorID=did, AdmittingClinicID=clinic, AdmittingDoctorID=did,
                PerformingClinicID=clinic, PerformingDoctorID=did, CategoryID=1, RoomID=f"W3-{300 + k}", BedID="B1",
                DischargeDate=day(planned + 1, 12), Status=2, AdmissionStatus=1, IsPatientConsentTaken=1)
            x_adm += 1
        if kind != "eval-fit":
            start, end = "", ""
            if kind == "midnight":
                start, end = "00:00:00", "00:00"
            elif kind == "end-only":
                end = "11:40"
            add("INP_OTReservation", OTReservationID=x_res, OTReservationDate=day(req_day + 6, 11), OTReservationDateN="", OTID=1 + k % 3,
                AdmissionRequestNo=0 if kind == "by-admission" else x_req, AdmissionNo=adm, PrimaryDoctorID=did, PatientType=PATIENT_TYPE,
                PatientID=patient, PatientStatusType=42, ClinicID=clinic, DoctorID=did, OperationDate=day(planned), OperationType=1,
                EndDate=day(planned), TimeStart="10:00", TimeEnd="11:30", ASA="2", ReservationStatus=1, BookedBy=STAFF_USER[0],
                BookedOn=day(req_day + 6, 11), ConfirmedBy=STAFF_USER[0], ConfirmedOn=day(req_day + 6, 12), Remarks="", Status=2,
                OTBookingRequestNo=x_book, ActualSugeryStartTime="10:05" if kind == "by-admission" else start,
                ActualSurgeryEndTime="11:20" if kind == "by-admission" else end)
            for n, pr in enumerate(procs_by_spec[spec][:1], 1):
                add("INP_OTProcedureMapping", OTReservationID=x_res, LineItemNo=n, ProcedureID=pr, Remarks="")
            if kind == "preinduction":
                add("HIS_AnesthesiaPreInduction", OTReservationID=x_res, Date=day(planned), Anesthetist=NAMES[anaes], Surgeons=NAMES[did],
                    AnesthetistID=anaes, RoomInTime=day(planned, 9, 40), RoomOutTime=day(planned, 11, 50),
                    AnesthesiaStartTime=day(planned, 9, 50), AnesthesiaEndTime=day(planned, 11, 40),
                    SurgeryStartTime=day(planned, 10, 0), SurgeryEndTime=day(planned, 11, 30), IsPatientReassessedpriortoanesthesia=1,
                    IsChartReviewed=1, IsConsentSigned=1, IsNPO=1, IsNPOsince="Midnight", IsFullStomach=0, Pulse=76, Resp=16, SpO2=98,
                    BPH=124, BPL=79, Temp="36.8")
            if kind == "op-report":
                add("HIS_OperationalReport", ReservationNo=x_res, PatientID=patient, AdmissionID=0, SurgeryDate=day(planned),
                    CreatedBy=member_of[did], CreatedOn=day(planned, 12, 30), PreOpDiagnosis="As on the admission request",
                    PostOpDiagnosis="As pre-op", Surgeon=NAMES[did], Assistant="", Anasthetist=NAMES[anaes], Operation="As booked",
                    Inasion="Standard", Finding="As expected", SurgeryProcedure="Completed without event", PostOpInstruction="Routine",
                    ComplicationDetail="None", BloodLossDetail="100 ml", ScrubNurse=NURSES[0][1], CirculatingNurse=NURSES[1][1])
            if kind == "recovery":
                try_add("INP_RecoveryRoomNote", OTReservationID=x_res, PatientType=PATIENT_TYPE, PatientID=patient,
                        CreatedOn=day(planned, 12, 0), DischargeAldreteScore=10)
            x_res += 1
        for n, (after, typ, answered, feedback, notes) in enumerate(contacts, 1):
            who = NURSES[(k + n) % len(NURSES)][0]
            add("INP_ORPatientCommunication", AdmissionRequestNo=x_req, LineItemNo=n, PatientType=PATIENT_TYPE, PatientID=patient,
                ORCommunicationDateTime=day(req_day + after, 11, 30), ORCommunicationType=typ, ORCoordinatorID=who, ORCoordinatorNotes=notes,
                IsPatientResponsed=1 if answered else 0, PatientFeedback=feedback, Status=1, CreatedBy=who, CreatedOn=day(req_day + after, 11, 30))
        x_book += 1
        x_req += 1

    hisgenx ="USE HISGENX;\nGO\nSET NOCOUNT ON;\n" + "\n".join(rows) + "\nGO\n"

    # SENTRY: the HIS users behind the IDs above (doctors, nurses, the clerk who books).
    sentry = ["USE SENTRY;", "GO", "SET NOCOUNT ON;"]
    for did, name, _s, _c, member, _a, dummy, _w in everyone:
        if not dummy:
            sentry.append("INSERT INTO dbo.SEC_Member (SetupID, MemberID, MemberName, MemberNameN, LoginName, Email, EmployeeID, IsActive) "
                          f"VALUES ('{SETUP}', {member}, N'{name}', N'{name}', 'doctor{did}', 'doctor{did}@example.test', {did}, 1);")
    for mid, name in NURSES + [STAFF_USER]:
        sentry.append("INSERT INTO dbo.SEC_Member (SetupID, MemberID, MemberName, MemberNameN, LoginName, EmployeeID, IsActive) "
                      f"VALUES ('{SETUP}', {mid}, N'{name}', N'{name}', 'user{mid}', 0, 1);")
    # Roles, with the real HIS role ids where known (Vida:AdminRoles 99999/100076, Vida:DoctorRoles 23/24/...). Every doctor is
    # DOCTORS here, the first also HEAD DOCTORS; the second is ADMINISTRATORS only in hospital 18 (must not count here); the clerk is
    # ADMINISTRATORS here; nurse 6001 is MEDICAL ADMINISTRATOR globally. For trying the role lists on the Profile page.
    sentry.append(f"INSERT INTO dbo.SEC_Role (SetupID, RoleID, RoleName, IsActive) VALUES ('{SETUP}', 23, 'DOCTORS', 1), "
                  f"('{SETUP}', 24, 'HEAD DOCTORS', 1), ('{SETUP}', 99999, 'ADMINISTRATORS', 1), ('{SETUP}', 100076, 'MEDICAL ADMINISTRATOR', 1), "
                  f"('{SETUP}', 4, 'OR NURSE', 1), ('{SETUP}', 5, 'OR COORDINATOR', 1);")
    doctors = [member for _d, _n, _s, _c, member, _a, dummy, _w in everyone if not dummy]
    here = [(m, 23) for m in doctors] + [(doctors[0], 24)] + [(mid, 4) for mid, _n in NURSES] + [(STAFF_USER[0], 5), (STAFF_USER[0], 99999)]
    for member, role in here:
        sentry.append(f"INSERT INTO dbo.SEC_ProjectMemberRole (SetupID, ProjectID, MemberID, RoleID, IsAllowed) VALUES ('{SETUP}', {PROJECT}, {member}, {role}, 1);")
    sentry.append(f"INSERT INTO dbo.SEC_ProjectMemberRole (SetupID, ProjectID, MemberID, RoleID, IsAllowed) VALUES ('{SETUP}', 18, {doctors[1]}, 99999, 1);")
    sentry.append(f"INSERT INTO dbo.SEC_MemberRoleRelation (SetupID, MemberID, RoleID, IsActive) VALUES ('{SETUP}', {NURSES[0][0]}, 100076, 1);")
    sentry.append(f"INSERT INTO dbo.SEC_ConsentForm (SetupID, ConsentID, ConsentName) VALUES ('{SETUP}', 1, 'General surgical consent'), "
                  f"('{SETUP}', 2, 'Anaesthesia consent'), ('{SETUP}', 3, 'General consent for admission and treatment');")
    return hisgenx + "\n".join(sentry) + "\nGO\n"
