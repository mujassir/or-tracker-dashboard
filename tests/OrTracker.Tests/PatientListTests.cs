using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Patients;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>Patient list stage strip and wait text on faked HIS rows (issue #3).</summary>
public sealed class PatientListServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);
    private static readonly DoctorInfo Doctor = new() { DoctorId = 1001, DoctorName = "Dr. Sara Malik", IsActive = true };

    private sealed class Fake : IPatientListQueries
    {
        public List<PatientListRow> Rows { get; } = [];
        public List<PatientLabFactRow> Labs { get; } = [];

        public Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, int? number, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientListRow>>(Rows.Where(r => number is null || r.PatientId == number || r.AdmissionRequestNo == number || (r.AdmissionNo > 0 && r.AdmissionNo == number)).ToList());
        public List<PatientDetailRow> Details { get; } = [];
        public Task<IReadOnlyList<PatientDetailRow>> DetailsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientDetailRow>>(Details.Where(x => reservationIds.Contains(x.ReservationId)).ToList());
        public Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientLabFactRow>>(Labs.Where(l => reservationIds.Contains(l.ReservationId)).ToList());
    }

    private static PatientListService Service(Fake f) =>
        new(f, Options.Create(new PatientListOptions()), Options.Create(new JourneyOptions()), Options.Create(new PlanningOptions()));

    private static Task<PatientListDto> Build(Fake f, string tab = "all") =>
        Service(f).BuildAsync(
            Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), tab, null, null, null, null, 1, 10, Now, CancellationToken.None);

    [Fact]
    public async Task Stage_strip_follows_the_sme_or_flow_and_waits_on_the_coordinator()
    {
        var op = Now.Date.AddDays(1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 1, AdmissionRequestNo = 10, AdmissionNo = 20, PatientType = 1, PatientId = 1,
            PatientName = "Fatima  Sample", OperationDate = op, TimeStart = "10:00", Theatre = "OR 1", Procedures = "030101 - Lap chole",
            RequestDate = op.AddDays(-5), RequestingDoctor = "Dr. Sara Malik", BookedOn = op.AddDays(-4), Priority = 2,
            BookingNo = 50001, BookingRequestDate = op.AddDays(-4), BookingStatus = 79, Surgeon = "Dr. Sara Malik",
        });
        f.Labs.Add(new PatientLabFactRow { ReservationId = 1, OrderNo = 1, OrderDate = op.AddDays(-1), HasResult = false });
        var list = await Build(f, "upcoming");
        var p = Assert.Single(list.Patients);
        Assert.Equal(OrFlow.Steps.Select(s => s.Id), p.Stages.Select(s => s.Id));
        Assert.Equal("done", Stage(p, "admission-request").Status);   // procedure scheduled
        Assert.Equal("pending", Stage(p, "coordinator").Status);       // labs awaiting results, no anaesthesia appointment
        Assert.Equal("pending", Stage(p, "booking-confirmed").Status); // not yet confirmed
        Assert.Equal("missing", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("missing", Stage(p, "intra-op").Status);
        Assert.Equal("coordinator", p.WaitingStep); // the first step held up, not the next one due
        Assert.Contains("1 lab order(s) awaiting results", p.WaitText);
        Assert.Equal("Fatima Sample", p.PatientName);
    }

    [Fact]
    public async Task After_surgery_waits_on_recovery_then_the_ward_handover()
    {
        var op = Now.Date.AddDays(-1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 2, AdmissionRequestNo = 11, AdmissionNo = 21, PatientType = 1, PatientId = 2,
            PatientName = "Ali Example", OperationDate = op, TimeStart = "08:00",
            ActualStart = "08:10", ActualEnd = "10:00", AnesthesiaStart = "07:55", AnesthesiaEnd = "10:15",
            RequestDate = op.AddDays(-4), BookedOn = op.AddDays(-3), ConfirmedOn = op.AddDays(-3), Theatre = "OR 2",
            BookingStatus = 42, AdmissionDate = op.AddDays(-1), ArrivedOn = op.AddHours(7), EvalResultCode = 1, EvalResult = "Fit", HasEvalForm = true,
        });
        var list = await Build(f, "in-hospital");
        var p = Assert.Single(list.Patients);
        Assert.Equal("done", Stage(p, "intra-op").Status);
        Assert.Equal("done", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("missing", Stage(p, "recovery").Status);
        Assert.Equal("pending", Stage(p, "ward-handover").Status);
        Assert.Equal("ward-handover", p.WaitingStep);
        Assert.True(p.WaitHours > 0);

        f.Details.Add(new PatientDetailRow { ReservationId = 2, HasRecovery = true, RecoveryScore = 8, RecoveryOn = op.AddHours(10.5) });
        p = Assert.Single((await Build(f, "in-hospital")).Patients);
        Assert.Equal("pending", Stage(p, "recovery").Status);
        Assert.Equal("recovery", p.WaitingStep);
        Assert.Contains("discharge criteria not yet met", p.WaitText);
    }

    private static StageMarker Stage(PatientRow p, string id) => p.Stages.Single(s => s.Id == id);

    [Fact]
    public async Task Pages_after_the_filters_and_searches_by_mrn_or_admission_request()
    {
        var f = new Fake();
        for (var i = 0; i < 12; i++)
            f.Rows.Add(new PatientListRow { ReservationId = 100 + i, AdmissionRequestNo = 500 + i, PatientId = 300 + i, AdmissionNo = 700 + i, PatientType = 1, OperationDate = new DateTime(2026, 11, 10).AddDays(i) });
        var svc = Service(f);
        Task<PatientListDto> Run(int? number, int page) =>
            svc.BuildAsync(Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), "all", null, null, null, number, page, 10, Now, CancellationToken.None);

        var second = await Run(null, 2);
        Assert.Equal((12, 2, 2), (second.Total, second.Page, second.Patients.Count));
        Assert.Equal(110, second.Patients[0].ReservationId);
        Assert.Equal(1, (await Run(null, 9)).Page);                       // past the end: the first page
        Assert.Equal(103, Assert.Single((await Run(303, 1)).Patients).ReservationId);   // MRN
        Assert.Equal(105, Assert.Single((await Run(505, 1)).Patients).ReservationId);   // admission request number
        Assert.Equal(107, Assert.Single((await Run(707, 1)).Patients).ReservationId);   // admission number
        f.Rows.Add(new PatientListRow { ReservationId = 900, AdmissionRequestNo = 900, PatientId = 900, PatientType = 1, OperationDate = new DateTime(2025, 3, 1) });
        Assert.Equal(900, Assert.Single((await Run(900, 1)).Patients).ReservationId);   // a search is not limited to the period
    }

    [Fact]
    public async Task Rows_on_the_page_carry_the_journey_header_details()
    {
        var op = Now.Date.AddDays(-1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 1, PatientId = 1, AdmissionNo = 5, PatientType = 1, OperationDate = op,
            ActualStart = "09:00", ActualEnd = "10:30", Surgeon = "Dr. Sara  Malik" });
        f.Details.Add(new PatientDetailRow { ReservationId = 1, Diagnosis = "Gallstones", RoomId = "W2-201", BedId = "B1",
            Anaesthetist = "Dr. Maya Aziz", Asa = "2", Allergies = "Penicillin" });
        var list = await Service(f).BuildAsync(
            Doctor, DateOnly.FromDateTime(op), DateOnly.FromDateTime(op), "all", null, null, null, null, 1, 10, Now, CancellationToken.None);

        var d = Assert.Single(list.Patients).Details!;
        Assert.Equal(new PatientDetails("Gallstones", "Room W2-201", "Bed B1", "Dr. Sara Malik", "Dr. Maya Aziz", "2", "Penicillin",
            op.AddHours(9), op.AddHours(10.5)), d);
    }

    [Fact]
    public async Task An_unfit_patient_is_flagged_on_the_strip()
    {
        var op = Now.Date.AddDays(2);
        var f = new Fake();
        f.Rows.Add(new PatientListRow { ReservationId = 3, AdmissionRequestNo = 12, PatientId = 3, PatientType = 1, OperationDate = op,
            RequestDate = op.AddDays(-6), BookingNo = 1, BookingRequestDate = op.AddDays(-5), BookingStatus = 42, ConfirmedOn = op.AddDays(-4) });
        f.Details.Add(new PatientDetailRow { ReservationId = 3, EvalResultCode = 3, EvalResult = "Not fit, deferred", EvalOn = op.AddDays(-3), HasEvalForm = true,
            AppointmentDate = op.AddDays(-3) });
        var p = Assert.Single((await Build(f, "upcoming")).Patients);
        var eval = Stage(p, "anaesthesia-eval");
        Assert.Equal("pending", eval.Status);
        Assert.Equal("Unfit for surgery: Not fit, deferred", eval.Warning);
    }
}
