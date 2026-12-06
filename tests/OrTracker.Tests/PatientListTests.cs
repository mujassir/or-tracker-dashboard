using Microsoft.Extensions.Options;
using OrTracker.Api.His;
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
        public List<PatientVitalFactRow> Vitals { get; } = [];

        public Task<IReadOnlyList<PatientListRow>> ListAsync(int doctorId, DateTime from, DateTime toExclusive, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientListRow>>(Rows);
        public Task<IReadOnlyList<PatientLabFactRow>> LabsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientLabFactRow>>(Labs.Where(l => reservationIds.Contains(l.ReservationId)).ToList());
        public Task<IReadOnlyList<PatientVitalFactRow>> VitalsAsync(IReadOnlyCollection<int> reservationIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatientVitalFactRow>>(Vitals.Where(v => reservationIds.Contains(v.ReservationId)).ToList());
    }

    private static Task<PatientListDto> Build(Fake f, string tab = "all") =>
        new PatientListService(f, Options.Create(new PatientListOptions())).BuildAsync(
            Doctor, new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 6), tab, null, null, null, null, Now, CancellationToken.None);

    [Fact]
    public async Task Stage_strip_marks_labs_pending_when_ordered_without_result()
    {
        var op = Now.Date.AddDays(1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 1, AdmissionRequestNo = 10, AdmissionNo = 20, PatientType = 1, PatientId = 1,
            PatientName = "Fatima  Sample", OperationDate = op, TimeStart = "10:00", Theatre = "OR 1",
            RequestDate = op.AddDays(-5), RequestingDoctor = "Dr. Sara Malik", BookedOn = op.AddDays(-4), Priority = 2,
        });
        f.Labs.Add(new PatientLabFactRow { ReservationId = 1, OrderNo = 1, OrderDate = op.AddDays(-1), HasResult = false });
        var list = await Build(f, "upcoming");
        var p = Assert.Single(list.Patients);
        Assert.Equal(8, p.Stages.Count);
        Assert.Equal("pending", p.Stages.Single(s => s.Id == "labs").Status);
        Assert.Equal("pending", p.Stages.Single(s => s.Id == "booking").Status);
        Assert.Equal("missing", p.Stages.Single(s => s.Id == "surgery").Status);
        Assert.Equal("labs", p.WaitingStep);
        Assert.Contains("pre-op labs", p.WaitText);
        Assert.Equal("Fatima Sample", p.PatientName);
    }

    [Fact]
    public async Task Post_op_without_vitals_waits_on_postop_vitals()
    {
        var op = Now.Date.AddDays(-1);
        var f = new Fake();
        f.Rows.Add(new PatientListRow
        {
            ReservationId = 2, AdmissionRequestNo = 11, AdmissionNo = 21, PatientType = 1, PatientId = 2,
            PatientName = "Ali Example", OperationDate = op, TimeStart = "08:00",
            ActualStart = "08:10", ActualEnd = "10:00", AnesthesiaStart = "07:55", AnesthesiaEnd = "10:15",
            RequestDate = op.AddDays(-4), BookedOn = op.AddDays(-3), ConfirmedOn = op.AddDays(-3), Theatre = "OR 2",
        });
        f.Vitals.Add(new PatientVitalFactRow { ReservationId = 2, VitalSignDate = op.AddHours(7), ActualTimeTaken = "07:00", Nurse = "Nurse A" });
        var list = await Build(f, "in-hospital");
        var p = Assert.Single(list.Patients);
        Assert.Equal("done", p.Stages.Single(s => s.Id == "surgery").Status);
        Assert.Equal("pending", p.Stages.Single(s => s.Id == "postop-vitals").Status);
        Assert.Equal("postop-vitals", p.WaitingStep);
        Assert.Contains("no post-op vitals", p.WaitText);
        Assert.True(p.WaitHours > 0);
    }
}
