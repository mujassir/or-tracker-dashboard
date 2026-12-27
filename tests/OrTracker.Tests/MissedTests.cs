using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Missed;
using OrTracker.Api.Planning;

namespace OrTracker.Tests;

/// <summary>Missed opportunities: where each surgery request stopped, and the contacts with the patient.</summary>
public sealed class MissedTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0);
    private static readonly DoctorInfo Doctor = new() { DoctorId = 1001, DoctorName = "Dr. Sara Malik", IsActive = true };

    private sealed class Fake : IMissedQueries
    {
        public List<MissedRow> Cases { get; } = [];
        public List<ContactRow> Contacts { get; } = [];
        public List<BlockedRow> Blocked { get; } = [];
        public List<MissedDoctorRow> Doctors { get; } = [];
        public (DateTime From, DateTime ToExclusive)? Asked { get; private set; }
        public List<(DateTime From, DateTime ToExclusive)> Slices { get; } = [];
        public Task<IReadOnlyList<BlockedRow>> BlockedAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BlockedRow>>(Blocked);
        public Task<IReadOnlyList<MissedDoctorRow>> DoctorsAsync(IReadOnlyCollection<int> doctorIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<MissedDoctorRow>>(Doctors.Where(d => doctorIds.Contains(d.DoctorId)).ToList());
        public Task<IReadOnlyList<MissedRow>> CasesAsync(int? doctorId, DateTime from, DateTime toExclusive, DateTime today,
            IReadOnlyCollection<string> surgicalTypes, CancellationToken ct)
        {
            Asked = (from, toExclusive);
            if (doctorId is null) lock (Slices) Slices.Add((from, toExclusive));
            Interlocked.Increment(ref _reads);
            return Delay > TimeSpan.Zero ? Later() : Task.FromResult<IReadOnlyList<MissedRow>>(Cases);
            async Task<IReadOnlyList<MissedRow>> Later() { await Task.Delay(Delay, ct); return Cases; }
        }
        /// <summary>How many times the cases were read from "HIS", and how long a read takes (to ask twice at once).</summary>
        public int Reads => _reads;
        private int _reads;
        public TimeSpan Delay { get; set; }
        public Task<IReadOnlyList<ContactRow>> ContactsAsync(IReadOnlyCollection<int> admissionRequestNos, bool names, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ContactRow>>(Contacts.Where(c => admissionRequestNos.Contains(c.AdmissionRequestNo)).ToList());
    }

    private static MissedService Service(Fake f) =>
        new(f, Options.Create(new MissedOptions()), Options.Create(new PlanningOptions()));

    private static MissedRow Row(int no, int? company = 301, int? booking = 50001, int? bookingStatus = 79, int? approvalNo = null, int? approval = null,
        int? reservation = null, int? reservationStatus = null, int? requestStatus = 1, int? requestDoctor = null, int? bookingDoctor = null,
        int? surgeon = null) => new()
    {
        AdmissionRequestNo = no, RequestDoctorId = requestDoctor, BookingDoctorId = bookingDoctor, SurgeonId = surgeon, RequestDate = Now.AddDays(-30), RequestStatus = requestStatus, PatientType = 1, PatientId = 300000 + no,
        PatientName = "Test  Patient", CompanyId = company, Insurer = "Gulf Health", BookingNo = booking, BookingStatus = bookingStatus,
        BookingRequestDate = booking is null ? null : Now.AddDays(-29), PlannedSurgery = booking is null ? null : Now.Date.AddDays(-20),
        ApprovalNo = approvalNo, ApprovalStatus = approval, SubmittedOn = approvalNo is null ? null : Now.AddDays(-28),
        ReservationId = reservation, ReservationStatus = reservationStatus, OperationDate = reservation is null ? null : Now.Date.AddDays(-20),
    };

    [Theory]
    [InlineData("no-booking", null, null, null, null, null, null, 1)]
    [InlineData("no-booking", 50001, 4, null, null, null, null, 1)]       // the booking request was cancelled
    [InlineData("no-approval", 50001, 79, null, null, null, null, 1)]
    [InlineData("no-approval", 50001, 79, 11, 4, null, null, 1)]          // the approval request was cancelled
    [InlineData("insurer", 50001, 79, 11, 67, null, null, 1)]
    [InlineData("insurer", 50001, 79, 11, 59, null, null, 1)]             // more information asked
    [InlineData("rejected", 50001, 79, 11, 10, null, null, 1)]
    [InlineData("not-booked", 50001, 79, 11, 9, null, null, 1)]
    [InlineData("not-booked", 50001, 79, 11, 8, null, null, 1)]           // partly approved
    [InlineData("or-cancelled", 50001, 42, 11, 9, 70001, 4, 1)]
    [InlineData("date-passed", 50001, 42, 11, 9, 70001, 2, 1)]
    [InlineData("request-cancelled", 50001, 42, 11, 9, 70001, 2, 4)]      // a cancelled request wins over everything
    public void A_request_stops_at_the_furthest_point_it_reached(string stage, int? booking, int? bookingStatus, int? approvalNo, int? approval,
        int? reservation, int? reservationStatus, int requestStatus) =>
        Assert.Equal(stage, Service(new Fake()).Place(Row(1, booking: booking, bookingStatus: bookingStatus, approvalNo: approvalNo, approval: approval,
            reservation: reservation, reservationStatus: reservationStatus, requestStatus: requestStatus)).Stage);

    [Theory]
    [InlineData("admission-request", null, null, null, null, null, null, 1)]   // no OT booking
    [InlineData("admission-request", 50001, 42, 11, 9, 70001, 2, 4)]          // request cancelled
    [InlineData("coordinator", 50001, 79, 11, 67, null, null, 1)]             // insurer pending
    [InlineData("coordinator", 50001, 79, 11, 10, null, null, 1)]             // rejected
    [InlineData("admission-booking", 50001, 79, 11, 9, null, null, 1)]        // approved, never reserved
    [InlineData("admission-booking", 50001, 42, 11, 9, 70001, 4, 1)]          // OR reservation cancelled
    [InlineData("or", 50001, 42, 11, 9, 70001, 2, 1)]                         // surgery date passed
    public void The_journey_shows_where_the_request_stopped_in_red(string step, int? booking, int? bookingStatus, int? approvalNo, int? approval,
        int? reservation, int? reservationStatus, int requestStatus)
    {
        var r = Row(1, booking: booking, bookingStatus: bookingStatus, approvalNo: approvalNo, approval: approval,
            reservation: reservation, reservationStatus: reservationStatus, requestStatus: requestStatus);
        var j = Service(new Fake()).Journey(r);
        Assert.Equal(OrTracker.Api.Journey.OrFlow.Steps.Select(s => s.Id), j.Select(s => s.Id));
        var red = Assert.Single(j, s => s.Warning is not null);
        Assert.Equal(step, red.Id);
        Assert.NotEqual("done", red.Status);
        // Never operated: the steps of surgery itself have nothing in HIS.
        Assert.All(j.SkipWhile(s => s.Id != "or-reception"), s => Assert.Equal("missing", s.Status));
    }

    [Fact]
    public void The_journey_marks_what_the_request_reached()
    {
        var r = Row(1, bookingStatus: 42, approvalNo: 11, approval: 9, reservation: 70001, reservationStatus: 2);
        var j = Service(new Fake()).Journey(r).ToDictionary(s => s.Id);
        Assert.Equal("done", j["admission-request"].Status);   // booked
        Assert.Equal("pending", j["coordinator"].Status);      // approved, no anaesthesia appointment
        Assert.Equal("missing", j["anaesthesia-eval"].Status);
    }

    [Fact]
    public void A_cash_patient_needs_no_approval()
    {
        var (stage, detail, _) = Service(new Fake()).Place(Row(1, company: 0));
        Assert.Equal("not-booked", stage);
        Assert.StartsWith("Cash patient", detail);
    }

    [Fact]
    public async Task Contacts_say_whether_the_patient_was_reached()
    {
        var f = new Fake();
        f.Cases.AddRange([Row(1), Row(2), Row(3)]);
        f.Contacts.AddRange([
            new ContactRow { AdmissionRequestNo = 2, LineItemNo = 1, At = Now.AddDays(-25), Type = 1, Notes = "Called, no answer" },
            new ContactRow { AdmissionRequestNo = 2, LineItemNo = 2, At = Now.AddDays(-22), Type = 2 },
            new ContactRow { AdmissionRequestNo = 3, LineItemNo = 1, At = Now.AddDays(-25), Type = 1, Responded = true, Feedback = "Going elsewhere" },
            new ContactRow { AdmissionRequestNo = 3, LineItemNo = 2, At = Now.AddDays(-20), Type = 9 },
        ]);
        var m = await Service(f).BuildAsync(Doctor, null, Now, CancellationToken.None);
        var byNo = m.Cases.ToDictionary(c => c.AdmissionRequestNo);
        Assert.Equal(("none", 0), (byNo[1].Contact.Status, byNo[1].Contact.Count));
        Assert.Equal(("no-response", 2, "SMS"), (byNo[2].Contact.Status, byNo[2].Contact.Count, byNo[2].Contact.LastType));
        Assert.Equal(("responded", "Going elsewhere", "Contact type 9"), (byNo[3].Contact.Status, byNo[3].Contact.Feedback, byNo[3].Contact.LastType));
        Assert.Equal(1, m.Contacted["none"]);
        // Within a stage: nobody contacted first.
        Assert.Equal([1, 2, 3], m.Cases.Select(c => c.AdmissionRequestNo));
    }

    [Fact]
    public async Task Only_requests_old_enough_count_and_stages_follow_the_pathway()
    {
        var f = new Fake();
        f.Cases.AddRange([Row(1, reservation: 70001, reservationStatus: 4, bookingStatus: 42, approvalNo: 11, approval: 9), Row(2, booking: null)]);
        var m = await Service(f).BuildAsync(Doctor, 90, Now, CancellationToken.None);
        Assert.Equal((Now.Date.AddDays(-90), Now.Date.AddDays(-13)), f.Asked);   // requested 14 days ago or earlier
        Assert.Equal(("2026-09-15", "2026-11-30"), (m.From, m.To));
        Assert.Equal(["no-booking", "or-cancelled"], m.Cases.Select(c => c.Stage));
        Assert.Equal(8, m.Stages.Count);
        Assert.Equal(1, m.Stages.Single(s => s.Id == "no-booking").Count);
    }

    [Fact]
    public async Task By_doctor_counts_each_request_for_every_doctor_in_it_as_their_own_page_does()
    {
        var f = new Fake();
        f.Doctors.AddRange([
            new MissedDoctorRow { DoctorId = 1001, DoctorName = "Dr. Sara Malik", Specialty = "General Surgery" },
            new MissedDoctorRow { DoctorId = 1002, DoctorName = "Dr. Omar Haddad" },
        ]);
        // 1: requested by 1001, operated on by 1002 (reserved, date passed). 2: 1001 only, and 1001 again as the booking doctor.
        // 3: 1002, but 1002 is blocked from the patient. 4: a HIS dummy doctor (not in the doctor list) only.
        f.Cases.AddRange([
            Row(1, bookingStatus: 42, approvalNo: 11, approval: 9, reservation: 70001, reservationStatus: 2, requestDoctor: 1001, surgeon: 1002),
            Row(2, booking: null, requestDoctor: 1001, bookingDoctor: 1001),
            Row(3, booking: null, requestDoctor: 1002),
            Row(4, booking: null, requestDoctor: 1090),
        ]);
        f.Blocked.Add(new BlockedRow { DoctorId = 1002, PatientType = 1, PatientId = 300003 });
        f.Contacts.Add(new ContactRow { AdmissionRequestNo = 1, LineItemNo = 1, At = Now.AddDays(-25), Type = 1, Responded = true });

        var m = await Service(f).ByDoctorAsync(30, Now, CancellationToken.None);

        var byId = m.Doctors.ToDictionary(d => d.DoctorId);
        Assert.Equal([1001, 1002], m.Doctors.Select(d => d.DoctorId));                  // most missed first
        Assert.Equal((2, 1, 1, 1), (byId[1001].Total, byId[1001].Stages["date-passed"], byId[1001].Stages["no-booking"], byId[1001].Responded));
        Assert.Equal((1, 1, 0), (byId[1002].Total, byId[1002].Stages["date-passed"], byId[1002].NotContacted));
        // Requests in all: 1 and 2, each once (3 is blocked for its only doctor, 4 has no listed doctor).
        Assert.Equal(2, m.Requests);
        Assert.Equal(1, m.Contacted["none"]);
        Assert.Equal(1, m.Stages.Single(s => s.Id == "no-booking").Count);
    }

    [Fact]
    public async Task By_doctor_reads_the_whole_period_in_one_query()
    {
        var f = new Fake();
        f.Doctors.Add(new MissedDoctorRow { DoctorId = 1001, DoctorName = "Dr. Sara Malik" });
        f.Cases.Add(Row(1, booking: null, requestDoctor: 1001));

        var m = await Service(f).ByDoctorAsync(90, Now, CancellationToken.None);

        var read = Assert.Single(f.Slices); // not a week at a time: that repeated the query's cost on HIS
        Assert.Equal(Now.Date.AddDays(-90), read.From);
        Assert.Equal((1, 1), (m.Requests, m.Doctors.Single().Total));
    }

    [Fact]
    public async Task A_week_is_the_last_7_days_today_included_without_the_age_rule()
    {
        var f = new Fake();
        var m = await Service(f).BuildAsync(Doctor, 7, Now, CancellationToken.None);
        Assert.Equal((Now.Date.AddDays(-6), Now.Date.AddDays(1)), f.Asked);
        Assert.Equal(0, m.Settings.StaleDays);

        var month = await Service(f).BuildAsync(Doctor, 30, Now, CancellationToken.None);
        Assert.Equal((Now.Date.AddDays(-30), Now.Date.AddDays(-13)), f.Asked);
        Assert.Equal(14, month.Settings.StaleDays);
    }

    [Fact]
    public async Task An_answer_no_longer_fresh_is_shown_at_once_while_a_new_one_is_read()
    {
        using var store = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var builds = 0;
        var gate = new TaskCompletionSource();
        TimeSpan fresh = TimeSpan.FromMilliseconds(50), shown = TimeSpan.FromMinutes(1);
        Task<int> Ask() => OrTracker.Api.Caching.SharedBuild.KeptWhileRenewedAsync(store, "k", fresh, shown, async () =>
        {
            var n = Interlocked.Increment(ref builds);
            if (n == 2) throw new InvalidOperationException("HIS took too long.");
            if (n == 3) await gate.Task;
            return n;
        }, CancellationToken.None);

        Assert.Equal(1, await Ask());
        await Task.Delay(80);
        Assert.Equal(1, await Ask());                       // the new read fails: the last answer stays
        await Task.Delay(80);
        var late = new[] { Ask(), Ask(), Ask() };           // the third read hangs: nobody waits for it, and it runs once
        Assert.All(late, t => Assert.True(t.IsCompletedSuccessfully && t.Result == 1));
        Assert.Equal(3, builds);
        gate.SetResult();
        await Task.Delay(30);
        Assert.Equal(3, await Ask());
    }

    [Fact]
    public async Task A_doctors_list_asked_for_at_once_is_read_from_HIS_once_and_kept()
    {
        var f = new Fake { Delay = TimeSpan.FromMilliseconds(100) };
        f.Cases.Add(Row(1, booking: null, requestDoctor: Doctor.DoctorId));
        var svc = new MissedService(f, Options.Create(new MissedOptions()), Options.Create(new PlanningOptions()),
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        // The page, the dashboard's alert and the background preload at once.
        var all = await Task.WhenAll(svc.BuildAsync(Doctor, 30, CancellationToken.None), svc.BuildAsync(Doctor, 30, CancellationToken.None),
            svc.BuildAsync(Doctor, 30, CancellationToken.None));
        await svc.BuildAsync(Doctor, 30, CancellationToken.None); // kept
        Assert.Equal(1, f.Reads);
        Assert.All(all, m => Assert.Single(m.Cases));
        await svc.BuildAsync(Doctor, 90, CancellationToken.None); // another period is another read
        Assert.Equal(2, f.Reads);
    }
}
