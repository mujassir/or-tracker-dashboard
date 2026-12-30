using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>The surgery planning board: where each open surgery request sits, and how an approval status is read.</summary>
public sealed class PlanningTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0);
    private static readonly DoctorInfo Doctor = new() { DoctorId = 1001, DoctorName = "Dr. Sara Malik", IsActive = true };

    private sealed class Fake : IPlanningQueries
    {
        public List<PlanningCaseRow> Cases { get; } = [];
        public List<ApprovalProcedureRow> Procedures { get; } = [];
        public List<PlanningLabRow> Labs { get; } = [];
        public Task<IReadOnlyList<PlanningCaseRow>> CasesAsync(int doctorId, DateTime since, DateTime dropBefore, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PlanningCaseRow>>(Cases);
        public Task<IReadOnlyList<ApprovalProcedureRow>> ApprovalProceduresAsync(IReadOnlyCollection<int> approvalNos, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ApprovalProcedureRow>>(Procedures.Where(p => approvalNos.Contains(p.ApprovalNo)).ToList());
        public Task<IReadOnlyList<PlanningLabRow>> LabsAsync(IReadOnlyCollection<int> admissionRequestNos, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PlanningLabRow>>(Labs.Where(l => admissionRequestNos.Contains(l.AdmissionRequestNo)).ToList());
    }

    private static PlanningCaseRow Row(int no, int? company = 301, int? approvalNo = null, int? status = null, string? label = null) => new()
    {
        AdmissionRequestNo = no, RequestDate = Now.AddDays(-5), PatientType = 1, PatientId = 300000 + no, PatientName = "Test  Patient",
        CompanyId = company, BookingNo = 50000 + no, BookingRequestDate = Now.AddDays(-5), BookingStatus = 79, PlannedSurgery = Now.Date.AddDays(10),
        ApprovalNo = approvalNo, ApprovalStatus = status, ApprovalStatusLabel = label, SubmittedOn = approvalNo is null ? null : Now.AddDays(-4),
    };

    private static async Task<PlanningBoard> Build(Fake f, PlanningOptions? o = null) =>
        await new PlanningService(f, Options.Create(o ?? new PlanningOptions())).BuildAsync(Doctor, Now, CancellationToken.None);

    [Theory]
    [InlineData(9, "Approved", ApprovalKind.Approved)]
    [InlineData(8, "Partially approved", ApprovalKind.Partial)]
    [InlineData(10, "Disapproved", ApprovalKind.Rejected)]
    [InlineData(59, "Further details requested", ApprovalKind.InfoRequested)]
    [InlineData(4, "Cancelled", ApprovalKind.Cancelled)]
    [InlineData(67, "Submitted", ApprovalKind.Pending)]
    [InlineData(9, null, ApprovalKind.Approved)]       // no HIS label: the code HIS's own code uses
    [InlineData(2, "Approved", ApprovalKind.Approved)] // another hospital's code, read from its label
    [InlineData(2, null, ApprovalKind.Pending)]
    public void Reads_an_approval_status_from_its_label_then_its_code(int code, string? label, ApprovalKind expected) =>
        Assert.Equal(expected, InsuranceApproval.Classify(code, label, new PlanningOptions()));

    [Fact]
    public void Configured_codes_win_over_the_label() =>
        Assert.Equal(ApprovalKind.Rejected, InsuranceApproval.Classify(2, "Approved", new PlanningOptions { RejectedStatuses = [2] }));

    [Fact]
    public async Task Each_request_sits_in_the_column_of_what_holds_it_up()
    {
        var f = new Fake();
        f.Cases.Add(Row(1));                                                 // insured, nothing sent
        f.Cases.Add(Row(2, approvalNo: 11, status: 67, label: "Submitted")); // with the insurer
        f.Cases.Add(Row(3, approvalNo: 12, status: 10, label: "Disapproved"));
        f.Cases.Add(Row(4, approvalNo: 13, status: 8, label: "Partially approved"));
        f.Cases.Add(Row(5, approvalNo: 14, status: 9, label: "Approved"));   // approved: on to the work-up
        f.Cases.Add(Row(6, company: 0));                                     // cash: no insurer step
        f.Cases.Add(Row(7, approvalNo: 15, status: 4, label: "Cancelled"));  // a cancelled approval: back to the request
        f.Procedures.Add(new ApprovalProcedureRow { ApprovalNo = 13, ProcedureId = "030101", ProcedureName = "Lap chole" });
        f.Procedures.Add(new ApprovalProcedureRow { ApprovalNo = 13, ProcedureId = "050101", ProcedureName = "General anaesthesia", Refused = true });

        var b = await Build(f);
        string Stage(int no) => b.Cases.Single(c => c.AdmissionRequestNo == no).Stage;
        Assert.Equal(["request", "insurer", "decision", "decision", "workup", "workup", "request"], new[] { 1, 2, 3, 4, 5, 6, 7 }.Select(Stage));
        Assert.Equal([2, 1, 2, 2, 0], b.Stages.Select(s => s.Count));
        var partial = b.Cases.Single(c => c.AdmissionRequestNo == 4);
        Assert.Equal(["General anaesthesia"], partial.Approval!.Refused);
        Assert.Contains("General anaesthesia", partial.NextAction);
        Assert.Equal("cash", b.Cases.Single(c => c.AdmissionRequestNo == 6).Payer);
        Assert.Equal("Test Patient", partial.PatientName);
    }

    [Fact]
    public async Task Ready_when_the_work_up_is_done_and_flags_what_is_late()
    {
        var f = new Fake();
        var ready = Row(1, approvalNo: 21, status: 9, label: "Approved");
        f.Cases.Add(new PlanningCaseRow
        {
            AdmissionRequestNo = 1, RequestDate = ready.RequestDate, PatientType = 1, PatientId = 1, CompanyId = 301,
            BookingNo = 1, BookingRequestDate = ready.RequestDate, BookingStatus = 42, ReservationId = 70001, OperationDate = Now.Date.AddDays(3),
            TimeStart = "09:00", ConfirmedOn = Now.AddDays(-3), Theatre = "OR 1", ApprovalNo = 21, ApprovalStatus = 9, ApprovalStatusLabel = "Approved",
            DecidedOn = Now.AddDays(-4), ValidTo = Now.Date.AddDays(30), EvalResultCode = 1, EvalResult = "Fit", HasEvalForm = true, ConsentsSigned = 1,
        });
        f.Labs.Add(new PlanningLabRow { AdmissionRequestNo = 1, OrderNo = 1, HasResult = true });
        // With the insurer for 5 days, surgery tomorrow; an approval that runs out before its surgery.
        f.Cases.Add(Row(2, approvalNo: 22, status: 67, label: "Submitted"));
        var late = f.Cases[1];
        f.Cases[1] = new PlanningCaseRow
        {
            AdmissionRequestNo = 2, RequestDate = Now.AddDays(-6), PatientType = 1, PatientId = 2, CompanyId = 301, BookingNo = 2,
            BookingRequestDate = Now.AddDays(-6), BookingStatus = 79, PlannedSurgery = Now.Date.AddDays(1), ApprovalNo = 22, ApprovalStatus = 67,
            ApprovalStatusLabel = "Submitted", SubmittedOn = Now.AddDays(-5),
        };
        f.Cases.Add(new PlanningCaseRow
        {
            AdmissionRequestNo = 3, RequestDate = Now.AddDays(-9), PatientType = 1, PatientId = 3, CompanyId = 301, BookingNo = 3,
            BookingRequestDate = Now.AddDays(-9), BookingStatus = 79, PlannedSurgery = Now.Date.AddDays(12), ApprovalNo = 23, ApprovalStatus = 9,
            ApprovalStatusLabel = "Approved", DecidedOn = Now.AddDays(-6), ValidTo = Now.Date.AddDays(5),
        });

        var b = await Build(f);
        var r = b.Cases.Single(c => c.AdmissionRequestNo == 1);
        Assert.Equal("ready", r.Stage);
        Assert.All(r.Checks, c => Assert.Equal("done", c.Status));
        Assert.Empty(r.Warnings);

        var w = b.Cases.Single(c => c.AdmissionRequestNo == 2);
        Assert.Equal("insurer", w.Stage);
        Assert.Equal(["With the insurer 5 days", "Surgery tomorrow, not ready"], w.Warnings);

        var x = b.Cases.Single(c => c.AdmissionRequestNo == 3);
        Assert.Equal("workup", x.Stage);
        Assert.Equal("Get the OT booking request approved", x.NextAction);
        Assert.Contains(x.Warnings, s => s.StartsWith("Approval valid until"));
        Assert.Equal(["missing", "missing", "missing", "missing"], x.Checks.Skip(1).Select(c => c.Status));
    }
}
