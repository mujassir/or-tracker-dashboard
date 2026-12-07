using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;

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

        public Task<JourneyCoreRow?> CoreAsync(int doctorId, int reservationId, CancellationToken ct) => Task.FromResult(Core);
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
        }), Options.Create(new DashboardOptions())).BuildAsync(1001, 1, Now, CancellationToken.None);
    }

    [Fact]
    public async Task Steps_follow_the_or_flow_then_after_surgery()
    {
        var f = new Fake();
        var j = await Build(f);
        Assert.Equal(OrFlow.Steps.Select(s => s.Id).Concat(["recovery", "postop-vitals", "postop-labs"]), j.Steps.Select(s => s.Id));
        Assert.Equal(Enumerable.Range(1, 13), j.Steps.Select(s => s.Number));
        Assert.All(j.Steps.Where(s => s.Status == "missing"), s => Assert.False(string.IsNullOrEmpty(s.MissingMessage)));
        Assert.Equal("done", Step(j, "or-scheduled").Status); // scheduled and confirmed
        Assert.Equal("done", Step(j, "booking-request").Status); // no request status, but the reservation is confirmed
        Assert.Equal("done", Step(j, "or-started").Status);
        Assert.Equal("done", Step(j, "or-ended").Status);
        Assert.Equal("pending", Step(j, "postop-note").Status); // surgery ended, no operative report yet
        Assert.Equal("missing", Step(j, "anaesthesia-eval").Status);
        Assert.Equal("Ahmed Example", j.Header.PatientName);
    }

    [Fact]
    public async Task Booking_request_waits_for_its_approval()
    {
        var core = SampleCore();
        var f = new Fake { Core = new JourneyCoreRow
        {
            ReservationId = core.ReservationId, AdmissionRequestNo = core.AdmissionRequestNo, PatientId = core.PatientId, PatientType = 1,
            OperationDate = OpDay, BookingNo = 50001, BookingRequestDate = OpDay.AddDays(-5), BookingStatus = 79,
        } };
        var j = await Build(f);
        Assert.Equal("pending", Step(j, "booking-request").Status);
        Assert.Equal("Request 50001 · awaiting approval", Step(j, "booking-request").What);
        Assert.Equal("pending", Step(j, "or-scheduled").Status); // scheduled, not confirmed
        Assert.Equal("missing", Step(j, "or-started").Status);
        Assert.Equal("missing", Step(j, "postop-note").Status);
    }

    [Fact]
    public async Task Room_and_bed_are_text_codes()
    {
        var f = new Fake { Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1), RoomId = "STAY ROOM", BedId = "ppppp" } };
        var admitted = Step(await Build(f), "admitted");
        Assert.Equal("done", admitted.Status);
        Assert.Equal("Room STAY ROOM, bed ppppp", admitted.What);

        f.Admission = new AdmissionDetailRow { AdmissionNo = 20, AdmissionDate = OpDay.AddDays(-1), RoomId = "W2-201" };
        Assert.Equal("Room W2-201", Step(await Build(f), "admitted").What);
    }

    [Fact]
    public async Task Evaluation_is_done_with_a_result_and_pending_without()
    {
        var f = new Fake { PreAnesthesia = new PreAnesthesiaRow { Allergies = "None" } };
        Assert.Equal("pending", Step(await Build(f), "anaesthesia-eval").Status);

        f.Evaluation = new EvaluationRow { ResultCode = 1, Result = "Fit for anaesthesia", Evaluator1 = "Dr. Maya Aziz", EvaluatorDate1 = OpDay.AddDays(-2), FromClinic = true };
        var eval = Step(await Build(f), "anaesthesia-eval");
        Assert.Equal("done", eval.Status);
        Assert.Equal("Fit for anaesthesia", eval.What);
        Assert.Equal("Dr. Maya Aziz", eval.Who);
    }

    [Fact]
    public async Task Post_op_note_is_completed_with_an_operative_report()
    {
        var f = new Fake { Operative = new OperativeReportRow { Surgeon = "Dr. Sara Malik", NoteDate = OpDay.AddHours(12) } };
        var note = Step(await Build(f), "postop-note");
        Assert.Equal("done", note.Status);
        Assert.Equal("Completed", note.What);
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
        Assert.Equal("done", Step(j, "or-labs").Status);
        Assert.Equal("done", Step(j, "postop-labs").Status);
        Assert.Contains(Step(j, "or-arrived").Sections, s => s.Title == "Pre-op vitals");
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
    }

    [Fact]
    public async Task Pre_op_labs_without_results_are_pending()
    {
        var f = new Fake { Orders = { new LabOrderRow { OrderNo = 1, OrderDate = OpDay.AddDays(-1).AddHours(7), Status = 1 } } };
        Assert.Equal("pending", Step(await Build(f), "or-labs").Status);
    }

    private static JourneyStep Step(JourneyDto j, string id) => j.Steps.Single(s => s.Id == id);

    [Fact]
    public async Task Unknown_reservation_is_not_found()
    {
        var f = new Fake { Core = null };
        var ex = await Assert.ThrowsAsync<OrTracker.Api.AppError>(() => Build(f, requireCore: false));
        Assert.Equal(404, ex.Status);
    }
}
