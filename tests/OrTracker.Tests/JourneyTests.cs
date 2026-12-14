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

    private static Task<JourneyDto> Build(Fake f, bool requireCore = true)
    {
        if (requireCore && f.Core is null) f.Core = SampleCore();
        return new JourneyService(f, Options.Create(new JourneyOptions
        {
            AnesthesiaTypes = new Dictionary<int, string> { [1] = "General" },
            IdVerificationItemIds = [1], GeneralConsentIds = [3],
        }), Options.Create(new DashboardOptions()), Options.Create(new PlanningOptions())).BuildAsync(1001, 1, Now, CancellationToken.None);
    }

    [Fact]
    public async Task Steps_follow_the_sme_or_flow_then_after_surgery()
    {
        var f = new Fake();
        var j = await Build(f);
        Assert.Equal(OrFlow.Steps.Select(s => s.Id).Concat(OrFlow.AfterSteps.Select(s => s.Id)), j.Steps.Select(s => s.Id));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], j.Steps.Select(s => s.Number)); // admission and booking, theatre and recovery: one step each
        Assert.Equal(["postop-vitals", "postop-labs"], j.Steps.Where(s => s.AfterSurgery).Select(s => s.Id));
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
        var times = step.Sections.Single(s => s.Title == "Times").Rows!;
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
        Assert.Contains(step.Sections, s => s.Title == "Times");          // the theatre's sections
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

    private static JourneyStep Step(JourneyDto j, string id) => j.Steps.Single(s => s.Id == id);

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
}
