using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.Patients;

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

        public Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientListRow>>(Rows);
        public Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientLabFactRow>>(Labs.Where(l => reservationIds.Contains(l.ReservationId)).ToList());
    }

    private static Task<PatientListDto> Build(Fake f, string tab = "all") =>
        new PatientListService(f, Options.Create(new PatientListOptions())).BuildAsync(
            Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), tab, null, null, null, null, Now, CancellationToken.None);

    [Fact]
    public async Task Stage_strip_follows_the_or_flow_and_waits_on_approval()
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
        Assert.Equal("pending", Stage(p, "approval").Status);
        Assert.Equal("pending", Stage(p, "or-labs").Status);
        Assert.Equal("pending", Stage(p, "or-scheduled").Status); // not yet confirmed
        Assert.Equal("missing", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("missing", Stage(p, "or-ended").Status);
        Assert.Equal("approval", p.WaitingStep); // the first step held up, not the next one due
        Assert.Contains("booking not yet approved", p.WaitText);
        Assert.Equal("Fatima Sample", p.PatientName);
    }

    [Fact]
    public async Task After_surgery_waits_on_the_post_operative_note()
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
        Assert.Equal("done", Stage(p, "or-ended").Status);
        Assert.Equal("done", Stage(p, "anaesthesia-eval").Status);
        Assert.Equal("pending", Stage(p, "postop-note").Status);
        Assert.Equal("postop-note", p.WaitingStep);
        Assert.Contains("post-operative note pending", p.WaitText);
        Assert.True(p.WaitHours > 0);
    }

    private static StageMarker Stage(PatientRow p, string id) => p.Stages.Single(s => s.Id == id);
}
