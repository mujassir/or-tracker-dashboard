using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>Journey rules on faked HIS rows (issue #4).</summary>
public sealed class JourneyServiceTests
{
    private static readonly DateTime OpDay = new(2026, 12, 4);
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);

    private sealed class Fake : IJourneyQueries
    {
        public JourneyCoreRow? Core { get; set; }
        public AdmissionRequestDetailRow? Request { get; set; }
        public AdmissionDetailRow? Admission { get; set; }
        public List<LabOrderRow> Orders { get; } = [];
        public List<LabResultRow> Results { get; } = [];
        public List<JourneyVitalRow> Vitals { get; } = [];
        public List<ChecklistRow> Checklist { get; } = [];
        public SafetyChecklistRow? Safety { get; set; }
        public List<ConsentRow> Consents { get; } = [];
        public PreAnesthesiaRow? PreAnesthesia { get; set; }
        public EvaluationRow? Evaluation { get; set; }
        public AnesthesiaCarePlanRow? CarePlan { get; set; }
        public AnestheticTechniqueRow? Technique { get; set; }
        public List<IntraOpReadingRow> IntraOp { get; } = [];
        public PostOpAnesthNoteRow? PostOpNotes { get; set; }
        public OperativeReportRow? Operative { get; set; }
        public NursingOpReportRow? Nursing { get; set; }
        public List<SpecimenRow> Specimens { get; } = [];
        public List<ImplantRow> Implants { get; } = [];
        public List<TeamMemberRow> Team { get; } = [];
        public AldreteRow? Aldrete { get; set; }
        public List<RecoveryMedRow> Meds { get; } = [];
        public RecoveryAirwayRow? Airway { get; set; }
        public RecoveryNoteRow? RecoveryNote { get; set; }
        public List<AldreteRoundRow> Rounds { get; } = [];
        public ApprovalRow? Approval { get; set; }
        public List<RadReportRow> Radiology { get; } = [];
        public AppointmentRow? Appointment { get; set; }
        public PreInductionRow? PreInduction { get; set; }

        public Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct) => Task.FromResult(Core);
        public Task<JourneyCoreRow?> CoreByRequestAsync(int doctorId, int admissionRequestNo, CancellationToken ct) =>
            Task.FromResult(Core is { } c && c.AdmissionRequestNo == admissionRequestNo ? c : null);
        public Task<AdmissionRequestDetailRow?> AdmissionRequestAsync(int admissionRequestNo, CancellationToken ct) => Task.FromResult(Request);
        public Task<AdmissionDetailRow?> AdmissionAsync(int admissionNo, CancellationToken ct) => Task.FromResult(Admission);
        public Task<IReadOnlyList<LabOrderRow>> LabOrdersAsync(byte patientType, int patientId, int admissionNo, CancellationToken ct) => Task.FromResult<IReadOnlyList<LabOrderRow>>(Orders);
        public Task<IReadOnlyList<LabResultRow>> LabResultsAsync(IReadOnlyCollection<int> orderNos, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LabResultRow>>(Results.Where(r => orderNos.Contains(r.OrderNo)).ToList());
        public Task<IReadOnlyList<JourneyVitalRow>> VitalsAsync(int admissionNo, CancellationToken ct) => Task.FromResult<IReadOnlyList<JourneyVitalRow>>(Vitals);
        public Task<IReadOnlyList<ChecklistRow>> PreOpChecklistAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ChecklistRow>>(Checklist);
        public Task<SafetyChecklistRow?> SafetyChecklistAsync(int reservationId, CancellationToken ct) => Task.FromResult(Safety);
        public Task<IReadOnlyList<ConsentRow>> ConsentsAsync(int patientId, DateTime? from, DateTime? to, CancellationToken ct) => Task.FromResult<IReadOnlyList<ConsentRow>>(Consents);
        public Task<PreAnesthesiaRow?> PreAnesthesiaAsync(int admissionRequestNo, int reservationId, CancellationToken ct) => Task.FromResult(PreAnesthesia);
        public Task<EvaluationRow?> EvaluationAsync(int admissionRequestNo, int reservationId, CancellationToken ct) => Task.FromResult(Evaluation);
        public Task<AnesthesiaCarePlanRow?> CarePlanAsync(int reservationId, CancellationToken ct) => Task.FromResult(CarePlan);
        public Task<AnestheticTechniqueRow?> TechniqueAsync(int reservationId, CancellationToken ct) => Task.FromResult(Technique);
        public Task<IReadOnlyList<IntraOpReadingRow>> IntraOpReadingsAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<IntraOpReadingRow>>(IntraOp);
        public Task<PostOpAnesthNoteRow?> PostOpAnesthNotesAsync(int reservationId, CancellationToken ct) => Task.FromResult(PostOpNotes);
        public Task<OperativeReportRow?> OperativeReportAsync(int reservationId, CancellationToken ct) => Task.FromResult(Operative);
        public Task<NursingOpReportRow?> NursingReportAsync(int reservationId, CancellationToken ct) => Task.FromResult(Nursing);
        public Task<IReadOnlyList<SpecimenRow>> SpecimensAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<SpecimenRow>>(Specimens);
        public Task<IReadOnlyList<ImplantRow>> ImplantsAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ImplantRow>>(Implants);
        public Task<IReadOnlyList<TeamMemberRow>> TeamAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<TeamMemberRow>>(Team);
        public Task<AldreteRow?> AldreteAsync(int reservationId, CancellationToken ct) => Task.FromResult(Aldrete);
        public Task<IReadOnlyList<RecoveryMedRow>> RecoveryMedsAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecoveryMedRow>>(Meds);
        public Task<RecoveryAirwayRow?> RecoveryAirwayAsync(int reservationId, CancellationToken ct) => Task.FromResult(Airway);
        public Task<RecoveryNoteRow?> RecoveryNoteAsync(int reservationId, CancellationToken ct) => Task.FromResult(RecoveryNote);
        public Task<IReadOnlyList<AldreteRoundRow>> AldreteRoundsAsync(int reservationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<AldreteRoundRow>>(Rounds);
        public Task<ApprovalRow?> ApprovalAsync(int admissionRequestNo, int admissionNo, CancellationToken ct) => Task.FromResult(Approval);
        public Task<IReadOnlyList<RadReportRow>> RadiologyAsync(byte patientType, int patientId, DateTime from, DateTime toExclusive, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RadReportRow>>(Radiology);
        public Task<AppointmentRow?> AppointmentAsync(int admissionRequestNo, CancellationToken ct) => Task.FromResult(Appointment);
        public Task<PreInductionRow?> PreInductionAsync(int reservationId, CancellationToken ct) => Task.FromResult(PreInduction);
        public AntibioticRow? Antibiotic { get; set; }
        public Task<AntibioticRow?> AntibioticAsync(int reservationId, CancellationToken ct) => Task.FromResult(Antibiotic);
        public DischargeRow? Discharge { get; set; }
        public List<DischargeDiagnosisRow> DischargeDiagnoses { get; } = [];
        public Task<DischargeRow?> DischargeAsync(int admissionNo, CancellationToken ct) => Task.FromResult(Discharge);
        public Task<IReadOnlyList<DischargeDiagnosisRow>> DischargeDiagnosesAsync(int admissionNo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DischargeDiagnosisRow>>(DischargeDiagnoses);
    }

    private static JourneyCoreRow SampleCore() => new()
    {
        ReservationId = 1, AdmissionRequestNo = 10, AdmissionNo = 20, PatientType = 1, PatientId = 300001,
        PatientName = "Ahmed  Example", OperationDate = OpDay, TimeStart = "09:00", TimeEnd = "11:00",
        ActualStart = "09:10", ActualEnd = "11:20", AnesthesiaStart = "08:55", AnesthesiaEnd = "11:30",
        AnesthesiaType = 1, Asa = "2", Theatre = "OR 1", SurgeonId = 1001, Surgeon = "Dr. Sara Malik",
        Anaesthetist = "Dr. Maya Aziz", Procedures = "030101 - Laparoscopic cholecystectomy\n",
        BookedOn = OpDay.AddDays(-3), ConfirmedOn = OpDay.AddDays(-2), BookingNo = 50001, Priority = 2,
    };

    private static Task<JourneyDto> Build(Fake f, bool requireCore = true, DashboardOptions? dashboard = null)
    {
        if (requireCore && f.Core is null) f.Core = SampleCore();
        return new JourneyService(f, Options.Create(new JourneyOptions
        {
            AnesthesiaTypes = new Dictionary<int, string> { [1] = "General" },
            IdVerificationItemIds = [1], GeneralConsentIds = [3],
        }), Options.Create(dashboard ?? new DashboardOptions()), Options.Create(new PlanningOptions())).BuildAsync(1001, 1, Now, CancellationToken.None);
    }

    [Fact]
    public async Task Steps_follow_the_sme_or_flow_then_after_surgery()
    {
        var f = new Fake();
        var j = await Build(f);
        Assert.Equal(OrFlow.Steps.Select(s => s.Id).Concat(OrFlow.AfterSteps.Select(s => s.Id)), j.Steps.Select(s => s.Id));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], j.Steps.Select(s => s.Number)); // admission and booking, theatre and recovery: one step each
        Assert.Equal(["postop-vitals", "postop-labs", "discharge"], j.Steps.Where(s => s.AfterSurgery).Select(s => s.Id));
        Assert.All(j.Steps.Where(s => s.Status == "missing"), s => Assert.False(string.IsNullOrEmpty(s.MissingMessage)));
        Assert.NotEqual("done", Step(j, "admission-booking").Status); // reservation confirmed, but not admitted
        Assert.Contains(Step(j, "admission-booking").Sections, s => s.Title == "OR reservation"); // the confirmed reservation is shown
        Assert.Equal("done", Step(j, "or").Status);                // no room times in HIS: out of theatre at the end of surgery
        Assert.Equal("pending", Step(j, "ward-handover").Status);  // surgery ended, no handover or operative report yet
        Assert.Equal("missing", Step(j, "anaesthesia-eval").Status);
        Assert.Equal("Ahmed Example", j.Header.PatientName);
    }

    [Fact]
    public async Task Admission_request_is_done_once_the_procedure_is_scheduled()
    {
        var f = new Fake { Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-6), Diagnosis = "Gallstones" } };
        // The OR reserved directly, with no OT booking request (day-case packages): scheduled all the same.
        f.Core = new JourneyCoreRow { ReservationId = 1, AdmissionRequestNo = 10, PatientType = 1, PatientId = 1, OperationDate = OpDay };
        var direct = Step(await Build(f), "admission-request");
        Assert.Equal("done", direct.Status);
        Assert.Contains("OR reserved without a booking request", direct.What);
        // A cancelled reservation with no booking request: not scheduled.
        f.Core = new JourneyCoreRow { ReservationId = 1, AdmissionRequestNo = 10, PatientType = 1, PatientId = 1, OperationDate = OpDay, Status = 4 };
        Assert.Equal("pending", Step(await Build(f), "admission-request").Status);

        f.Core = SampleCore();
        var step = Step(await Build(f), "admission-request");
        Assert.Equal("done", step.Status);
        Assert.Contains("OT booking 50001", step.What);
    }

    [Fact]
    public async Task Booking_confirmation_waits_for_the_reservation_to_be_confirmed()
    {
        var core = SampleCore();
        var f = new Fake { Core = new JourneyCoreRow
        {
            ReservationId = core.ReservationId, AdmissionRequestNo = core.AdmissionRequestNo, PatientId = core.PatientId, PatientType = 1,
            OperationDate = OpDay, BookingNo = 50001, BookingRequestDate = OpDay.AddDays(-5), BookingStatus = 79,
        } };
        var j = await Build(f);
        Assert.NotEqual("done", Step(j, "admission-booking").Status);
        Assert.Contains("not yet confirmed", Step(j, "admission-booking").What ?? Step(j, "admission-booking").MissingMessage);
        Assert.Equal("missing", Step(j, "or").Status);
        Assert.Equal("missing", Step(j, "ward-handover").Status);
    }

    [Theory]
    [InlineData(9, "Approved", "done", null)]
    [InlineData(8, "Partially approved", "done", null)]
    [InlineData(67, "Submitted", "pending", null)]
    [InlineData(10, "Disapproved", "pending", "Rejected by the insurer")]
    public async Task Coordinator_follow_up_reads_the_insurers_answer(int code, string label, string approvalStatus, string? warning)
    {
        var f = new Fake
        {
            Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-6), CompanyId = 301 },
            Approval = new ApprovalRow { ApprovalNo = 1, Status = code, StatusLabel = label, SubmittedOn = OpDay.AddDays(-5) },
            Orders = { new LabOrderRow { OrderNo = 1, OrderDate = OpDay.AddDays(-1) } },
            Results = { new LabResultRow { OrderNo = 1, LineItemNo = 1, TestCode = "HB", Value = "13", ResultedOn = OpDay.AddDays(-1).AddHours(2) } },
            Radiology = { new RadReportRow { Study = "Chest X-ray", StudyOn = OpDay.AddDays(-2), Reported = true, ReportedOn = OpDay.AddDays(-2).AddHours(3) } },
            Appointment = new AppointmentRow { Date = OpDay.AddDays(-2), TimeStart = "10:00" },
        };
        var step = Step(await Build(f), "coordinator");
        Assert.Equal(approvalStatus, step.Status); // labs, radiology and appointment are all done: the approval decides
        Assert.Equal(warning, step.Warning);
    }

    [Fact]
    public async Task Coordinator_follow_up_for_a_cash_patient_needs_no_approval_but_waits_on_radiology()
    {
        var f = new Fake
        {
            Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-6) },
            Radiology = { new RadReportRow { Study = "Ultrasound abdomen", StudyOn = OpDay.AddDays(-2), Reported = false } },
            Appointment = new AppointmentRow { Date = OpDay.AddDays(-2) },
        };
        var step = Step(await Build(f), "coordinator");
        Assert.Equal("pending", step.Status);
        Assert.Contains("radiology report(s) awaited", step.What);
        Assert.DoesNotContain("pproval", step.What);
    }

    [Fact]
    public async Task Evaluation_is_done_when_fit_and_flagged_when_unfit()
    {
        var f = new Fake { PreAnesthesia = new PreAnesthesiaRow { Allergies = "None" } };
        Assert.Equal("pending", Step(await Build(f), "anaesthesia-eval").Status);

        f.Evaluation = new EvaluationRow { ResultCode = 1, Result = "Fit for anaesthesia", Evaluator1 = "Dr. Maya Aziz", EvaluatorDate1 = OpDay.AddDays(-2),
            FromClinic = true, ConsentTaken = true, NpoPerGuidelines = true };
        var eval = Step(await Build(f), "anaesthesia-eval");
        Assert.Equal("done", eval.Status);
        Assert.Equal("Fit for anaesthesia · consent taken, NPO per guidelines", eval.What);
        Assert.Equal("Dr. Maya Aziz", eval.Who);
        Assert.Null(eval.Warning);

        f.Evaluation = new EvaluationRow { ResultCode = 3, Result = "Not fit, deferred", EvaluatorDate1 = OpDay.AddDays(-2) };
        eval = Step(await Build(f), "anaesthesia-eval");
        Assert.Equal("pending", eval.Status);
        Assert.Equal("Unfit for surgery: Not fit, deferred", eval.Warning);
    }

    [Fact]
    public async Task Admission_and_booking_waits_on_the_general_consent()
    {
        var f = new Fake { Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1), RoomId = "STAY ROOM", BedId = "ppppp" } };
        var admitted = Step(await Build(f), "admission-booking");
        Assert.Equal("pending", admitted.Status);
        Assert.Equal("Room STAY ROOM, bed ppppp · general consent not signed", admitted.What); // the booking part is done: not listed

        f.Consents.Add(new ConsentRow { ConsentId = 3, ConsentName = "General consent", SignedOn = OpDay.AddDays(-1) });
        admitted = Step(await Build(f), "admission-booking");
        Assert.Equal("done", admitted.Status);
        Assert.StartsWith("Room STAY ROOM, bed ppppp · ", admitted.What);
        Assert.Contains(admitted.Sections, s => s.Title == "Admission");      // the admission's sections
        Assert.Contains(admitted.Sections, s => s.Title == "OR reservation"); // then the booking's

        f.Consents.Clear();
        f.Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1), RoomId = "W2-201", ConsentTaken = true };
        Assert.StartsWith("Room W2-201 · ", Step(await Build(f), "admission-booking").What);
    }

    [Fact]
    public async Task Reception_needs_the_or_to_receive_the_ward_handover()
    {
        var core = SampleCore();
        var f = new Fake
        {
            Core = new JourneyCoreRow { ReservationId = 1, AdmissionRequestNo = 10, PatientType = 1, PatientId = 1, OperationDate = OpDay, ConfirmedOn = OpDay.AddDays(-2) },
            Checklist =
            {
                new ChecklistRow { LineItemId = 1, IsYes = false, Comments = "Wristband missing", EndorsedOn = OpDay.AddHours(-6), EndorsedBy = "Nurse A" },
                new ChecklistRow { LineItemId = 2, ItemText = "Consent signed", ItemGroup = "Consent", IsYes = true, EndorsedOn = OpDay.AddHours(-6), EndorsedBy = "Nurse A" },
            },
        };
        var step = Step(await Build(f), "or-reception");
        Assert.Equal("pending", step.Status);
        Assert.Equal("Pre-op checklist: 1 item(s) answered No", step.Warning);
        var items = step.Sections.Single(s => s.Title == "Pre-op checklist").Rows!;
        Assert.Equal("Item 1 (ID check)", items[0]["Item"]);                  // no wording in HIS: the item number
        Assert.Equal(("Consent signed", "Yes"), (items[1]["Item"], items[1]["Answer"]));
        Assert.Equal(["Item", "Answer", "Comments"], items[0].Keys);

        f.Checklist[0] = new ChecklistRow { LineItemId = 1, IsYes = true, EndorsedOn = OpDay.AddHours(-6), ReceivedOn = OpDay.AddHours(7), ReceivedBy = "Nurse B" };
        step = Step(await Build(f), "or-reception");
        Assert.Equal("done", step.Status);
        Assert.Equal("Nurse B", step.Who);
        Assert.Contains(step.Sections[0].Fields, x => x.Label == "ID verification" && x.Value == "Verified");
        _ = core;
    }

    [Fact]
    public async Task Holding_area_is_done_when_surgeon_and_anaesthetist_confirm()
    {
        // Still before theatre (no anaesthesia or surgery yet): one confirmation is not enough.
        var before = SampleCore();
        before = new JourneyCoreRow { ReservationId = before.ReservationId, AdmissionRequestNo = before.AdmissionRequestNo, AdmissionNo = before.AdmissionNo,
            PatientType = before.PatientType, PatientId = before.PatientId, OperationDate = OpDay, TimeStart = "09:00", TimeEnd = "11:00", SurgeonId = 1001 };
        var f = new Fake { Core = before, Safety = new SafetyChecklistRow { DoctorVerifyOn = OpDay.AddHours(8), DoctorVerifyBy = "Dr. Sara Malik" } };
        Assert.Equal("pending", Step(await Build(f), "holding").Status);
        f.Core = SampleCore();
        f.Safety = new SafetyChecklistRow { DoctorVerifyOn = OpDay.AddHours(8), DoctorVerifyBy = "Dr. Sara Malik",
            AnaesthetistVerifyOn = OpDay.AddHours(8.2), AnaesthetistVerifyBy = "Dr. Maya Aziz" };
        f.PreInduction = new PreInductionRow { Npo = true, NpoSince = "Midnight", CreatedOn = OpDay.AddHours(8.3) };
        var step = Step(await Build(f), "holding");
        Assert.Equal("done", step.Status);
        Assert.Null(step.Warning);
    }

    [Fact]
    public async Task Holding_shows_the_pre_op_antibiotic_and_its_timing_before_incision()
    {
        // Incision (actual surgery start) is 09:10 on the OR day.
        async Task<Dictionary<string, string?>> Antibiotic(AntibioticRow? a)
        {
            var step = Step(await Build(new Fake { Antibiotic = a,
                Safety = new SafetyChecklistRow { DoctorVerifyOn = OpDay.AddHours(8), DoctorVerifyBy = "Dr. Sara Malik" } }), "holding");
            return step.Sections.Single(s => s.Title == "Pre-op antibiotic").Fields.ToDictionary(x => x.Label, x => x.Value);
        }

        Assert.Equal("Not recorded in HIS", (await Antibiotic(null))["Given"]);
        var ok = await Antibiotic(new AntibioticRow { Given = true, Antibiotic = "Cefazolin 2 g IV", GivenAt = OpDay.AddHours(8.75) });
        Assert.Equal(("Yes", "Cefazolin 2 g IV", "2026-12-04 08:45", "25 min before incision (within 60 min)"),
            (ok["Given"], ok["Antibiotic"], ok["Given at"], ok["Before incision"]));
        Assert.Equal("1 h 40 min before incision (more than the 60-minute target)",
            (await Antibiotic(new AntibioticRow { Given = true, GivenAt = OpDay.AddHours(7.5) }))["Before incision"]);
        Assert.Equal("10 min after incision (should be before)",
            (await Antibiotic(new AntibioticRow { Given = true, GivenAt = OpDay.AddHours(9 + 20 / 60.0) }))["Before incision"]);
        // HIS keeping the time alone (on 1900-01-01): it is on the OR date.
        var timeOnly = await Antibiotic(new AntibioticRow { Given = true, GivenAt = new DateTime(1900, 1, 1, 8, 40, 0) });
        Assert.Equal(("2026-12-04 08:40", "30 min before incision (within 60 min)"), (timeOnly["Given at"], timeOnly["Before incision"]));
        var no = await Antibiotic(new AntibioticRow { Given = false });
        Assert.Equal(("No", null), (no["Given"], no["Before incision"]));
    }

    [Fact]
    public async Task Intra_procedure_has_five_times_and_is_done_at_room_out()
    {
        var f = new Fake { PreInduction = new PreInductionRow { RoomIn = OpDay.AddHours(8.5) } };
        var step = Step(await Build(f), "or");
        Assert.Equal("pending", step.Status); // surgery has ended, but with room times in HIS the step ends at room out
        Assert.Equal("Surgery ended, still in theatre", step.What);
        f.PreInduction = new PreInductionRow { RoomIn = OpDay.AddHours(8.5), RoomOut = OpDay.AddHours(11.75) };
        step = Step(await Build(f), "or");
        Assert.Equal("done", step.Status);
        Assert.Equal(OpDay.AddHours(11.75), step.When);
        var times = step.Sections.Single(s => s.Title == "OR Timeline").Rows!;
        Assert.Equal(["Room time in", "Anaesthesia start", "Surgery start", "Surgery end", "Anaesthesia end", "Room time out"], times.Select(r => r["Time"]));
        Assert.Contains(step.Sections.Single(s => s.Title == "Durations").Fields, x => x.Label == "In the OR (room in to out)" && x.Value == "195 min");
        Assert.Null(step.Warning);

        f.PreInduction = new PreInductionRow { RoomIn = OpDay.AddHours(9.5), RoomOut = OpDay.AddHours(11.75) }; // in the room after anaesthesia started
        Assert.Equal("Anaesthesia start is before room time in", Step(await Build(f), "or").Warning);
    }

    [Fact]
    public async Task Intra_procedure_is_pending_until_room_out_when_room_times_are_recorded()
    {
        var core = SampleCore();
        var f = new Fake
        {
            Core = new JourneyCoreRow { ReservationId = 1, AdmissionRequestNo = 10, PatientType = 1, PatientId = 1, OperationDate = OpDay,
                TimeStart = "09:00", ActualStart = "09:10", AnesthesiaStart = "08:55" },
            PreInduction = new PreInductionRow { RoomIn = OpDay.AddHours(8.75) },
        };
        var step = Step(await Build(f), "or");
        Assert.Equal("pending", step.Status);
        Assert.Equal("In surgery", step.What);
        _ = core;
    }

    [Fact]
    public async Task Operation_room_is_done_when_the_aldrete_discharge_criteria_are_met()
    {
        var f = new Fake { Rounds = { new AldreteRoundRow { Round = 1, Total = 8, At = OpDay.AddHours(11.8) } } };
        var step = Step(await Build(f), "or");
        Assert.Equal("pending", step.Status);
        Assert.EndsWith("· Aldrete 8, below 9", step.What);
        Assert.Contains(step.Sections, s => s.Title == "OR Timeline");          // the theatre's sections
        Assert.Contains(step.Sections, s => s.Title == "Aldrete scores"); // then the recovery's

        f.Rounds.Add(new AldreteRoundRow { Round = 2, Total = 10, At = OpDay.AddHours(12.5) });
        f.RecoveryNote = new RecoveryNoteRow { DischargeScore = 10, NoteDate = OpDay.AddHours(13), Nurse = "Nurse C", AnalgesiaPlan = "Paracetamol" };
        step = Step(await Build(f), "or");
        Assert.Equal("done", step.Status);
        Assert.EndsWith("· Aldrete 10, discharge criteria met", step.What);
        Assert.Equal(OpDay.AddHours(13), step.When);
    }

    [Fact]
    public async Task Ward_handover_needs_the_transfer_and_the_procedure_notes()
    {
        var f = new Fake { Operative = new OperativeReportRow { Surgeon = "Dr. Sara Malik", NoteDate = OpDay.AddHours(12), PostOpInstruction = "Routine" } };
        var step = Step(await Build(f), "ward-handover");
        Assert.Equal("pending", step.Status);
        Assert.Equal("Procedure notes written, handover not recorded", step.What);

        f.RecoveryNote = new RecoveryNoteRow { TransferredTo = "Ward", WardNurse = "Nurse D", NoteDate = OpDay.AddHours(13), Nurse = "Nurse C" };
        step = Step(await Build(f), "ward-handover");
        Assert.Equal("done", step.Status);
        Assert.Equal("Handed over to ward", step.What);
        Assert.Equal("Nurse D", step.Who);
        Assert.Contains(step.Sections, s => s.Title == "Post-op instructions");
    }

    [Fact]
    public async Task Labs_and_vitals_split_pre_and_post_by_surgery_times()
    {
        var f = new Fake
        {
            Orders =
            {
                new LabOrderRow { OrderNo = 1, OrderDate = OpDay.AddDays(-1).AddHours(7), OrderingDoctor = "Dr. Sara Malik", Status = 2 },
                new LabOrderRow { OrderNo = 2, OrderDate = OpDay.AddDays(1).AddHours(7), OrderingDoctor = "Dr. Sara Malik", Status = 2 },
            },
            Results =
            {
                new LabResultRow { OrderNo = 1, LineItemNo = 1, TestId = 1, TestCode = "HB", TestName = "Haemoglobin", Value = "13.2", Range = "12 - 16 g/dL", ResultedOn = OpDay.AddDays(-1).AddHours(9) },
                new LabResultRow { OrderNo = 2, LineItemNo = 1, TestId = 1, TestCode = "HB", TestName = "Haemoglobin", Value = "10.1", Range = "12 - 16 g/dL", Flag = "L", ResultedOn = OpDay.AddDays(1).AddHours(9) },
            },
            Vitals =
            {
                new JourneyVitalRow { AdmissionNo = 20, LineItemNo = 1, VitalSignDate = OpDay.AddDays(-1).AddHours(18), ActualTimeTaken = "18:05", Systolic = 120, Diastolic = 80, Pulse = 72, Spo2 = 98, Hews = 0, Nurse = "Nurse A" },
                new JourneyVitalRow { AdmissionNo = 20, LineItemNo = 2, VitalSignDate = OpDay.AddHours(14), ActualTimeTaken = "14:05", Systolic = 110, Diastolic = 70, Pulse = 88, Spo2 = 96, Hews = 3, Nurse = "Nurse B" },
            },
        };
        var j = await Build(f);
        var checks = Step(j, "coordinator").Sections.Single(s => s.Title == "Checks").Rows!;
        Assert.Equal("Done", checks.Single(r => r["Check"] == "Labs and radiology")["Status"]);
        Assert.Equal("done", Step(j, "postop-labs").Status);
        Assert.Contains(Step(j, "or-reception").Sections, s => s.Title == "Pre-op vitals");
        Assert.Equal("done", Step(j, "postop-vitals").Status);

        var hb = j.Comparison.Single(c => c.Key == "HB");
        Assert.Equal("13.2", hb.PreValue);
        Assert.Equal("10.1", hb.PostValue);
        Assert.Equal("down", hb.Direction);
        Assert.Contains("▼", hb.Change);
        Assert.True(hb.Highlight);

        var pulse = j.Comparison.Single(c => c.Key == "pulse");
        Assert.Equal("72", pulse.PreValue);
        Assert.Equal("88", pulse.PostValue);
        Assert.DoesNotContain(j.Comparison, c => c.Key == "temperature"); // no value on either side: left out
        Assert.All(j.Comparison, c => Assert.True(c.PreValue is not null || c.PostValue is not null));
    }

    [Fact]
    public async Task Pre_op_labs_without_results_are_pending()
    {
        var f = new Fake { Orders = { new LabOrderRow { OrderNo = 1, OrderDate = OpDay.AddDays(-1).AddHours(7), Status = 1 } } };
        Assert.Contains("1 lab order(s) awaiting results", Step(await Build(f), "coordinator").What);
    }

    // ── 11. Discharge ──

    private static AdmissionDetailRow Admitted(DateTime? discharged = null) =>
        new() { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1).AddHours(8), DischargeDate = discharged };

    [Fact]
    public async Task Discharge_is_missing_before_admission_and_without_a_plan()
    {
        Assert.Equal("Not admitted", Step(await Build(new Fake()), "discharge").MissingMessage);
        var step = Step(await Build(new Fake { Admission = Admitted() }), "discharge");
        Assert.Equal("missing", step.Status);
        Assert.Equal("Not recorded in HIS", step.MissingMessage);
    }

    [Fact]
    public async Task Discharge_is_pending_with_an_expected_date_then_a_written_summary()
    {
        var f = new Fake { Admission = Admitted(), Discharge = new DischargeRow { ExpectedDate = OpDay.AddDays(2).AddHours(12), PlannedOn = OpDay.AddDays(-1).AddHours(14), PlannedTo = "Home" } };
        var step = Step(await Build(f), "discharge");
        Assert.Equal("pending", step.Status);
        Assert.Equal("Expected discharge 6 Dec", step.What);
        Assert.Contains(step.Events, e => e.Label == "Expected discharge" && e.Planned);

        f.Discharge = new DischargeRow { ExpectedDate = OpDay.AddDays(2), DischargeNo = 400001, SummaryWrittenOn = OpDay.AddDays(1).AddHours(16), SummaryDoctor = "Dr. Sara Malik" };
        step = Step(await Build(f), "discharge");
        Assert.Equal("pending", step.Status);
        Assert.Equal("Discharge summary written, not yet discharged", step.What);
        Assert.Equal("Dr. Sara Malik", step.Who);
    }

    [Fact]
    public async Task Discharge_is_done_once_discharged_with_the_summary_diagnoses_and_nurse()
    {
        var out_ = OpDay.AddDays(2).AddHours(12);
        var f = new Fake
        {
            Admission = Admitted(out_),
            Discharge = new DischargeRow
            {
                DischargeNo = 400001, SummaryWrittenOn = out_.AddHours(-2), SummaryDoctor = "Dr. Sara Malik", Disposition = "Home",
                ConditionOnDischarge = @"{\rtf1\ansi{\fonttbl{\f0\fnil Verdana;}}\pard\f0\fs17 stable \par no bleeding \par }", Medicines = 2, NurseConfirmedOn = out_.AddMinutes(-30), Nurse = "Nurse Aisha Noor",
                FollowUpAppointment = out_.AddDays(7),
            },
        };
        f.DischargeDiagnoses.Add(new DischargeDiagnosisRow { Code = "K80.20", Description = "Calculus of gallbladder", Primary = true });
        var step = Step(await Build(f), "discharge");
        Assert.Equal("done", step.Status);
        Assert.Equal("Discharged 6 Dec 12:00 · Home", step.What);
        Assert.Equal(out_, step.When);
        Assert.Null(step.Warning);
        Assert.Equal(["Discharge summary", "Discharge diagnoses", "Nurse's discharge"], step.Sections.Select(s => s.Title));
        var summary = step.Sections[0].Fields.ToDictionary(x => x.Label, x => x.Value);
        Assert.Equal("3", summary["Days in hospital"]);        // admitted the day before surgery, out two days after
        Assert.Equal("2 prescribed", summary["Take-home medicines"]);
        Assert.Equal("• Stable\n• No bleeding", summary["Condition on discharge"]);   // HIS rich text, read to lines
        Assert.Equal("Yes", step.Sections[1].Rows![0]["Primary"]);
        Assert.Equal(["Discharge summary written", "Nurse's discharge", "Discharged", "Follow-up appointment"], step.Events.Select(e => e.Label));
    }

    [Fact]
    public async Task A_patient_who_died_or_left_against_advice_gets_a_warning()
    {
        var f = new Fake { Admission = Admitted(OpDay.AddDays(1)), Discharge = new DischargeRow { DischargeNo = 1, Died = true, Disposition = "Home" } };
        var step = Step(await Build(f), "discharge");
        Assert.Equal("Patient died", step.Warning);
        Assert.EndsWith("· Died", step.What);
        f.Discharge = new DischargeRow { DischargeNo = 1, AgainstAdvice = true };
        Assert.Equal("Left against medical advice", Step(await Build(f), "discharge").Warning);
    }

    [Fact]
    public async Task Discharge_falls_back_to_the_summary_actual_discharge_date()
    {
        var f = new Fake { Admission = Admitted(), Discharge = new DischargeRow { DischargeNo = 1, ActualDischargeDate = OpDay.AddDays(2).AddHours(11) } };
        Assert.Equal("done", Step(await Build(f), "discharge").Status);
    }

    [Fact]
    public async Task Post_op_vitals_put_only_the_first_and_latest_reading_on_the_timeline()
    {
        var f = new Fake();
        for (var h = 0; h < 6; h++)
            f.Vitals.Add(new JourneyVitalRow { AdmissionNo = 20, LineItemNo = h + 1, VitalSignDate = OpDay.AddHours(14 + h * 4), Systolic = 120 + h, Diastolic = 80, Pulse = 70 + h });
        var step = Step(await Build(f), "postop-vitals");
        Assert.Equal(["First vitals: BP 120/80, pulse 70", "Latest vitals: BP 125/80, pulse 75"], step.Events.Select(e => e.Label));
        Assert.Equal("5 readings since the first", step.Events[1].Note);
        Assert.Equal(7, step.Sections.Single().Rows![0].Count);   // the Readings table keeps all six readings (and the measure column)

        f.Vitals.RemoveRange(1, 5);
        Assert.Equal(["First vitals: BP 120/80, pulse 70"], Step(await Build(f), "postop-vitals").Events.Select(e => e.Label));
    }

    private static JourneyStep Step(JourneyDto j, string id) => j.Steps.Single(s => s.Id == id);

    [Fact]
    public async Task Surgery_longer_than_its_standard_or_time_is_flagged_past_the_tolerance()
    {
        // The sample surgery runs 09:10 to 11:20: 130 min. Tolerance: 20 min by default.
        static JourneyCoreRow With(int? standard)
        {
            var c = SampleCore();
            return new JourneyCoreRow
            {
                ReservationId = c.ReservationId, AdmissionRequestNo = c.AdmissionRequestNo, AdmissionNo = c.AdmissionNo, PatientType = c.PatientType,
                PatientId = c.PatientId, PatientName = c.PatientName, OperationDate = c.OperationDate, TimeStart = c.TimeStart, TimeEnd = c.TimeEnd,
                ActualStart = c.ActualStart, ActualEnd = c.ActualEnd, AnesthesiaStart = c.AnesthesiaStart, AnesthesiaEnd = c.AnesthesiaEnd,
                SurgeonId = c.SurgeonId, Surgeon = c.Surgeon, Procedures = c.Procedures, StandardMinutes = standard,
            };
        }
        static JourneyField Surgery(JourneyStep s) => s.Sections.Single(x => x.Title == "Durations").Fields.Single(x => x.Label == "Surgery");
        static string? Standard(JourneyStep s) => s.Sections.Single(x => x.Title == "Durations").Fields.Single(x => x.Label == "Standard time").Value;

        var over = Step(await Build(new Fake { Core = With(90) }), "or");
        Assert.Equal(("130 min (40 min over standard)", "warn"), (Surgery(over).Value, Surgery(over).Tone));
        Assert.Equal("90 min", Standard(over));
        Assert.Contains("surgery 40 min over standard", over.What);

        var within = Step(await Build(new Fake { Core = With(120) }), "or"); // 10 min over: within 20
        Assert.Equal(("130 min", null), (Surgery(within).Value, Surgery(within).Tone));
        Assert.DoesNotContain("over standard", within.What);

        var strict = Step(await Build(new Fake { Core = With(120) }, dashboard: new DashboardOptions { OrStandardToleranceMinutes = 0 }), "or");
        Assert.Equal("warn", Surgery(strict).Tone);

        var none = Step(await Build(new Fake { Core = With(null) }), "or"); // HIS has no standard time: nothing to compare
        Assert.Null(Surgery(none).Tone);
        Assert.Null(Standard(none));
    }

    [Fact]
    public async Task Unknown_reservation_is_not_found()
    {
        var f = new Fake { Core = null };
        var ex = await Assert.ThrowsAsync<OrTracker.Api.AppError>(() => Build(f, requireCore: false));
        Assert.Equal(404, ex.Status);
    }

    [Fact]
    public void Aldrete_scores_are_a_pivot_of_the_criteria_with_the_total_and_the_discharge_criteria()
    {
        var rows = JourneyService.AldretePivot(
        [
            new AldreteRoundRow { Round = 1, Time = "15:55", Total = 8, Score1 = 2, Score2 = 2, Score3 = 2, Score4 = 1, Score5 = 1 },
            new AldreteRoundRow { Round = 2, Time = "16:40", Total = 10, Score1 = 2, Score2 = 2, Score3 = 2, Score4 = 2, Score5 = 2 },
        ], new Dictionary<int, string> { [1] = "Activity", [4] = "Consciousness" }, 9);
        Assert.Equal(["Criterion", "15:55", "16:40"], rows[0].Keys);
        Assert.Equal(["Activity", "Criterion 2", "Criterion 3", "Consciousness", "Criterion 5", "Total", "Ready to leave (≥ 9)"], rows.Select(r => r["Criterion"]));
        Assert.Equal(("1", "2"), (rows[3]["15:55"], rows[3]["16:40"]));
        Assert.Equal(("8 / 10", "10 / 10"), (rows[5]["15:55"], rows[5]["16:40"]));
        Assert.Equal(("No", "Yes"), (rows[6]["15:55"], rows[6]["16:40"]));

        // No per-criterion scores (totals only): just the total and the discharge rows.
        Assert.Equal(["Total", "Ready to leave (≥ 9)"], JourneyService.AldretePivot([new AldreteRoundRow { Round = 1, Total = 9 }],
            new Dictionary<int, string>(), 9).Select(r => r["Criterion"]));
    }

    [Theory]
    [InlineData("1555", "15:55")]      // HIS keeps some times without a colon: never an all-digit column (the browser would put it first)
    [InlineData("0905", "09:05")]
    [InlineData("3:55 PM", "15:55")]
    [InlineData(" 15:55 ", "15:55")]
    [InlineData("12345", "at 12345")]  // not a time, still not all digits
    [InlineData("Arrival", "Arrival")]
    [InlineData(null, null)]
    public void Pivot_time_columns_read_as_times(string? time, string? column) =>
        Assert.Equal(column, JourneyService.TimeColumn(time));

    [Fact]
    public void Aldrete_columns_from_times_without_a_colon_keep_the_criterion_first()
    {
        var rows = JourneyService.AldretePivot([new AldreteRoundRow { Round = 1, Time = "1555", Total = 9, Score1 = 2 }],
            new Dictionary<int, string> { [1] = "Activity" }, 9);
        Assert.Equal(["Criterion", "15:55"], rows[0].Keys);
    }

    [Fact]
    public void Lab_orders_list_their_tests_by_name()
    {
        Assert.Equal("Haemoglobin, Creatinine, K", JourneyService.LabTestNames(
        [
            new LabResultRow { LineItemNo = 2, TestCode = "CREAT", TestName = "Creatinine" },
            new LabResultRow { LineItemNo = 1, TestCode = "HB", TestName = " Haemoglobin " },
            new LabResultRow { LineItemNo = 3, TestCode = "K" },                              // no name in HIS: the code
            new LabResultRow { LineItemNo = 4, TestCode = "HB", TestName = "Haemoglobin" },   // listed once
        ]));
        Assert.Null(JourneyService.LabTestNames([]));
    }

    [Fact]
    public void Post_op_readings_are_a_pivot_with_the_times_across()
    {
        var at = new DateTime(2026, 12, 8, 14, 0, 0);
        var rows = JourneyService.VitalsPivot(
        [
            (new JourneyVitalRow { Systolic = 120, Diastolic = 80, Pulse = 72, Nurse = "Ann" }, at),
            (new JourneyVitalRow { Pulse = 76, Spo2 = 98, Nurse = "Ann" }, at.AddHours(2)),
        ]);
        Assert.Equal(["Type", "08 Dec 14:00", "08 Dec 16:00"], rows[0].Keys);
        Assert.Equal(["Nurse", "BP", "Pulse", "SpO₂"], rows.Select(r => r["Type"]));   // measures never read are left out
        Assert.Equal(["120/80", null], new[] { rows[1]["08 Dec 14:00"], rows[1]["08 Dec 16:00"] });
        Assert.Equal(["72", "76"], new[] { rows[2]["08 Dec 14:00"], rows[2]["08 Dec 16:00"] });
    }

    [Fact]
    public void Intra_op_monitoring_is_a_pivot_with_the_times_across()
    {
        var rows = JourneyService.IntraOpPivot(
        [
            new IntraOpReadingRow { Time = "08:55", ReadingType = "SEV", ReadingValue = "2", Unit = "%" },
            new IntraOpReadingRow { Time = "08:55", ReadingType = "HR", ReadingValue = "78", Unit = "bpm" },
            new IntraOpReadingRow { Time = "09:00", ReadingType = "SEV", ReadingValue = "2.2", Unit = "%" },
            new IntraOpReadingRow { Time = "09:05", ReadingType = "HR", ReadingValue = "80", Unit = "bpm" },
            new IntraOpReadingRow { Time = "09:05", ReadingType = "HR", ReadingValue = "82", Unit = "bpm" },
        ]);
        Assert.Equal(["Type", "08:55", "09:00", "09:05"], rows[0].Keys);
        Assert.Equal(["SEV (%)", "HR (bpm)"], rows.Select(r => r["Type"]));
        Assert.Equal(["2", "2.2", null], new[] { rows[0]["08:55"], rows[0]["09:00"], rows[0]["09:05"] });
        Assert.Equal(["78", null, "80 / 82"], new[] { rows[1]["08:55"], rows[1]["09:00"], rows[1]["09:05"] });
    }

    // ── Each step's own timeline (Events) ──────────────────────────────────────────────────────────────

    /// <summary>The step's events as text; every event names one of the step's sections (the UI scrolls to it).</summary>
    private static string Events(JourneyStep s)
    {
        Assert.All(s.Events, e => Assert.Contains(e.Section, s.Sections.Select(x => x.Title)));
        return string.Join(" | ", s.Events.Select(e => $"{e.At:dd HH:mm} {e.Label}{(e.Planned ? " [planned]" : "")}{(e.Note is null ? "" : $" ({e.Note})")}"));
    }

    [Fact]
    public async Task Request_timeline_has_the_booking_the_request_and_the_planned_times()
    {
        var f = new Fake { Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-4).AddHours(12), ExpectedAdmission = OpDay.AddDays(-1).AddHours(8), RequestingDoctor = "Dr. Omar Haddad" } };
        f.Core = new JourneyCoreRow
        {
            ReservationId = 1, AdmissionRequestNo = 10, PatientType = 1, PatientId = 1, OperationDate = OpDay, BookingNo = 50001,
            BookingRequestDate = OpDay.AddDays(-4).AddHours(10), PlannedSurgery = OpDay.AddHours(9),
        };
        var step = Step(await Build(f), "admission-request");
        Assert.Equal("30 10:00 OT booking requested | 30 12:00 Admission requested | 03 08:00 Expected admission [planned] | 04 09:00 Planned surgery [planned]",
            Events(step));
        Assert.Equal("Dr. Omar Haddad", step.Events[1].Who);
    }

    [Fact]
    public async Task Coordinator_timeline_is_in_time_order_and_notes_an_approval_after_surgery_started()
    {
        var f = new Fake
        {
            Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-6), CompanyId = 301 },
            Approval = new ApprovalRow { ApprovalNo = 1, Status = 9, StatusLabel = "Approved", SubmittedOn = OpDay.AddDays(-5).AddHours(11), DecidedOn = OpDay.AddHours(14) },
            Orders = { new LabOrderRow { OrderNo = 1, OrderDate = OpDay.AddDays(-1).AddHours(7) } },
            Results = { new LabResultRow { OrderNo = 1, LineItemNo = 1, TestCode = "HB", Value = "13", ResultedOn = OpDay.AddDays(-1).AddHours(9) } },
        };
        var step = Step(await Build(f), "coordinator");
        Assert.Equal("29 11:00 Insurance approval submitted | 03 07:00 Pre-op labs ordered | 03 09:00 Pre-op labs resulted | 04 14:00 Insurance approved (After surgery started)",
            Events(step));

        // Not only on the timeline: the step and its Checks say so too, so "Done" doesn't read as "in place before surgery".
        Assert.Equal("Insurer decided 4 h 50 min after surgery started", step.Warning);
        Assert.Equal("Approved, after surgery started", step.Sections.Single(x => x.Title == "Checks").Rows!.First()["Detail"]);
    }

    [Fact]
    public async Task Holding_timeline_notes_an_antibiotic_recorded_long_after_it_was_given()
    {
        var f = new Fake
        {
            Safety = new SafetyChecklistRow { DoctorVerifyOn = OpDay.AddHours(8), DoctorVerifyBy = "Dr. Sara Malik", AnaesthetistVerifyOn = OpDay.AddHours(8).AddMinutes(10) },
            Antibiotic = new AntibioticRow { Given = true, Antibiotic = "Cefazolin 2 g", GivenAt = OpDay.AddHours(8).AddMinutes(25), RecordedOn = OpDay.AddHours(10).AddMinutes(30), RecordedBy = "Nurse Aisha Noor" },
        };
        var step = Step(await Build(f), "holding");
        Assert.Equal("04 08:00 Surgeon sign-in (WHO) | 04 08:10 Anaesthetist sign-in (WHO) | 04 08:25 Pre-op antibiotic given (Recorded 2 h 5 min later by Nurse Aisha Noor)",
            Events(step));

        // Recorded within the hour: no note.
        f.Antibiotic = new AntibioticRow { Given = true, GivenAt = OpDay.AddHours(8).AddMinutes(25), RecordedOn = OpDay.AddHours(9) };
        Assert.Null(Step(await Build(f), "holding").Events.Single(e => e.Label.StartsWith("Pre-op antibiotic")).Note);
    }

    [Fact]
    public async Task Operation_room_timeline_leaves_the_theatre_times_to_their_own_timeline()
    {
        var f = new Fake
        {
            PreInduction = new PreInductionRow { RoomIn = OpDay.AddHours(8).AddMinutes(40), RoomOut = OpDay.AddHours(11).AddMinutes(40) },
            Rounds = { new AldreteRoundRow { Round = 1, Total = 7, At = OpDay.AddHours(12) },
                new AldreteRoundRow { Round = 2, Total = 8, At = OpDay.AddHours(12).AddMinutes(20) }, // the middle round: not on the timeline
                new AldreteRoundRow { Round = 3, Total = 10, At = OpDay.AddHours(12).AddMinutes(45) } },
            RecoveryNote = new RecoveryNoteRow { NoteDate = OpDay.AddHours(13), Nurse = "Nurse Grace Thomas", DischargeScore = 10 },
        };
        var step = Step(await Build(f), "or");
        Assert.Equal(
            "04 09:00 Planned start [planned] (Surgery started 10 min later) | " +
            "04 12:00 Aldrete score 7/10 (Below 9: not ready to leave) | 04 12:45 Aldrete score 10/10 | 04 13:00 Discharged from recovery",
            Events(step));
        // Room in, anaesthesia, surgery and room out are on the OR Timeline section's horizontal timeline only.
        Assert.DoesNotContain(step.Events, e => e.Section == "OR Timeline");
    }

    [Fact]
    public async Task Admission_and_booking_timeline_merges_both_parts_in_time_order()
    {
        var f = new Fake
        {
            Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1).AddHours(8).AddMinutes(30), AdmittingDoctor = "Dr. Sara Malik" },
            Consents = { new ConsentRow { ConsentId = 3, ConsentName = "General consent", SignedOn = OpDay.AddDays(-1).AddHours(8).AddMinutes(45), SignedBy = "Front Desk Clerk" } },
        };
        var step = Step(await Build(f), "admission-booking");
        Assert.Equal("01 00:00 OR reservation booked | 02 00:00 OR reservation confirmed | 03 08:30 Admitted | 03 08:45 General consent signed | 04 09:00 Surgery slot, OR 1 [planned]",
            Events(step));
    }

    [Fact]
    public async Task Post_op_labs_timeline_follows_each_order_from_ordered_to_resulted()
    {
        var f = new Fake
        {
            Orders = { new LabOrderRow { OrderNo = 7, OrderDate = OpDay.AddDays(1).AddHours(7) } },
            Results =
            {
                new LabResultRow { OrderNo = 7, LineItemNo = 1, TestCode = "HB", Value = "11", CollectedOn = OpDay.AddDays(1).AddHours(7).AddMinutes(20), CollectedBy = "Nurse John Mathew",
                    ReceivedOn = OpDay.AddDays(1).AddHours(7).AddMinutes(50), ResultedOn = OpDay.AddDays(1).AddHours(9) },
                new LabResultRow { OrderNo = 7, LineItemNo = 2, TestCode = "WBC", Value = "9", CollectedOn = OpDay.AddDays(1).AddHours(7).AddMinutes(20),
                    ReceivedOn = OpDay.AddDays(1).AddHours(7).AddMinutes(50), ResultedOn = OpDay.AddDays(1).AddHours(9).AddMinutes(30) },
            },
        };
        var step = Step(await Build(f), "postop-labs");
        Assert.Equal("05 07:00 Labs ordered | 05 07:20 Sample collected | 05 07:50 Received in the lab | 05 09:30 Labs resulted", Events(step));
        Assert.Equal("Nurse John Mathew", step.Events[1].Who);
    }

    [Fact]
    public async Task Each_steps_sections_follow_its_timeline()
    {
        var f = new Fake
        {
            Request = new AdmissionRequestDetailRow { AdmissionRequestNo = 10, RequestDate = OpDay.AddDays(-4).AddHours(12), RequestingDoctor = "Dr. Omar Haddad" },
            Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1).AddHours(8) },
            Consents = { new ConsentRow { ConsentId = 5, ConsentName = "Surgical consent", SignedOn = OpDay.AddDays(-1).AddHours(16) } },
            Checklist = { new ChecklistRow { LineItemId = 1, IsYes = true, EndorsedOn = OpDay.AddDays(-1).AddHours(18), ReceivedOn = OpDay.AddHours(7) } },
            Operative = new OperativeReportRow { NoteDate = OpDay.AddHours(11).AddMinutes(30) },
            RecoveryNote = new RecoveryNoteRow { NoteDate = OpDay.AddHours(13), TransferredTo = "Ward", Nurse = "Nurse Grace Thomas" },
            Rounds = { new AldreteRoundRow { Round = 1, Total = 10, At = OpDay.AddHours(12) } },
        };
        f.Core = new JourneyCoreRow
        {
            ReservationId = 1, AdmissionRequestNo = 10, AdmissionNo = 20, PatientType = 1, PatientId = 1, OperationDate = OpDay, TimeStart = "09:00",
            ActualStart = "09:10", ActualEnd = "11:20", BookingNo = 50001, BookingRequestDate = OpDay.AddDays(-4).AddHours(10),
            BookedOn = OpDay.AddDays(-3), ConfirmedOn = OpDay.AddDays(-2),
        };
        var j = await Build(f);
        foreach (var step in j.Steps)
        {
            var timeline = step.Events.Select(e => e.Section).OfType<string>().Distinct().ToList();
            Assert.Equal(timeline, step.Sections.Select(x => x.Title).Where(timeline.Contains).ToList());
        }
        // A section with no events stays after the one it follows; a summary at the top stays there.
        Assert.Equal(["Doctors", "Procedure scheduled (OT booking request)", "Clinical details"], Step(j, "admission-request").Sections.Select(x => x.Title));
        Assert.Equal(["OR reservation", "OT booking request", "OR doctors", "Admission", "General consent"], Step(j, "admission-booking").Sections.Select(x => x.Title));
        Assert.Equal(["Procedure notes (operative report)", "Handover", "Clinical summary"], Step(j, "ward-handover").Sections.Select(x => x.Title).Take(3));
    }

    [Theory]
    [InlineData(25, "25 min")]
    [InlineData(125, "2 h 5 min")]
    [InlineData(300, "5 h")]
    [InlineData(1620, "1 d 3 h")]
    [InlineData(2880, "2 d")]
    public void Elapsed_leaves_out_a_zero_part(int minutes, string text) =>
        Assert.Equal(text, JourneyService.Elapsed(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public async Task No_event_is_on_two_steps_timelines()
    {
        var f = new Fake
        {
            Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1).AddHours(8) },
            Consents =
            {
                new ConsentRow { ConsentId = 3, ConsentName = "General consent", SignedOn = OpDay.AddDays(-1).AddHours(8).AddMinutes(45) },
                new ConsentRow { ConsentId = 5, ConsentName = "Surgical consent", SignedOn = OpDay.AddDays(-1).AddHours(16) },
            },
            Meds = { new RecoveryMedRow { Medication = "Paracetamol", Dosage = "1 g", GivenAt = OpDay.AddHours(12).AddMinutes(20) } },
            RecoveryNote = new RecoveryNoteRow { NoteDate = OpDay.AddHours(13), TransferredTo = "Ward", Nurse = "Nurse Grace Thomas" },
        };
        var j = await Build(f);
        var all = j.Steps.SelectMany(s => s.Events.Select(e => (Step: s.Id, e.At, e.Label))).ToList();
        Assert.Empty(all.GroupBy(x => (x.At, x.Label)).Where(g => g.Count() > 1));
        Assert.Contains(Step(j, "admission-booking").Events, e => e.Label == "General consent signed");
        Assert.Contains(Step(j, "or-reception").Events, e => e.Label == "Surgical consent signed");
        Assert.Contains(Step(j, "or").Events, e => e.Label == "Paracetamol 1 g given");
    }

    [Fact]
    public async Task A_step_with_nothing_in_HIS_has_no_timeline()
    {
        var j = await Build(new Fake());
        Assert.Empty(Step(j, "anaesthesia-eval").Events);
        Assert.Empty(Step(j, "postop-vitals").Events);
    }
}

/// <summary>The Request step's Doctors: one line per doctor, the roles of the same doctor on one line.</summary>
public sealed class JourneyDoctorsTests
{
    private static string Show(IReadOnlyList<JourneyField> f) => string.Join(" | ", f.Select(x => $"{x.Label}: {x.Value}"));

    [Fact]
    public void Same_doctor_in_every_role_is_one_line() =>
        Assert.Equal("Requesting, admitting and referring doctor: Dr. Omar Haddad",
            Show(JourneyService.Doctors(("Requesting", "Dr. Omar Haddad"), ("Admitting", "dr. omar  haddad"), ("Referring", "Dr. Omar Haddad"))));

    [Fact]
    public void Same_requesting_and_admitting_with_no_referring_is_one_line() =>
        Assert.Equal("Requesting and admitting doctor: Dr. Omar Haddad",
            Show(JourneyService.Doctors(("Requesting", "Dr. Omar Haddad"), ("Admitting", "Dr. Omar Haddad"), ("Referring", null))));

    [Fact]
    public void Different_doctors_each_keep_a_line() =>
        Assert.Equal("Requesting doctor: Dr. Omar Haddad | Admitting doctor: Dr. Sara Malik | Referring doctor: Dr. Lina Farouk",
            Show(JourneyService.Doctors(("Requesting", "Dr. Omar Haddad"), ("Admitting", "Dr. Sara Malik"), ("Referring", "Dr. Lina Farouk"))));

    [Fact]
    public void Two_the_same_and_one_different() =>
        Assert.Equal("Requesting and referring doctor: Dr. Omar Haddad | Admitting doctor: Dr. Sara Malik",
            Show(JourneyService.Doctors(("Requesting", "Dr. Omar Haddad"), ("Admitting", "Dr. Sara Malik"), ("Referring", "Dr. Omar Haddad"))));

    [Fact]
    public void No_doctor_recorded_is_no_line() =>
        Assert.Empty(JourneyService.Doctors(("Requesting", null), ("Admitting", " "), ("Referring", null)));
}
