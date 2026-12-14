using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Journey;

/// <summary>
/// Builds the detailed journey of one surgical patient from what HIS holds (issue #4).
/// The steps follow the SME's Surgical and OR workflow (<see cref="OrFlow"/>). Labs and vitals are split into pre-op and post-op by the
/// actual surgery start and end.
/// A step HIS has no data for is returned as missing with "Not recorded in HIS", never blank.
/// </summary>
public sealed class JourneyService(IJourneyQueries q, IOptions<JourneyOptions> options, IOptions<DashboardOptions> dashboard,
    IOptions<PlanningOptions> planning)
{
    private readonly JourneyOptions _o = options.Value;
    private readonly DashboardOptions _dash = dashboard.Value;
    private readonly PlanningOptions _plan = planning.Value;

    public Task<JourneyDto> BuildAsync(int doctorId, int reservationId, CancellationToken ct) =>
        BuildAsync(doctorId, reservationId, DateTime.Now, ct);

    public Task<JourneyDto> BuildAsync(int doctorId, int reservationId, DateTime now, CancellationToken ct) =>
        BuildAsync(doctorId, reservationId, 0, now, ct);

    /// <summary>
    /// The journey of a surgery request that has no OR reservation (a missed opportunity that stopped before the OR): the steps up to the
    /// booking from the request, the steps of surgery itself empty.
    /// </summary>
    public Task<JourneyDto> BuildForRequestAsync(int doctorId, int admissionRequestNo, CancellationToken ct) =>
        BuildAsync(doctorId, 0, admissionRequestNo, DateTime.Now, ct);

    public async Task<JourneyDto> BuildAsync(int doctorId, int reservationId, int admissionRequestNo, DateTime now, CancellationToken ct)
    {
        // The reads that need only the reservation number start with the core query (which checks the patient is the doctor's),
        // so the page waits for one round of HIS queries rather than two. If the check fails, they are cancelled and not used.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var rt = cts.Token;
        // Without a reservation (a request that never reached the OR) the reservation's reads find nothing.
        var coreT = reservationId > 0 ? q.CoreAsync(doctorId, reservationId, rt) : q.CoreByRequestAsync(doctorId, admissionRequestNo, rt);
        var checkT = q.PreOpChecklistAsync(reservationId, rt);
        var safetyT = q.SafetyChecklistAsync(reservationId, rt);
        var careT = q.CarePlanAsync(reservationId, rt);
        var techT = q.TechniqueAsync(reservationId, rt);
        var intraT = q.IntraOpReadingsAsync(reservationId, rt);
        var postAnT = q.PostOpAnesthNotesAsync(reservationId, rt);
        var opT = q.OperativeReportAsync(reservationId, rt);
        var nurseT = q.NursingReportAsync(reservationId, rt);
        var specT = q.SpecimensAsync(reservationId, rt);
        var implantT = q.ImplantsAsync(reservationId, rt);
        var teamT = q.TeamAsync(reservationId, rt);
        var aldreteT = q.AldreteAsync(reservationId, rt);
        var roundsT = q.AldreteRoundsAsync(reservationId, rt);
        var medsT = q.RecoveryMedsAsync(reservationId, rt);
        var airwayT = q.RecoveryAirwayAsync(reservationId, rt);
        var noteT = q.RecoveryNoteAsync(reservationId, rt);
        var inductionT = q.PreInductionAsync(reservationId, rt);
        var antibioticT = q.AntibioticAsync(reservationId, rt);
        Task[] early = [checkT, safetyT, careT, techT, intraT, postAnT, opT, nurseT, specT, implantT, teamT, aldreteT, roundsT, medsT, airwayT, noteT, inductionT, antibioticT];

        JourneyCoreRow? core;
        try { core = await coreT; }
        catch { await Abandon(); throw; }
        if (core is null)
        {
            await Abandon();
            throw AppError.NotFound(reservationId > 0 ? "No such OR reservation for this doctor, or it is not one of their patients."
                : "No such surgery request for this doctor, or it is not one of their patients.");
        }

        async Task Abandon()
        {
            cts.Cancel();
            try { await Task.WhenAll(early); } catch { /* cancelled or failed: not used */ }
        }

        var reqT = q.AdmissionRequestAsync(core.AdmissionRequestNo, ct);
        var admT = q.AdmissionAsync(core.AdmissionNo, ct);
        // Lab results follow their orders straight away, alongside the other reads.
        var labsT = LabsAsync(core.PatientType, core.PatientId, core.AdmissionNo);
        var vitalsT = q.VitalsAsync(core.AdmissionNo, ct);
        // Consents have no admission link in HIS: those signed in the 60 days up to the day after surgery.
        // Without an OR date (no reservation): around the planned surgery, else up to now.
        var around = (core.OperationDate ?? core.PlannedSurgery ?? now).Date;
        var consentT = q.ConsentsAsync(core.PatientId, around.AddDays(-60), around.AddDays(2), ct);
        var preAnT = q.PreAnesthesiaAsync(core.AdmissionRequestNo, core.ReservationId, ct);
        var evalT = q.EvaluationAsync(core.AdmissionRequestNo, core.ReservationId, ct);
        var approvalT = q.ApprovalAsync(core.AdmissionRequestNo, core.AdmissionNo, ct);
        var apptT = q.AppointmentAsync(core.AdmissionRequestNo, ct);
        await Task.WhenAll([reqT, admT, labsT, vitalsT, consentT, preAnT, evalT, approvalT, apptT, .. early]);

        async Task<(IReadOnlyList<LabOrderRow> Orders, IReadOnlyList<LabResultRow> Results)> LabsAsync(byte patientType, int patientId, int admissionNo)
        {
            var o = await q.LabOrdersAsync(patientType, patientId, admissionNo, ct);
            return (o, await q.LabResultsAsync(o.Select(x => x.OrderNo).ToList(), ct));
        }

        var induction = inductionT.Result;
        var surgery = core.OperationDate is { } od ? HisTime.Span(od, core.ActualStart, core.ActualEnd) : ((DateTime?)null, (DateTime?)null);
        var surgeryStart = surgery.Item1 ?? HisTime.Clock(induction?.SurgeryStart);
        var surgeryEnd = surgery.Item2 ?? HisTime.Clock(induction?.SurgeryEnd);
        var anaes = core.OperationDate is { } od3 ? HisTime.Span(od3, core.AnesthesiaStart, core.AnesthesiaEnd) : ((DateTime?)null, (DateTime?)null);
        var times = new OrTimes(HisTime.Clock(induction?.RoomIn), anaes.Item1 ?? HisTime.Clock(induction?.AnaesthesiaStart), surgeryStart, surgeryEnd,
            anaes.Item2 ?? HisTime.Clock(induction?.AnaesthesiaEnd), HisTime.Clock(induction?.RoomOut));

        var (orders, results) = labsT.Result;
        var resultsByOrder = results.GroupBy(r => r.OrderNo).ToDictionary(g => g.Key, g => (IReadOnlyList<LabResultRow>)g.ToList());
        var req = reqT.Result;

        // Radiology before surgery: from the lookback before the request up to the surgery (or now).
        var radFrom = (req?.RequestDate ?? core.OperationDate ?? now).Date.AddDays(-_o.RadiologyLookbackDays);
        var radTo = surgeryStart ?? core.OperationDate?.Date.AddDays(1) ?? now;
        var rad = await q.RadiologyAsync(core.PatientType, core.PatientId, radFrom, radTo > radFrom ? radTo : now, ct);

        var (preLabs, postLabs) = SplitLabs(orders, resultsByOrder, surgeryStart);
        var (preVitals, postVitals) = SplitVitals(vitalsT.Result, surgeryStart, surgeryEnd);
        var preAn = preAnT.Result;
        var typeLabel = core.AnesthesiaType is { } t
            ? (_o.AnesthesiaTypes.TryGetValue(t, out var l) ? l : _dash.AnesthesiaTypes.TryGetValue(t, out var l2) ? l2 : $"Type {t}")
            : null;

        var header = BuildHeader(core, req, admT.Result, surgeryStart, surgeryEnd, preAn?.Allergies);
        var comparison = BuildComparison(preLabs, postLabs, preVitals, postVitals);
        // The OR flow (OrFlow.Steps), then the steps after it (OrFlow.AfterSteps).
        var steps = new List<JourneyStep>
        {
            StepAdmissionRequest(req, core),
            StepCoordinator(req, approvalT.Result, preLabs, rad, apptT.Result, evalT.Result),
            StepEvaluation(evalT.Result, preAn, careT.Result),
            StepAdmissionBooking(StepAdmitted(admT.Result, consentT.Result), StepBookingConfirmed(core, teamT.Result, opT.Result)),
            StepReception(core, checkT.Result, consentT.Result, preVitals),
            StepHolding(safetyT.Result, induction, careT.Result,
                PreOpAntibiotic(antibioticT.Result, surgeryStart, core.OperationDate, _o.AntibioticWindowMinutes)),
            StepOperationRoom(
                StepIntraOp(core, times, typeLabel, techT.Result, intraT.Result, nurseT.Result, specT.Result, implantT.Result, postAnT.Result, admT.Result, noteT.Result),
                StepRecovery(times, aldreteT.Result, roundsT.Result, medsT.Result, airwayT.Result, noteT.Result, postVitals)),
            StepWardHandover(noteT.Result, opT.Result, medsT.Result, postAnT.Result, times),
            StepVitals("postop-vitals", postVitals) with { AfterSurgery = true },
            StepLabs("postop-labs", postLabs) with { AfterSurgery = true },
        };

        return new JourneyDto(header, comparison, steps, now, new JourneySettings(_o.ComparisonLabCodes.ToList()));
    }

    /// <summary>The five times of the procedure, in the SME's order.</summary>
    private sealed record OrTimes(DateTime? RoomIn, DateTime? AnaesthesiaStart, DateTime? SurgeryStart, DateTime? SurgeryEnd,
        DateTime? AnaesthesiaEnd, DateTime? RoomOut);

    private static JourneyHeader BuildHeader(JourneyCoreRow core, AdmissionRequestDetailRow? req, AdmissionDetailRow? adm,
        DateTime? start, DateTime? end, string? allergies)
    {
        var age = core.DateOfBirth is { } dob ? (int?)Math.Max(0, (int)((DateTime.Today - dob.Date).TotalDays / 365.25)) : null;
        var sex = core.Gender switch { 1 => "Male", 2 => "Female", _ => null };
        var name = Tidy(core.PatientName) ?? string.Join(' ', new[] { core.FirstName, core.LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new JourneyHeader(
            core.ReservationId, core.AdmissionRequestNo, core.AdmissionNo, core.PatientId,
            string.IsNullOrWhiteSpace(name) ? null : name,
            core.PatientId.ToString(CultureInfo.InvariantCulture), age, sex,
            core.AdmissionNo > 0 ? core.AdmissionNo.ToString(CultureInfo.InvariantCulture) : null,
            adm?.RoomId is { } r ? $"Room {r}" : null, adm?.BedId is { } b ? $"Bed {b}" : null,
            Tidy(req?.Diagnosis), Lines(core.Procedures), Tidy(core.Theatre), core.OperationDate,
            Tidy(core.Surgeon), Tidy(core.Anaesthetist), Tidy(core.Asa),
            core.Priority is 1 || (req?.Emergency ?? false) ? "Emergency" : core.Priority is 2 ? "Elective" : core.Priority?.ToString(),
            Tidy(allergies), start, end);
    }

    private static (List<LabBundle> Pre, List<LabBundle> Post) SplitLabs(
        IReadOnlyList<LabOrderRow> orders, Dictionary<int, IReadOnlyList<LabResultRow>> results, DateTime? surgeryStart)
    {
        var pre = new List<LabBundle>();
        var post = new List<LabBundle>();
        foreach (var o in orders)
        {
            results.TryGetValue(o.OrderNo, out var rows);
            rows ??= [];
            var bundle = new LabBundle(o, rows);
            var at = o.OrderDate ?? rows.Select(r => r.ResultedOn).FirstOrDefault(t => t is not null);
            if (surgeryStart is null || at is null || at < surgeryStart) pre.Add(bundle);
            else post.Add(bundle);
        }
        return (pre, post);
    }

    private static (List<(JourneyVitalRow Row, DateTime At)> Pre, List<(JourneyVitalRow Row, DateTime At)> Post) SplitVitals(
        IReadOnlyList<JourneyVitalRow> vitals, DateTime? surgeryStart, DateTime? surgeryEnd)
    {
        var pre = new List<(JourneyVitalRow, DateTime)>();
        var post = new List<(JourneyVitalRow, DateTime)>();
        foreach (var v in vitals)
        {
            var at = HisTime.At(v.VitalSignDate, v.ActualTimeTaken) ?? v.VitalSignDate;
            if (surgeryStart is null || at < surgeryStart) pre.Add((v, at));
            else if (surgeryEnd is not null && at >= surgeryEnd) post.Add((v, at));
            else if (surgeryEnd is null && at >= surgeryStart) post.Add((v, at));
        }
        return (pre, post);
    }

    private IReadOnlyList<ComparisonRow> BuildComparison(
        List<LabBundle> preLabs, List<LabBundle> postLabs,
        List<(JourneyVitalRow Row, DateTime At)> preVitals, List<(JourneyVitalRow Row, DateTime At)> postVitals)
    {
        var rows = new List<ComparisonRow>();
        var preLatest = LatestLabs(preLabs);
        var postLatest = LatestLabs(postLabs);

        foreach (var code in _o.ComparisonLabCodes)
        {
            preLatest.TryGetValue(code, out var pre);
            postLatest.TryGetValue(code, out var post);
            var label = pre.Name ?? post.Name ?? code;
            var unit = ExtractUnit(pre.Range) ?? ExtractUnit(post.Range);
            var (change, dir, highlight) = Diff(pre.Value, post.Value, code, post.Flag, post.Critical, isLab: true);
            rows.Add(new ComparisonRow("lab", code, label, unit, pre.Value, pre.At, post.Value, post.At, change, dir, highlight,
                pre.Value is null && post.Value is null ? "Not recorded in HIS" : null));
        }

        var preBp = preVitals.LastOrDefault(x => x.Row.Systolic is not null);
        var postBp = postVitals.LastOrDefault(x => x.Row.Systolic is not null);
        var (bpChange, bpDir, bpHighlight) = Diff(
            preBp.Row?.Systolic?.ToString(CultureInfo.InvariantCulture),
            postBp.Row?.Systolic?.ToString(CultureInfo.InvariantCulture),
            "systolic", null, null, false);
        rows.Add(new ComparisonRow(
            "vital", "bp", "Blood pressure", "mmHg",
            preBp.Row is null ? null : $"{preBp.Row.Systolic}/{preBp.Row.Diastolic}", preBp.Row is null ? null : preBp.At,
            postBp.Row is null ? null : $"{postBp.Row.Systolic}/{postBp.Row.Diastolic}", postBp.Row is null ? null : postBp.At,
            bpChange, bpDir, bpHighlight, preBp.Row is null && postBp.Row is null ? "Not recorded in HIS" : null));

        AddVital(rows, preVitals, postVitals, "pulse", "Pulse", "bpm", v => v.Pulse?.ToString(CultureInfo.InvariantCulture));
        AddVital(rows, preVitals, postVitals, "temperature", "Temperature", "°C", v => v.Temperature?.ToString("0.0", CultureInfo.InvariantCulture));
        AddVital(rows, preVitals, postVitals, "spo2", "SpO₂", "%", v => v.Spo2?.ToString(CultureInfo.InvariantCulture));
        AddVital(rows, preVitals, postVitals, "hews", "HEWS score", null, v => v.Hews?.ToString(CultureInfo.InvariantCulture));

        // A measure with no value on either side of surgery has nothing to compare: left out.
        return rows.Where(r => r.PreValue is not null || r.PostValue is not null).ToList();
    }

    private void AddVital(List<ComparisonRow> rows, List<(JourneyVitalRow Row, DateTime At)> preVitals,
        List<(JourneyVitalRow Row, DateTime At)> postVitals, string key, string label, string? unit, Func<JourneyVitalRow, string?> pick)
    {
        var pre = preVitals.LastOrDefault(x => pick(x.Row) is not null);
        var post = postVitals.LastOrDefault(x => pick(x.Row) is not null);
        var preV = pre.Row is null ? null : pick(pre.Row);
        var postV = post.Row is null ? null : pick(post.Row);
        var (change, dir, highlight) = Diff(preV, postV, key, null, null, false);
        rows.Add(new ComparisonRow("vital", key, label, unit, preV, pre.Row is null ? null : pre.At, postV, post.Row is null ? null : post.At,
            change, dir, highlight, preV is null && postV is null ? "Not recorded in HIS" : null));
    }

    private (string? Change, string? Direction, bool Highlight) Diff(
        string? pre, string? post, string key, string? postFlag, string? postCrit, bool isLab)
    {
        var outOfRange = !string.IsNullOrEmpty(postFlag) || !string.IsNullOrEmpty(postCrit);
        if (pre is null || post is null) return (null, null, outOfRange);
        if (!TryNum(pre, out var a) || !TryNum(post, out var b)) return (null, null, outOfRange);
        var delta = b - a;
        var dir = delta > 0.0001 ? "up" : delta < -0.0001 ? "down" : "flat";
        var change = dir switch
        {
            "up" => $"▲ {Fmt(Math.Abs(delta))}",
            "down" => $"▼ {Fmt(Math.Abs(delta))}",
            _ => "no change",
        };
        var thresholds = isLab ? _o.LabChangeThresholds : _o.VitalChangeThresholds;
        var over = thresholds.TryGetValue(key, out var t) && Math.Abs(delta) >= t;
        return (change, dir, over || outOfRange);
    }

    private static Dictionary<string, LabPoint> LatestLabs(List<LabBundle> bundles)
    {
        var map = new Dictionary<string, LabPoint>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bundles)
        {
            foreach (var r in b.Results.Where(x => !string.IsNullOrWhiteSpace(x.Value) && !string.IsNullOrWhiteSpace(x.TestCode)))
            {
                var at = r.ResultedOn ?? b.Order.OrderDate;
                if (!map.TryGetValue(r.TestCode!, out var cur) || (at is not null && (cur.At is null || at > cur.At)))
                    map[r.TestCode!] = new LabPoint(r.TestName, r.Value, r.Range, r.Flag, r.CriticalFlag, at);
            }
        }
        return map;
    }

    // ── The OR flow ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>1. The admission request: clinical details, and the procedure scheduled (the OT booking request).</summary>
    private static JourneyStep StepAdmissionRequest(AdmissionRequestDetailRow? r, JourneyCoreRow core)
    {
        const string id = "admission-request";
        if (r is null) return Missing(id);
        var (status, text) = OrFlow.Request(r.RequestDate, core.BookingNo, core.BookingRequestDate, core.BookingStatus,
            reserved: core.ReservationId > 0 && core.Status is not (4 or 5));
        var fields = new List<JourneyField>
        {
            F("Request no.", r.AdmissionRequestNo.ToString(CultureInfo.InvariantCulture)),
            F("Requested", Dt(r.RequestDate)), F("Expected admission", Dt(r.ExpectedAdmission)),
            F("Diagnosis", r.Diagnosis), F("Plan of care", r.PlanOfCare), F("Main line of treatment", r.MainLineOfTreatment),
            F("Pre-op orders", r.PreOpOrders), F("Risk factors", r.RiskFactors),
            F("Past medical history", r.PastMedicalHistory), F("Past surgical history", r.PastSurgicalHistory),
            F("Estimated cost", r.EstimatedCost?.ToString("0.##", CultureInfo.InvariantCulture)),
            F("Type of admission", r.TypeOfAdmission), F("Emergency", r.Emergency ? "Yes" : "No"),
        };
        var sections = new List<JourneySection>
        {
            new("Doctors", [F("Requesting doctor", r.RequestingDoctor), F("Admitting doctor", r.AdmittingDoctor), F("Referring doctor", r.ReferringDoctor)]),
            new("Clinical details", fields),
            new("Procedure scheduled (OT booking request)",
            [
                F("Request no.", core.BookingNo?.ToString(CultureInfo.InvariantCulture)), F("Request date", Dt(core.BookingRequestDate)),
                F("Requested by", core.BookingDoctor), F("Planned surgery", Dt(core.PlannedSurgery)),
                F("Priority", core.Priority switch { 1 => "Emergency", 2 => "Elective", null => null, var p => p.ToString() }),
                F("Procedures", Lines(core.Procedures)), F("Assistants", core.AssistantDoctors),
            ]),
        };
        var what = Join(Tidy(r.Diagnosis), text);
        return status == OrFlow.Done
            ? Done(id, r.RequestDate, r.RequestingDoctor, what, sections)
            : Pending(id, r.RequestDate, r.RequestingDoctor, what, sections);
    }

    /// <summary>2. The OR coordinator's follow-up: the insurer's approval, labs and radiology resulted, the anaesthesia appointment.</summary>
    private JourneyStep StepCoordinator(AdmissionRequestDetailRow? req, ApprovalRow? approval, List<LabBundle> labs, IReadOnlyList<RadReportRow> rad,
        AppointmentRow? appt, EvaluationRow? ev)
    {
        const string id = "coordinator";
        var kind = approval is null ? (ApprovalKind?)null : InsuranceApproval.Classify(approval.Status, approval.StatusLabel, _plan);
        var insured = req?.CompanyId is > 0 || approval is not null;
        var (apStatus, apText) = OrFlow.Approval(insured, kind, approval?.StatusLabel);
        var labsResulted = labs.Count(b => b.Results.Count > 0 && b.Results.All(r => r.ResultedOn is not null));
        var (invStatus, invText) = OrFlow.Investigations(labs.Count, labsResulted, rad.Count, rad.Count(x => x.Reported));
        var (apptStatus, apptText) = OrFlow.Appointment(appt?.Date, appt?.TimeStart, ev?.ResultCode is > 0);
        var status = OrFlow.Combine(apStatus, invStatus, apptStatus);

        var sections = new List<JourneySection>
        {
            new("Checks", [], [
                Row(("Check", "Insurance approval"), ("Status", StatusWord(apStatus)), ("Detail", apText)),
                Row(("Check", "Labs and radiology"), ("Status", StatusWord(invStatus)), ("Detail", invText)),
                Row(("Check", "Anaesthesia appointment"), ("Status", StatusWord(apptStatus)), ("Detail", apptText)),
            ]),
        };
        if (approval is not null)
            sections.Add(new JourneySection("Insurance approval",
            [
                F("Insurer", approval.Insurer ?? req?.Insurer), F("Status", apText), F("Approval no.", approval.ApprovalNo.ToString(CultureInfo.InvariantCulture)),
                F("Insurer reference", approval.InsurerApprovalNo), F("Submitted", Dt(approval.SubmittedOn)), F("Decided", Dt(approval.DecidedOn)),
                F("Valid to", approval.ValidTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                F("Requested", approval.RequestedAmount?.ToString("0.##", CultureInfo.InvariantCulture)),
                F("Approved", approval.ApprovedAmount?.ToString("0.##", CultureInfo.InvariantCulture)), F("Remarks", approval.Remarks),
            ]));
        else sections.Add(new JourneySection("Insurance approval", [F("Insurer", req?.Insurer ?? (insured ? null : "None (cash)")), F("Status", apText)]));
        if (labs.Count > 0)
            sections.Add(new JourneySection("Pre-op labs", [], labs.Select(b => Row(
                ("Order", b.Order.OrderNo.ToString(CultureInfo.InvariantCulture)), ("Tests", LabTestNames(b.Results)),
                ("Ordered", Dt(b.Order.OrderDate)), ("By", Tidy(b.Order.OrderingDoctor)),
                ("Resulted", b.Results.Count > 0 && b.Results.All(r => r.ResultedOn is not null) ? Dt(b.Results.Max(r => r.ResultedOn)) : "Awaiting"))).ToList()));
        if (rad.Count > 0)
            sections.Add(new JourneySection("Radiology", [], rad.Select(x => Row(
                ("Study", x.Study), ("Done", Dt(x.StudyOn)), ("Reported", x.Reported ? Dt(x.ReportedOn) ?? "Yes" : "Awaiting report"), ("Findings", x.Findings))).ToList()));
        sections.Add(new JourneySection("Anaesthesia appointment", appt is null
            ? [F("Appointment", apptText)]
            : [F("Date", appt.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), F("Time", appt.TimeStart), F("Anaesthetist", appt.Anaesthetist),
               F("Booked", Join(Dt(appt.BookedOn), appt.BookedBy))]));

        var when = new[] { approval?.DecidedOn ?? approval?.SubmittedOn, appt?.BookedOn,
            labs.SelectMany(b => b.Results).Max(r => r.ResultedOn), rad.Max(x => x.ReportedOn) }.Max();
        var warning = kind is ApprovalKind.Rejected ? "Rejected by the insurer" : null;
        var what = status == OrFlow.Done ? "Approval, investigations and anaesthesia appointment in place"
            : string.Join("; ", new[] { (apStatus, apText), (invStatus, invText), (apptStatus, apptText) }.Where(x => x.Item1 != OrFlow.Done).Select(x => x.Item2));
        var step = status switch
        {
            OrFlow.Done => Done(id, when, appt?.BookedBy, what, sections),
            OrFlow.Pending => Pending(id, when, appt?.BookedBy, what, sections),
            _ => Missing(id, "Not recorded in HIS", sections),
        };
        return step with { Warning = warning };
    }

    /// <summary>3. Anaesthesia evaluation: fit or unfit, consent, NPO instruction.</summary>
    private static JourneyStep StepEvaluation(EvaluationRow? ev, PreAnesthesiaRow? pre, AnesthesiaCarePlanRow? care)
    {
        const string id = "anaesthesia-eval";
        var unfit = OrFlow.IsUnfit(ev?.ResultCode, ev?.Result);
        var sections = new List<JourneySection>();
        if (ev is not null)
        {
            sections.Add(new JourneySection("Evaluation",
            [
                F("Assessment", ev.Result ?? (ev.ResultCode is { } c ? $"Code {c}" : null)), F("Fit for surgery", ev.ResultCode is > 0 ? (unfit ? "Unfit" : "Fit") : null),
                F("ASA physical status", ev.Asa),
                F("Anaesthesia consent taken", YesNo(ev.ConsentTaken)), F("High-risk consent taken", YesNo(ev.HighRiskConsentTaken)),
                F("NPO guidelines given", YesNo(ev.NpoPerGuidelines)),
                F("Booked in", ev.FromClinic ? "Anaesthesia clinic" : "Surgery reservation"),
            ],
            new[] { (ev.Evaluator1, ev.EvaluatorDate1, ev.Comment1), (ev.Evaluator2, ev.EvaluatorDate2, ev.Comment2), (ev.Evaluator3, ev.EvaluatorDate3, ev.Comment3) }
                .Where(e => !string.IsNullOrWhiteSpace(e.Item1))
                .Select(e => Row(("Evaluator", e.Item1), ("Date", Dt(e.Item2)), ("Comment", e.Item3))).ToList()));
        }
        if (pre is not null)
        {
            sections.Add(new JourneySection("Pre-anaesthesia assessment",
            [
                F("Allergies", pre.Allergies), F("Current medication", pre.CurrentMedication), F("Previous anaesthesia", pre.PreviousAnesthesia),
                F("Lab results", pre.LabResults), F("ECG", pre.Ecg), F("CXR", pre.Cxr), F("Echo", pre.Echo),
            ]));
        }
        if (care is not null) sections.Add(new JourneySection("Care plan", [F("Date", Dt(care.PlanDate)), F("Plan", care.Plan), F("By", care.CreatedBy)]));

        var when = ev?.EvaluatorDate1 ?? ev?.CreatedOn ?? care?.PlanDate;
        var who = Tidy(ev?.Evaluator1) ?? care?.CreatedBy;
        var extras = ev is null ? null : string.Join(", ", new[]
        {
            ev.ConsentTaken is true ? "consent taken" : ev.ConsentTaken is false ? "consent not taken" : null,
            ev.NpoPerGuidelines is true ? "NPO per guidelines" : ev.NpoPerGuidelines is false ? "NPO not given" : null,
        }.Where(x => x is not null));
        var result = ev?.Result ?? (ev?.ResultCode is { } rc ? $"Result code {rc}" : null);
        var step = OrFlow.Evaluation(ev?.ResultCode, sections.Count > 0, unfit) switch
        {
            OrFlow.Done => Done(id, when, who, Join(result, extras), sections),
            OrFlow.Pending => Pending(id, when, who, unfit ? Join($"Unfit: {result}", extras) : "Evaluation result not recorded", sections),
            _ => Missing(id),
        };
        return step with { Warning = unfit ? $"Unfit for surgery: {result}" : null };
    }

    /// <summary>
    /// 4. Admission &amp; OT Booking: the admission part, then the booking part, as one step with all their sections
    /// (<see cref="OrFlow.AdmissionBooking"/>). When: the later of the two; who: the booking's (the surgeon) before the admission's.
    /// </summary>
    private static JourneyStep StepAdmissionBooking(JourneyStep admission, JourneyStep booking)
    {
        var (status, text) = OrFlow.AdmissionBooking((admission.Status, admission.What ?? admission.MissingMessage ?? "Not admitted"),
            (booking.Status, booking.What ?? booking.MissingMessage ?? "No OR reservation"));
        var sections = admission.Sections.Concat(booking.Sections).ToList();
        var when = new[] { admission.When, booking.When }.Max();
        var who = booking.Who ?? admission.Who;
        return status switch
        {
            OrFlow.Done => Done(AdmissionBookingId, when, who, text, sections),
            OrFlow.Pending => Pending(AdmissionBookingId, when, who, text, sections),
            _ => Missing(AdmissionBookingId, text, sections.Count == 0 ? null : sections),
        };
    }

    private const string AdmissionBookingId = "admission-booking";

    /// <summary>The admission part of Admission &amp; OT Booking: admission details and the general consent.</summary>
    private JourneyStep StepAdmitted(AdmissionDetailRow? a, IReadOnlyList<ConsentRow> consents)
    {
        const string id = AdmissionBookingId;
        if (a is null) return Missing(id);
        var general = consents.Where(c => _o.GeneralConsentIds.Contains(c.ConsentId)).ToList();
        var consented = a.ConsentTaken || general.Any(c => c.SignedOn is not null);
        var (status, text) = OrFlow.Admission(a.AdmissionDate, consented);
        var sections = new List<JourneySection>
        {
            new("Admission",
            [
                F("Admission no.", a.AdmissionNo.ToString(CultureInfo.InvariantCulture)),
                F("Admitted", Dt(a.AdmissionDate)), F("Discharged", Dt(a.DischargeDate)),
                F("Admitting doctor", a.AdmittingDoctor), F("Performing doctor", a.PerformingDoctor),
                F("Room", a.RoomId), F("Bed", a.BedId), F("From ER", a.FromEr ? "Yes" : "No"), F("ICU", a.InIcu ? "Yes" : "No"),
            ]),
            new("General consent", [F("Signed", consented ? "Yes" : "No")],
                general.Count == 0 ? null : general.Select(c => Row(("Form", c.ConsentName), ("Signed", Dt(c.SignedOn) ?? "Not signed"), ("By", c.SignedBy))).ToList()),
        };
        var where = a.RoomId is { } r ? (a.BedId is { } bed ? $"Room {r}, bed {bed}" : $"Room {r}") : "Admitted";
        return status == OrFlow.Done
            ? Done(id, a.AdmissionDate, a.AdmittingDoctor, where, sections)
            : Pending(id, a.AdmissionDate, a.AdmittingDoctor, $"{where} · general consent not signed", sections);
    }

    /// <summary>
    /// The booking part of Admission &amp; OT Booking: the OT booking request's approval and the OR reservation, with the OR doctors and team.
    /// Done once the reservation is confirmed.
    /// </summary>
    private static JourneyStep StepBookingConfirmed(JourneyCoreRow core, IReadOnlyList<TeamMemberRow> team, OperativeReportRow? op)
    {
        const string id = AdmissionBookingId;
        var (status, text) = OrFlow.BookingConfirmation(core.OperationDate is not null, core.ConfirmedOn, core.BookingStatus);
        var (_, bookingText) = OrFlow.Booking(core.BookingNo, core.BookingRequestDate, core.BookingStatus, core.ConfirmedOn);
        var slot = core.OperationDate is null ? null : $"{core.OperationDate:ddd d MMM} {core.TimeStart ?? "—"}–{core.TimeEnd ?? "—"}";
        var surgeon = Tidy(core.Surgeon) ?? Tidy(op?.Surgeon);
        var sections = new List<JourneySection>
        {
            new("OT booking request", [F("Request", bookingText), F("Cancel reason", core.CancelReason)]),
            new("OR reservation",
            [
                F("Theatre", core.Theatre), F("Surgery date", core.OperationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                F("Planned start", core.TimeStart), F("Planned end", core.TimeEnd),
                F("Booked", Join(Dt(core.BookedOn), core.BookedByName)),
                F("Confirmed", core.ConfirmedOn is null ? "Not yet confirmed" : Join(Dt(core.ConfirmedOn), core.ConfirmedByName)),
                F("Rescheduled", Join(Dt(core.RescheduledOn), core.RescheduledByName)), F("Reschedule reason", core.RescheduleReason),
            ]),
            new("OR doctors", [F("Surgeon", surgeon), F("Assistants", op?.Assistant ?? core.AssistantDoctors), F("Anaesthetist", core.Anaesthetist ?? op?.Anaesthetist)]),
        };
        if (team.Count > 0)
        {
            sections.Add(new JourneySection("OR team", [],
                team.Select(t => Row(
                    ("Role", t.MedicalStaffType switch { 1 => "Surgeon", 2 => "Anaesthetist", 3 => "Scrub nurse", 4 => "Circulating nurse", _ => $"Type {t.MedicalStaffType}" }),
                    ("Name", t.Name))).ToList()));
        }
        var what = Join(Tidy(core.Theatre), slot);
        return status switch
        {
            OrFlow.Done => Done(id, core.ConfirmedOn, core.ConfirmedByName ?? surgeon, what, sections),
            OrFlow.Pending => Pending(id, core.BookedOn ?? core.BookingRequestDate, core.BookedByName ?? core.BookingDoctor, Join(what, text), sections),
            _ => core.OperationDate is null && core.BookingNo is not > 0 ? Missing(id) : Missing(id, text, sections),
        };
    }

    /// <summary>5. Handover from the ward and arrival at OR reception: ID check, the final pre-op checklist, who handed over and received.</summary>
    private JourneyStep StepReception(JourneyCoreRow core, IReadOnlyList<ChecklistRow> check, IReadOnlyList<ConsentRow> consents,
        List<(JourneyVitalRow Row, DateTime At)> preVitals)
    {
        const string id = "or-reception";
        var endorsed = check.Where(c => c.EndorsedOn is not null).MinBy(c => c.EndorsedOn);
        var received = check.Where(c => c.ReceivedOn is not null).MaxBy(c => c.ReceivedOn);
        var (status, text) = OrFlow.Reception(core.ArrivedOn, endorsed?.EndorsedOn, received?.ReceivedOn);
        var idItems = check.Where(c => _o.IdVerificationItemIds.Contains(c.LineItemId)).ToList();
        var idText = _o.IdVerificationItemIds.Length == 0 ? null
            : idItems.Count == 0 ? "Not recorded" : idItems.All(c => c.IsYes is true) ? "Verified" : "Not verified";
        var no = check.Where(c => c.IsYes is false).ToList();
        var checklistText = check.Count == 0 ? "Not recorded" : no.Count == 0 ? $"Complete ({check.Count} items)" : $"{no.Count} of {check.Count} items answered No";

        var sections = new List<JourneySection>
        {
            new("Handover",
            [
                F("Handed over by ward", Join(Dt(endorsed?.EndorsedOn), endorsed?.EndorsedBy)),
                F("Received at OR reception", Join(Dt(received?.ReceivedOn), received?.ReceivedBy)),
                F("Arrived in OR", Dt(core.ArrivedOn)), F("Theatre", core.Theatre),
                F("ID verification", idText), F("Pre-op checklist", checklistText),
            ]),
        };
        if (check.Count > 0)
            sections.Add(new JourneySection("Pre-op checklist", [],
                check.Select(c => Row(("Item", (Tidy(c.ItemText) ?? $"Item {c.LineItemId}") + (_o.IdVerificationItemIds.Contains(c.LineItemId) ? " (ID check)" : "")),
                    ("Answer", c.IsYes is true ? "Yes" : c.IsYes is false ? "No" : null), ("Comments", Tidy(c.Comments)))).ToList()));
        if (consents.Count > 0)
            sections.Add(new JourneySection("Consent forms", [], consents.Select(c => Row(("Form", c.ConsentName), ("Signed", Dt(c.SignedOn)), ("By", c.SignedBy))).ToList()));
        if (preVitals.Count > 0) sections.Add(new JourneySection("Pre-op vitals", [], VitalsPivot(preVitals)));

        var warning = no.Count > 0 ? $"Pre-op checklist: {no.Count} item(s) answered No"
            : idText == "Not verified" ? "Patient ID not verified" : null;
        var what = Join(text, check.Count > 0 ? checklistText : null);
        var step = status switch
        {
            OrFlow.Done => Done(id, core.ArrivedOn ?? received?.ReceivedOn, received?.ReceivedBy, what, sections),
            OrFlow.Pending => Pending(id, endorsed?.EndorsedOn, endorsed?.EndorsedBy, what, sections),
            _ => sections.Count > 1 ? Missing(id, "Handover not recorded in HIS", sections) : Missing(id),
        };
        return step with { Warning = warning };
    }

    /// <summary>
    /// The pre-op antibiotic (surgical site infection form): given or not, which, when, and how long before incision. Given more than
    /// <paramref name="windowMinutes"/> before incision, or after it, says so. HIS may keep the time alone (on 1900-01-01): it is then
    /// on the OR date; a date alone (00:00) gives no timing.
    /// </summary>
    internal static JourneySection PreOpAntibiotic(AntibioticRow? a, DateTime? incision, DateTime? orDate, int windowMinutes)
    {
        const string title = "Pre-op antibiotic";
        if (a is null) return new(title, [F("Given", "Not recorded in HIS")]);
        var at = a.GivenAt is { } g && g.Year <= 1900 ? (orDate is { } od ? od.Date + g.TimeOfDay : (DateTime?)null) : a.GivenAt;
        var timed = at is { } t && t.TimeOfDay != TimeSpan.Zero;
        string? timing = null;
        if (a.Given is true && timed && incision is { } inc)
        {
            var before = (int)Math.Round((inc - at!.Value).TotalMinutes);
            timing = before < 0 ? $"{-before} min after incision (should be before)"
                : before > windowMinutes ? $"{FmtMinutes(before)} before incision (more than the {windowMinutes}-minute target)"
                : $"{FmtMinutes(before)} before incision (within {windowMinutes} min)";
        }
        return new(title,
        [
            F("Given", a.Given switch { true => "Yes", false => "No", _ => "Not recorded in HIS" }),
            F("Antibiotic", a.Antibiotic),
            F("Given at", a.Given is true ? (timed ? Dt(at) : at is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (no time)" : null) : null),
            F("Before incision", timing),
            F("Recorded", Join(Dt(a.RecordedOn), a.RecordedBy)),
        ]);

        static string FmtMinutes(int m) => m >= 60 ? $"{m / 60} h {m % 60} min" : $"{m} min";
    }

    /// <summary>6. Holding area / pre-op room: the anaesthetist's pre-induction check, pre-medication, the final confirmation (WHO sign-in).</summary>
    private static JourneyStep StepHolding(SafetyChecklistRow? safety, PreInductionRow? ind, AnesthesiaCarePlanRow? care, JourneySection antibiotic)
    {
        const string id = "holding";
        var surgeon = safety?.DoctorVerifyOn is not null;
        var anaesthetist = safety?.AnaesthetistVerifyOn is not null;
        var (status, text) = OrFlow.Holding(surgeon, anaesthetist, ind is not null);
        var sections = new List<JourneySection>
        {
            new("Final confirmation (WHO sign-in)",
            [
                F("Surgeon", surgeon ? Join(Dt(safety!.DoctorVerifyOn), safety.DoctorVerifyBy) : "Not confirmed"),
                F("Anaesthetist", anaesthetist ? Join(Dt(safety!.AnaesthetistVerifyOn), safety.AnaesthetistVerifyBy) : "Not confirmed"),
            ]),
            new("Pre-medication and IV access",
            [
                F("Pre-medication", care?.PreMedication ?? "Not recorded in HIS"), F("Administration", care?.AdministrationMethods),
                F("IV access", "Not recorded in HIS"),
            ]),
            antibiotic,
        };
        if (ind is not null)
            sections.Add(new JourneySection("Pre-induction check",
            [
                F("Reassessed before anaesthesia", YesNo(ind.Reassessed)), F("Chart reviewed", YesNo(ind.ChartReviewed)),
                F("Consent signed", YesNo(ind.ConsentSigned)), F("NPO", YesNo(ind.Npo)), F("NPO since", ind.NpoSince),
                F("Full stomach", YesNo(ind.FullStomach)),
                F("BP", ind.Systolic is { } s && ind.Diastolic is { } d ? $"{s}/{d}" : null), F("Pulse", ind.Pulse?.ToString(CultureInfo.InvariantCulture)),
                F("SpO₂", ind.Spo2?.ToString("0", CultureInfo.InvariantCulture)), F("Temperature", ind.Temperature),
                F("Anaesthetist", ind.Anaesthetist), F("Remarks", ind.Remarks),
            ]));
        var when = new[] { safety?.DoctorVerifyOn, safety?.AnaesthetistVerifyOn }.Max() ?? ind?.CreatedOn;
        var who = Join(surgeon ? safety!.DoctorVerifyBy : null, anaesthetist ? safety!.AnaesthetistVerifyBy : null) ?? ind?.Anaesthetist;
        var warning = ind?.Npo is false ? "Patient not NPO" : ind?.FullStomach is true ? "Full stomach" : null;
        var step = status switch
        {
            OrFlow.Done => Done(id, when, who, text, sections),
            OrFlow.Pending => Pending(id, when, who, text, sections),
            // Something recorded (pre-medication, the antibiotic) is still shown while the confirmation is missing.
            _ => care?.PreMedication is null && antibiotic.Fields[0].Value == "Not recorded in HIS"
                ? Missing(id) : Missing(id, "Final confirmation not recorded in HIS", sections),
        };
        return step with { Warning = warning };
    }

    /// <summary>
    /// 7. Operation Room: the theatre part, then the recovery part, as one step with all their sections (<see cref="OrFlow.OperationRoom"/>).
    /// When and who: the recovery's once the patient is out of theatre, else the theatre's. The theatre's warning (times out of order) stays.
    /// </summary>
    private static JourneyStep StepOperationRoom(JourneyStep theatre, JourneyStep recovery)
    {
        var (status, text) = OrFlow.OperationRoom((theatre.Status, theatre.What ?? ""), (recovery.Status, recovery.What ?? ""));
        if (status == OrFlow.Missing) return theatre;
        var outOfTheatre = theatre.Status == OrFlow.Done;
        var when = outOfTheatre ? recovery.When ?? theatre.When : theatre.When;
        var who = outOfTheatre ? recovery.Who ?? theatre.Who : theatre.Who;
        var sections = theatre.Sections.Concat(recovery.Sections).ToList();
        var step = status == OrFlow.Done ? Done(OrId, when, who, text, sections) : Pending(OrId, when, who, text, sections);
        return step with { Warning = theatre.Warning };
    }

    private const string OrId = "or";

    /// <summary>
    /// The theatre part of the Operation Room: room in, anaesthesia start, surgery start, anaesthesia end and room out, with the times between them,
    /// the intra-op monitoring and what the OR nurses recorded.
    /// </summary>
    private static JourneyStep StepIntraOp(JourneyCoreRow core, OrTimes t, string? typeLabel, AnestheticTechniqueRow? tech,
        IReadOnlyList<IntraOpReadingRow> intra, NursingOpReportRow? nursing, IReadOnlyList<SpecimenRow> specimens, IReadOnlyList<ImplantRow> implants,
        PostOpAnesthNoteRow? post, AdmissionDetailRow? adm, RecoveryNoteRow? note)
    {
        const string id = OrId;
        var (status, text) = OrFlow.IntraOp(t.RoomIn, t.AnaesthesiaStart, t.SurgeryStart, t.SurgeryEnd, t.AnaesthesiaEnd, t.RoomOut);
        var warnings = OrFlow.IntraOpWarnings(("Room time in", t.RoomIn), ("Anaesthesia start", t.AnaesthesiaStart), ("Surgery start", t.SurgeryStart),
            ("Surgery end", t.SurgeryEnd), ("Anaesthesia end", t.AnaesthesiaEnd), ("Room time out", t.RoomOut));
        static string? Mins(DateTime? a, DateTime? b) => a is { } x && b is { } y && y >= x ? $"{(int)(y - x).TotalMinutes} min" : null;
        var destination = adm?.InIcu == true ? "Critical area (ICU)" : t.RoomOut is not null || note is not null ? "Recovery room" : null;

        var sections = new List<JourneySection>
        {
            new("Times", [], [
                Row(("Time", "Room time in"), ("At", Dt(t.RoomIn)), ("What", "Patient transferred to the OR table")),
                Row(("Time", "Anaesthesia start"), ("At", Dt(t.AnaesthesiaStart)), ("What", "Anaesthesia administered")),
                Row(("Time", "Surgery start"), ("At", Dt(t.SurgeryStart)), ("What", "Incision")),
                Row(("Time", "Surgery end"), ("At", Dt(t.SurgeryEnd)), ("What", "Surgery finished")),
                Row(("Time", "Anaesthesia end"), ("At", Dt(t.AnaesthesiaEnd)), ("What", "Reversed, stabilised, airway secured")),
                Row(("Time", "Room time out"), ("At", Dt(t.RoomOut)), ("What", destination is null ? "Left the OR" : $"To {destination.ToLowerInvariant()}")),
            ]),
            new("Durations",
            [
                F("In the OR (room in to out)", Mins(t.RoomIn, t.RoomOut)), F("Anaesthesia", Mins(t.AnaesthesiaStart, t.AnaesthesiaEnd)),
                F("Surgery", Mins(t.SurgeryStart, t.SurgeryEnd)), F("Anaesthesia to incision", Mins(t.AnaesthesiaStart, t.SurgeryStart)),
                F("Room in to incision", Mins(t.RoomIn, t.SurgeryStart)),
                F("Planned", HisTime.Text(core.TimeStart) is { } plannedStart ? $"{plannedStart}–{HisTime.Text(core.TimeEnd) ?? "—"}" : null),
            ]),
            new("Anaesthesia", [F("Type", typeLabel), F("ASA class", core.Asa), F("Anaesthetist", core.Anaesthetist)]),
        };
        if (tech is not null)
            sections.Add(new JourneySection("Anaesthetic technique", [F("Technique", tech.Technique), F("Local anaesthetic", tech.LocalAnaesthetic), F("Narcotic", tech.Narcotic), F("Additive", tech.Additive)]));
        if (intra.Count > 0)
            sections.Add(new JourneySection("Intra-op monitoring", [], IntraOpPivot(intra)));
        if (nursing is not null)
            sections.Add(new JourneySection("Nursing operative report", [F("Notes", nursing.Notes), F("Scrub nurse", nursing.ScrubNurse), F("Circulating nurse", nursing.CirculatingNurse)]));
        if (specimens.Count > 0)
            sections.Add(new JourneySection("Specimens", [], specimens.Select(sp => Row(("Specimen", sp.Specimen), ("Status", sp.Status.ToString(CultureInfo.InvariantCulture)))).ToList()));
        if (implants.Count > 0)
            sections.Add(new JourneySection("Implants", [], implants.Select(i => Row(("Description", i.Description), ("Lot", i.LotNumber), ("Qty", i.Quantity?.ToString(CultureInfo.InvariantCulture)))).ToList()));
        if (post is not null)
            sections.Add(new JourneySection("Post-op anaesthetist notes", [F("Notes", post.Notes), F("Date", Dt(post.NoteDate)), F("By", post.CreatedBy)]));

        var late = t.SurgeryStart is not null && core.OperationDate is { } od && HisTime.At(od, core.TimeStart) is { } planned && t.SurgeryStart > planned
            ? $", started {(int)(t.SurgeryStart.Value - planned).TotalMinutes} min after plan" : "";
        var step = status switch
        {
            OrFlow.Done => Done(id, t.RoomOut ?? t.SurgeryEnd, core.Surgeon,
                Join(text + late, Mins(t.RoomIn, t.RoomOut) is { } room ? $"{room} in the OR" : Mins(t.SurgeryStart, t.SurgeryEnd) is { } sm ? $"surgery {sm}" : null), sections),
            OrFlow.Pending => Pending(id, t.SurgeryStart ?? t.AnaesthesiaStart ?? t.RoomIn, core.Surgeon, text, sections),
            _ => Missing(id),
        };
        return step with { Warning = warnings.Count > 0 ? string.Join("; ", warnings) : null };
    }

    /// <summary>The recovery part of the Operation Room: vitals, pain and nausea treatment, Aldrete scores and the discharge criteria.</summary>
    private JourneyStep StepRecovery(OrTimes t, AldreteRow? aldrete, IReadOnlyList<AldreteRoundRow> rounds, IReadOnlyList<RecoveryMedRow> meds,
        RecoveryAirwayRow? airway, RecoveryNoteRow? note, List<(JourneyVitalRow Row, DateTime At)> postVitals)
    {
        const string id = OrId;
        var any = aldrete is not null || rounds.Count > 0 || meds.Count > 0 || airway is not null || note is not null;
        var score = note?.DischargeScore ?? aldrete?.Score ?? rounds.LastOrDefault()?.Total;
        var (status, text) = OrFlow.Recovery(score, _o.AldreteDischargeMin, any);
        if (!any) return Missing(id);

        var arrived = t.RoomOut ?? t.SurgeryEnd;
        var left = note?.NoteDate;
        var until = left ?? arrived?.AddHours(4);
        var inRecovery = postVitals.Where(v => (arrived is null || v.At >= arrived) && (until is null || v.At <= until)).ToList();
        var sections = new List<JourneySection>
        {
            new("Recovery",
            [
                F("Arrived", Dt(arrived)), F("Discharged from recovery", Dt(left)),
                F("Time in recovery", arrived is { } a && left is { } l && l >= a ? $"{(int)(l - a).TotalMinutes} min" : null),
                F("Discharge criteria", score is { } s ? (s >= _o.AldreteDischargeMin ? $"Met (Aldrete {s} ≥ {_o.AldreteDischargeMin})" : $"Not met (Aldrete {s} < {_o.AldreteDischargeMin})") : "Not scored"),
                F("Recovery nurse", note?.Nurse ?? aldrete?.Nurse),
            ]),
        };
        if (rounds.Count > 0)
            sections.Add(new JourneySection("Aldrete scores",
                [F("What it is", $"Recovery from anaesthesia, scored 0–2 on each criterion, out of 10. Ready to leave recovery at {_o.AldreteDischargeMin} or more.")],
                AldretePivot(rounds, _o.AldreteCriteria, _o.AldreteDischargeMin)));
        if (inRecovery.Count > 0) sections.Add(new JourneySection("Vital signs", [], VitalsPivot(inRecovery)));
        var painNausea = meds.ToList();
        sections.Add(new JourneySection("Pain and nausea", [F("Analgesia plan", note?.AnalgesiaPlan), F("Pain score", inRecovery.LastOrDefault(v => v.Row.PainScore is not null).Row?.PainScore?.ToString(CultureInfo.InvariantCulture))],
            painNausea.Count == 0 ? null : painNausea.Select(m => Row(("Drug", m.Medication), ("Dose", m.Dosage), ("Route", m.Route), ("Time", Dt(m.GivenAt)))).ToList()));
        if (airway is not null) sections.Add(new JourneySection("Airway and oxygen", [F("Airway", airway.Airway), F("Oxygen", airway.Oxygen)]));

        var who = Tidy(note?.Nurse ?? aldrete?.Nurse);
        return status == OrFlow.Done
            ? Done(id, left ?? aldrete?.ScoreDate, who, text, sections)
            : Pending(id, rounds.LastOrDefault()?.At ?? arrived, who, text, sections);
    }

    /// <summary>8. Handover and documentation from recovery to the ward.</summary>
    private static JourneyStep StepWardHandover(RecoveryNoteRow? note, OperativeReportRow? op, IReadOnlyList<RecoveryMedRow> meds,
        PostOpAnesthNoteRow? post, OrTimes t)
    {
        const string id = "ward-handover";
        var (status, text) = OrFlow.WardHandover(note?.TransferredTo, note?.WardNurse, op is not null, t.SurgeryEnd is not null || t.RoomOut is not null);
        var sections = new List<JourneySection>();
        if (note is not null)
        {
            sections.Add(new JourneySection("Handover",
            [
                F("Transferred to", note.TransferredTo), F("Ward nurse", note.WardNurse ?? "Not recorded in HIS"), F("Recovery nurse", note.Nurse),
                F("When", Dt(note.NoteDate)), F("Patient settled", "Not recorded in HIS"),
            ]));
            sections.Add(new JourneySection("Clinical summary",
                [F("Anaesthetist", note.AnaesthetistNote), F("Nurses", note.NursesNote), F("Anaesthetist reassessment", note.Reassessment)]));
        }
        if (op is not null)
            sections.Add(new JourneySection("Procedure notes (operative report)",
            [
                F("Pre-op diagnosis", op.PreOpDiagnosis), F("Post-op diagnosis", op.PostOpDiagnosis),
                F("Operation", op.Operation), F("Incision", op.Incision), F("Findings", op.Finding),
                F("Procedure", op.Procedure), F("Complications", op.Complications), F("Blood loss", op.BloodLoss), F("Blood transfused", op.BloodTransfused),
                F("Wound class", op.WoundClass), F("Sponge count", op.SpongeCount), F("Needle count", op.NeedleCount),
                F("Scrub nurse", op.ScrubNurse), F("Circulating nurse", op.CirculatingNurse), F("Written", Join(Dt(op.NoteDate), op.CreatedBy)),
            ]));
        if (meds.Count > 0)
            sections.Add(new JourneySection("Medications", [], meds.Select(m => Row(("Drug", m.Medication), ("Dose", m.Dosage), ("Route", m.Route), ("Time", Dt(m.GivenAt)))).ToList()));
        if (op?.PostOpInstruction is not null || note?.AnalgesiaPlan is not null || post is not null)
            sections.Add(new JourneySection("Post-op instructions",
                [F("Surgeon", op?.PostOpInstruction), F("Analgesia plan", note?.AnalgesiaPlan), F("Anaesthetist", post?.Notes)]));

        return status switch
        {
            OrFlow.Done => Done(id, note?.NoteDate ?? op?.NoteDate, note?.WardNurse ?? note?.Nurse, text, sections),
            OrFlow.Pending => Pending(id, note?.NoteDate ?? op?.NoteDate, note?.Nurse ?? op?.CreatedBy, text, sections),
            _ => Missing(id),
        };
    }

    private static string StatusWord(string status) => status switch { OrFlow.Done => "Done", OrFlow.Pending => "Waiting", _ => "Not recorded" };

    // ── Labs and vitals (also used after surgery) ────────────────────────────────────────────────────────

    private static JourneyStep StepLabs(string id, List<LabBundle> bundles)
    {
        var (n, title) = (OrFlow.Number(id), OrFlow.Label(id));
        if (bundles.Count == 0) return new JourneyStep(id, n, title, "missing", null, null, null, "Not recorded in HIS", []);
        var sections = new List<JourneySection>();
        DateTime? when = null;
        string? who = null;
        foreach (var b in bundles)
        {
            when ??= b.Order.OrderDate;
            who ??= Tidy(b.Order.OrderingDoctor);
            var fields = new List<JourneyField>
            {
                F("Order no.", b.Order.OrderNo.ToString(CultureInfo.InvariantCulture)),
                F("Ordered", Dt(b.Order.OrderDate)), F("Ordering doctor", b.Order.OrderingDoctor),
            };
            var rows = b.Results.Select(r => Row(
                ("Test", r.TestName ?? r.TestCode), ("Value", r.Value ?? r.TextResult), ("Unit", ExtractUnit(r.Range)), ("Reference", r.Range),
                ("Flag", string.IsNullOrWhiteSpace(r.CriticalFlag) ? r.Flag : $"critical {r.CriticalFlag}"),
                ("Collected", Join(Dt(r.CollectedOn), r.CollectedBy)), ("Received", Join(Dt(r.ReceivedOn), r.ReceivedBy)),
                ("Resulted", Join(Dt(r.ResultedOn), r.ResultedBy)))).ToList();
            sections.Add(new JourneySection($"Order {b.Order.OrderNo}", fields, rows));
        }
        var tests = bundles.Sum(b => b.Results.Count);
        var awaiting = bundles.Sum(b => b.Results.Count == 0 ? 1 : b.Results.Count(r => r.ResultedOn is null));
        var lastResult = bundles.SelectMany(b => b.Results).Max(r => r.ResultedOn);
        var what = $"{tests} test(s) across {bundles.Count} order(s)";
        return awaiting == 0
            ? new JourneyStep(id, n, title, "done", lastResult ?? when, who, $"All resulted · {what}", null, sections)
            : new JourneyStep(id, n, title, "pending", when, who, $"Awaiting results · {what}", null, sections);
    }

    private static JourneyStep StepVitals(string id, List<(JourneyVitalRow Row, DateTime At)> vitals)
    {
        var (n, title) = (OrFlow.Number(id), OrFlow.Label(id));
        if (vitals.Count == 0) return new JourneyStep(id, n, title, "missing", null, null, null, "Not recorded in HIS", []);
        var last = vitals[^1];
        return new JourneyStep(id, n, title, "done", last.At, Tidy(last.Row.Nurse), $"{vitals.Count} reading(s)", null,
            [new JourneySection("Readings", [], VitalsPivot(vitals))]);
    }

    /// <summary>
    /// Vital signs as a pivot table, like the intra-op monitoring: one row per measure (the nurse first), one column per time (in reading order).
    /// Readings at the same minute share a column (values joined); a measure never read is left out.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string?>> VitalsPivot(IReadOnlyList<(JourneyVitalRow Row, DateTime At)> vitals)
    {
        static string TimeOf(DateTime at) => at.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture);
        (string Name, Func<JourneyVitalRow, string?> Value)[] measures =
        [
            ("Nurse", v => Tidy(v.Nurse)),
            ("BP", v => v.Systolic is { } s && v.Diastolic is { } d ? $"{s}/{d}" : null),
            ("Pulse", v => v.Pulse?.ToString()), ("Temp", v => v.Temperature?.ToString("0.0")),
            ("Resp", v => v.Respiration?.ToString()), ("SpO₂", v => v.Spo2?.ToString()),
            ("Weight", v => v.WeightKg?.ToString("0.#")), ("Height", v => v.HeightCm?.ToString("0.#")),
            ("BMI", v => v.Bmi?.ToString("0.0")), ("Pain", v => v.PainScore?.ToString()),
            ("Blood sugar", v => v.BloodSugar?.ToString("0.#")), ("HEWS", v => v.Hews?.ToString()),
        ];
        var times = vitals.Select(v => TimeOf(v.At)).Distinct().ToList();
        return measures
            .Where(m => vitals.Any(v => m.Value(v.Row) is not null))
            .Select(m =>
            {
                var row = new Dictionary<string, string?> { ["Type"] = m.Name };
                foreach (var time in times)
                {
                    var values = vitals.Where(v => TimeOf(v.At) == time).Select(v => m.Value(v.Row)).Where(x => x is not null).Distinct().ToList();
                    row[time] = values.Count == 0 ? null : string.Join(" / ", values);
                }
                return (IReadOnlyDictionary<string, string?>)row;
            }).ToList();
    }

    // ── Step helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private static JourneyStep Missing(string id, string message = "Not recorded in HIS", IReadOnlyList<JourneySection>? sections = null) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "missing", null, null, null, message, sections ?? []);

    private static JourneyStep Done(string id, DateTime? when, string? who, string? what, IReadOnlyList<JourneySection> sections) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "done", when, Tidy(who), Tidy(what), null, sections);

    private static JourneyStep Pending(string id, DateTime? when, string? who, string? what, IReadOnlyList<JourneySection> sections) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "pending", when, Tidy(who), Tidy(what), null, sections);

    /// <summary>
    /// The intra-op readings as a pivot table: one row per reading type (with its unit), one column per time in the order HIS gives
    /// them (by time). Two readings of a type at the same time share a cell; a type not read at a time is empty.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string?>> IntraOpPivot(IReadOnlyList<IntraOpReadingRow> readings)
    {
        static string TimeOf(IntraOpReadingRow r) => TimeColumn(r.Time) ?? "No time";
        static string TypeOf(IntraOpReadingRow r)
        {
            var type = Tidy(r.ReadingType) ?? "Reading";
            return Tidy(r.Unit) is { } unit ? $"{type} ({unit})" : type;
        }
        var times = readings.Select(TimeOf).Distinct().ToList();
        return readings.GroupBy(TypeOf).Select(g =>
        {
            var row = new Dictionary<string, string?> { ["Type"] = g.Key };
            foreach (var time in times)
            {
                var values = g.Where(r => TimeOf(r) == time).Select(r => Tidy(r.ReadingValue)).Where(v => v is not null).ToList();
                row[time] = values.Count == 0 ? null : string.Join(" / ", values);
            }
            return (IReadOnlyDictionary<string, string?>)row;
        }).ToList();
    }

    /// <summary>
    /// The Aldrete assessments as a pivot, like the vital signs: one column per assessment (its time), one row per criterion with its
    /// 0–2 score, then the total out of 10 and whether it meets the discharge criteria (Yes / No). A criterion never scored is left out.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string?>> AldretePivot(IReadOnlyList<AldreteRoundRow> rounds,
        IReadOnlyDictionary<int, string> criteria, int dischargeMin)
    {
        var columns = new List<(string Key, AldreteRoundRow Round)>();
        foreach (var r in rounds)
        {
            var key = TimeColumn(r.Time) ?? r.At?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? $"Assessment {r.Round}";
            if (columns.Any(c => c.Key == key)) key = $"{key} ({r.Round})";
            columns.Add((key, r));
        }
        static int? ScoreOf(AldreteRoundRow r, int type) => type switch
        {
            1 => r.Score1, 2 => r.Score2, 3 => r.Score3, 4 => r.Score4, 5 => r.Score5, _ => null,
        };
        IReadOnlyDictionary<string, string?> Line(string name, Func<AldreteRoundRow, string?> value)
        {
            var row = new Dictionary<string, string?> { ["Criterion"] = name };
            foreach (var (key, r) in columns) row[key] = value(r);
            return row;
        }
        var rows = Enumerable.Range(1, 5)
            .Where(type => rounds.Any(r => ScoreOf(r, type) is not null))
            .Select(type => Line(criteria.TryGetValue(type, out var name) ? name : $"Criterion {type}",
                r => ScoreOf(r, type)?.ToString(CultureInfo.InvariantCulture)))
            .ToList();
        rows.Add(Line("Total", r => $"{r.Total} / 10"));
        rows.Add(Line($"Ready to leave (≥ {dischargeMin})", r => r.Total >= dischargeMin ? "Yes" : "No"));
        return rows;
    }

    /// <summary>
    /// A pivot's column name for a HIS time: HH:mm when HIS's text reads as a time ("1555", "3:55 PM"), else the text as it is.
    /// Never all digits: the browser orders such object keys first, before the row's name column.
    /// </summary>
    public static string? TimeColumn(string? time)
    {
        var text = Tidy(time);
        if (text is null) return null;
        if (HisTime.Text(text) is { } hhmm) return hhmm;
        return text.All(char.IsAsciiDigit) ? $"at {text}" : text;
    }

    /// <summary>The tests of a lab order by name (HIS's LAB_TestMain description, else its code), in order, each once.</summary>
    public static string? LabTestNames(IEnumerable<LabResultRow> results)
    {
        var names = results.OrderBy(r => r.LineItemNo).Select(r => Tidy(r.TestName) ?? Tidy(r.TestCode)).Where(n => n is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    private static IReadOnlyDictionary<string, string?> Row(params (string Key, string? Value)[] cells) =>
        cells.ToDictionary(c => c.Key, c => c.Value);

    private static string? YesNo(bool? b) => b switch { true => "Yes", false => "No", null => null };

    private static JourneyField F(string label, string? value) => new(label, Tidy(value));
    private static string? Dt(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static string? Join(string? a, string? b) => string.IsNullOrWhiteSpace(a) ? Tidy(b) : string.IsNullOrWhiteSpace(b) ? a : $"{a} · {b}";
    private static string? Tidy(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
    private static string? Lines(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return string.Join("; ", s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).Where(x => x is not null));
    }
    private static string? ExtractUnit(string? range)
    {
        if (string.IsNullOrWhiteSpace(range)) return null;
        var parts = range.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[^1].Any(char.IsLetter) ? parts[^1] : null;
    }
    private static bool TryNum(string s, out double v)
    {
        var t = s.Split('/', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }
    private static string Fmt(double v) => v is >= 10 or <= -10 ? v.ToString("0.#", CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record LabBundle(LabOrderRow Order, IReadOnlyList<LabResultRow> Results);
    private readonly record struct LabPoint(string? Name, string? Value, string? Range, string? Flag, string? Critical, DateTime? At);
}
