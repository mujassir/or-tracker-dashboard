using System.Globalization;
using Microsoft.Extensions.Options;
using OrTracker.Api.His;

namespace OrTracker.Api.Journey;

/// <summary>
/// Builds the detailed journey of one surgical patient from what HIS holds (issue #4).
/// Labs and vitals are split into pre-op and post-op by the actual surgery start and end.
/// A step HIS has no data for is returned as missing with "Not recorded in HIS", never blank.
/// </summary>
public sealed class JourneyService(IJourneyQueries q, IOptions<JourneyOptions> options, IOptions<DashboardOptions> dashboard)
{
    private readonly JourneyOptions _o = options.Value;
    private readonly DashboardOptions _dash = dashboard.Value;

    public Task<JourneyDto> BuildAsync(int doctorId, int reservationId, CancellationToken ct) =>
        BuildAsync(doctorId, reservationId, DateTime.Now, ct);

    public async Task<JourneyDto> BuildAsync(int doctorId, int reservationId, DateTime now, CancellationToken ct)
    {
        var core = await q.CoreAsync(doctorId, reservationId, ct)
            ?? throw AppError.NotFound("No such OR reservation for this doctor, or it is not one of their patients.");

        var surgeryStart = core.OperationDate is { } od ? HisTime.At(od, core.ActualStart) : null;
        var surgeryEnd = core.OperationDate is { } od2 ? HisTime.Span(od2, core.ActualStart, core.ActualEnd).End : null;
        var anesthesiaSpan = core.OperationDate is { } od3
            ? HisTime.Span(od3, core.AnesthesiaStart, core.AnesthesiaEnd)
            : ((DateTime?)null, (DateTime?)null);

        var reqT = q.AdmissionRequestAsync(core.AdmissionRequestNo, ct);
        var admT = q.AdmissionAsync(core.AdmissionNo, ct);
        var labsT = q.LabOrdersAsync(core.PatientType, core.PatientId, core.AdmissionNo, ct);
        var vitalsT = q.VitalsAsync(core.AdmissionNo, ct);
        var checkT = q.PreOpChecklistAsync(core.ReservationId, ct);
        var safetyT = q.SafetyChecklistAsync(core.ReservationId, ct);
        // Consents have no admission link in HIS: those signed in the 60 days up to the day after surgery.
        var consentT = q.ConsentsAsync(core.PatientId, core.OperationDate?.Date.AddDays(-60), core.OperationDate?.Date.AddDays(2), ct);
        var preAnT = q.PreAnesthesiaAsync(core.AdmissionRequestNo, core.ReservationId, ct);
        var evalT = q.EvaluationAsync(core.AdmissionRequestNo, core.ReservationId, ct);
        var careT = q.CarePlanAsync(core.ReservationId, ct);
        var techT = q.TechniqueAsync(core.ReservationId, ct);
        var intraT = q.IntraOpReadingsAsync(core.ReservationId, ct);
        var postAnT = q.PostOpAnesthNotesAsync(core.ReservationId, ct);
        var opT = q.OperativeReportAsync(core.ReservationId, ct);
        var nurseT = q.NursingReportAsync(core.ReservationId, ct);
        var specT = q.SpecimensAsync(core.ReservationId, ct);
        var implantT = q.ImplantsAsync(core.ReservationId, ct);
        var teamT = q.TeamAsync(core.ReservationId, ct);
        var aldreteT = q.AldreteAsync(core.ReservationId, ct);
        var medsT = q.RecoveryMedsAsync(core.ReservationId, ct);
        var airwayT = q.RecoveryAirwayAsync(core.ReservationId, ct);
        var noteT = q.RecoveryNoteAsync(core.ReservationId, ct);
        await Task.WhenAll(reqT, admT, labsT, vitalsT, checkT, safetyT, consentT, preAnT, evalT, careT, techT, intraT, postAnT,
            opT, nurseT, specT, implantT, teamT, aldreteT, medsT, airwayT, noteT);

        var orders = labsT.Result;
        var results = await q.LabResultsAsync(orders.Select(o => o.OrderNo).ToList(), ct);
        var resultsByOrder = results.GroupBy(r => r.OrderNo).ToDictionary(g => g.Key, g => (IReadOnlyList<LabResultRow>)g.ToList());

        var (preLabs, postLabs) = SplitLabs(orders, resultsByOrder, surgeryStart);
        var (preVitals, postVitals) = SplitVitals(vitalsT.Result, surgeryStart, surgeryEnd);
        var preAn = preAnT.Result;
        var req = reqT.Result;
        var typeLabel = core.AnesthesiaType is { } t
            ? (_o.AnesthesiaTypes.TryGetValue(t, out var l) ? l : _dash.AnesthesiaTypes.TryGetValue(t, out var l2) ? l2 : $"Type {t}")
            : null;

        var header = BuildHeader(core, req, admT.Result, surgeryStart, surgeryEnd, preAn?.Allergies);
        var comparison = BuildComparison(preLabs, postLabs, preVitals, postVitals);
        // The OR flow (OrFlow.Steps), then what happens after surgery.
        var steps = new List<JourneyStep>
        {
            StepRequestDoctor(req),
            StepAdmissionRequest(req),
            StepProcedure(core, req),
            StepBookingRequest(core),
            StepApproval(core),
            StepAdmitted(admT.Result),
            StepScheduled(core),
            StepOrDoctor(core, teamT.Result, opT.Result),
            StepConfirmed(core),
            StepEvaluation(evalT.Result, preAn, careT.Result),
            StepLabs(OrFlow.Number("or-labs"), "or-labs", OrFlow.Label("or-labs"), preLabs),
            StepArrived(core, checkT.Result, safetyT.Result, consentT.Result, preVitals),
            StepStarted(core, surgeryStart, anesthesiaSpan, typeLabel, techT.Result, intraT.Result),
            StepEnded(core, surgeryStart, surgeryEnd, anesthesiaSpan, nurseT.Result, specT.Result, implantT.Result, postAnT.Result),
            StepPostOpNote(opT.Result, surgeryEnd),
            StepRecovery(16, aldreteT.Result, medsT.Result, airwayT.Result, noteT.Result),
            StepVitals(17, "postop-vitals", "Post-op vitals", postVitals),
            StepLabs(18, "postop-labs", "Post-op labs", postLabs),
        };

        _ = now; // available for future "as of" stamping if callers pin a clock in tests
        return new JourneyDto(header, comparison, steps, now, new JourneySettings(_o.ComparisonLabCodes.ToList()));
    }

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

        return rows;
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

    private static JourneyStep StepRequestDoctor(AdmissionRequestDetailRow? r)
    {
        const string id = "request-doctor";
        if (Tidy(r?.RequestingDoctor) is null) return Missing(id);
        return Done(id, r!.RequestDate, r.RequestingDoctor, r.RequestingDoctor,
            [new JourneySection("Doctors", [F("Requesting doctor", r.RequestingDoctor), F("Admitting doctor", r.AdmittingDoctor), F("Referring doctor", r.ReferringDoctor)])]);
    }

    private static JourneyStep StepAdmissionRequest(AdmissionRequestDetailRow? r)
    {
        const string id = "admission-request";
        if (r is null) return Missing(id);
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
        return Done(id, r.RequestDate, r.RequestingDoctor, Tidy(r.Diagnosis) ?? "Admission requested", [new JourneySection("Admission request", fields)]);
    }

    private static JourneyStep StepProcedure(JourneyCoreRow core, AdmissionRequestDetailRow? r)
    {
        const string id = "procedure";
        var procs = (core.Procedures ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Tidy).OfType<string>().ToList();
        if (procs.Count == 0) return Missing(id);
        return Done(id, core.BookingRequestDate ?? core.BookedOn, core.Surgeon, string.Join("; ", procs),
            [new JourneySection("Procedures", [F("Diagnosis", r?.Diagnosis)], procs.Select(p => Row(("Procedure", p))).ToList())]);
    }

    private static JourneyStep StepBookingRequest(JourneyCoreRow core)
    {
        const string id = "booking-request";
        if (core.BookingNo is not > 0 && core.BookingRequestDate is null) return Missing(id);
        return Done(id, core.BookingRequestDate, core.BookingDoctor, core.BookingNo is > 0 ? $"Request {core.BookingNo}" : "Requested",
        [
            new JourneySection("OT booking request",
            [
                F("Request no.", core.BookingNo?.ToString(CultureInfo.InvariantCulture)), F("Request date", Dt(core.BookingRequestDate)),
                F("Requested by", core.BookingDoctor), F("Planned surgery", Dt(core.PlannedSurgery)),
                F("Priority", core.Priority switch { 1 => "Emergency", 2 => "Elective", null => null, var p => p.ToString() }),
                F("Assistants", core.AssistantDoctors),
            ]),
        ]);
    }

    private static JourneyStep StepApproval(JourneyCoreRow core)
    {
        const string id = "approval";
        var (status, text) = OrFlow.Approval(core.BookingStatus, core.ConfirmedOn);
        if (text is null) return Missing(id);
        var sections = new List<JourneySection>
        {
            new("Approval", [F("Booking request status", text), F("Confirmed", Join(Dt(core.ConfirmedOn), core.ConfirmedByName)), F("Cancel reason", core.CancelReason)]),
        };
        return status switch
        {
            "done" => Done(id, core.ConfirmedOn, core.ConfirmedByName, text, sections),
            "pending" => Pending(id, core.BookingRequestDate, core.BookingDoctor, text, sections),
            _ => Missing(id, "Booking request cancelled", sections),
        };
    }

    private static JourneyStep StepAdmitted(AdmissionDetailRow? a)
    {
        const string id = "admitted";
        if (a is null) return Missing(id);
        var fields = new List<JourneyField>
        {
            F("Admission no.", a.AdmissionNo.ToString(CultureInfo.InvariantCulture)),
            F("Admitted", Dt(a.AdmissionDate)), F("Discharged", Dt(a.DischargeDate)),
            F("Admitting doctor", a.AdmittingDoctor), F("Performing doctor", a.PerformingDoctor),
            F("Room", a.RoomId), F("Bed", a.BedId),
            F("Consent taken", a.ConsentTaken ? "Yes" : "No"), F("From ER", a.FromEr ? "Yes" : "No"), F("ICU", a.InIcu ? "Yes" : "No"),
        };
        return Done(id, a.AdmissionDate, a.AdmittingDoctor, a.RoomId is { } r ? (a.BedId is { } bed ? $"Room {r}, bed {bed}" : $"Room {r}") : "Admitted", [new JourneySection("Admission", fields)]);
    }

    private static JourneyStep StepScheduled(JourneyCoreRow core)
    {
        const string id = "or-scheduled";
        if (core.OperationDate is null) return Missing(id);
        var slot = $"{core.OperationDate:ddd d MMM} {core.TimeStart ?? "—"}–{core.TimeEnd ?? "—"}";
        return Done(id, core.BookedOn ?? core.OperationDate, core.BookedByName, Join(Tidy(core.Theatre), slot),
        [
            new JourneySection("OR schedule",
            [
                F("Theatre", core.Theatre), F("Surgery date", core.OperationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                F("Planned start", core.TimeStart), F("Planned end", core.TimeEnd),
                F("Scheduled", Join(Dt(core.BookedOn), core.BookedByName)),
                F("Rescheduled", Join(Dt(core.RescheduledOn), core.RescheduledByName)), F("Reschedule reason", core.RescheduleReason),
                F("Cancel reason", core.CancelReason),
            ]),
        ]);
    }

    private static JourneyStep StepOrDoctor(JourneyCoreRow core, IReadOnlyList<TeamMemberRow> team, OperativeReportRow? op)
    {
        const string id = "or-doctor";
        var surgeon = Tidy(core.Surgeon) ?? Tidy(op?.Surgeon);
        if (surgeon is null && team.Count == 0) return Missing(id);
        var sections = new List<JourneySection>
        {
            new("OR doctors", [F("Surgeon", surgeon), F("Assistants", op?.Assistant ?? core.AssistantDoctors), F("Anaesthetist", core.Anaesthetist ?? op?.Anaesthetist)]),
        };
        if (team.Count > 0)
        {
            sections.Add(new JourneySection("OR team", [],
                team.Select(t => Row(
                    ("Role", t.MedicalStaffType switch { 1 => "Surgeon", 2 => "Anaesthetist", 3 => "Scrub nurse", 4 => "Circulating nurse", _ => $"Type {t.MedicalStaffType}" }),
                    ("Name", t.Name))).ToList()));
        }
        return Done(id, core.BookedOn, surgeon, surgeon ?? "OR team", sections);
    }

    private static JourneyStep StepConfirmed(JourneyCoreRow core)
    {
        const string id = "or-confirmed";
        var section = new JourneySection("Confirmation", [F("Confirmed", Join(Dt(core.ConfirmedOn), core.ConfirmedByName)), F("Surgery date", core.OperationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))]);
        if (core.ConfirmedOn is not null) return Done(id, core.ConfirmedOn, core.ConfirmedByName, "Confirmed", [section]);
        return core.OperationDate is not null ? Pending(id, core.BookedOn, core.BookedByName, "Not yet confirmed", [section]) : Missing(id);
    }

    private static JourneyStep StepEvaluation(EvaluationRow? ev, PreAnesthesiaRow? pre, AnesthesiaCarePlanRow? care)
    {
        const string id = "anaesthesia-eval";
        var sections = new List<JourneySection>();
        if (ev is not null)
        {
            sections.Add(new JourneySection("Evaluation",
            [
                F("Result", ev.Result ?? (ev.ResultCode is { } c ? $"Code {c}" : null)), F("ASA physical status", ev.Asa),
                F("Anaesthesia consent taken", YesNo(ev.ConsentTaken)), F("High-risk consent taken", YesNo(ev.HighRiskConsentTaken)),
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
        return OrFlow.Evaluation(ev?.ResultCode, sections.Count > 0) switch
        {
            "done" => Done(id, when, who, ev!.Result ?? $"Result code {ev.ResultCode}", sections),
            "pending" => Pending(id, when, who, "Evaluation result not recorded", sections),
            _ => Missing(id),
        };
    }

    private static JourneyStep StepArrived(JourneyCoreRow core, IReadOnlyList<ChecklistRow> check, SafetyChecklistRow? safety,
        IReadOnlyList<ConsentRow> consents, List<(JourneyVitalRow Row, DateTime At)> preVitals)
    {
        const string id = "or-arrived";
        var sections = new List<JourneySection> { new("Arrival", [F("Arrived in OR", Dt(core.ArrivedOn)), F("Theatre", core.Theatre)]) };
        if (check.Count > 0)
        {
            sections.Add(new JourneySection("Pre-op checklist",
                [F("Items", check.Count.ToString(CultureInfo.InvariantCulture)), F("Endorsed", Join(Dt(check[0].EndorsedOn), check[0].EndorsedBy)),
                 F("Received", Join(Dt(check[0].ReceivedOn), check[0].ReceivedBy))],
                check.Select(c => Row(("Item", c.LineItemId.ToString(CultureInfo.InvariantCulture)), ("Yes", c.IsYes is true ? "Yes" : c.IsYes is false ? "No" : null), ("Comments", c.Comments))).ToList()));
        }
        if (safety is not null)
        {
            sections.Add(new JourneySection("WHO surgical safety checklist",
                [F("Doctor verified", Join(Dt(safety.DoctorVerifyOn), safety.DoctorVerifyBy)), F("Anaesthetist verified", Join(Dt(safety.AnaesthetistVerifyOn), safety.AnaesthetistVerifyBy))]));
        }
        if (consents.Count > 0)
            sections.Add(new JourneySection("Consent forms", [], consents.Select(c => Row(("Form", c.ConsentName), ("Signed", Dt(c.SignedOn)), ("By", c.SignedBy))).ToList()));
        if (preVitals.Count > 0) sections.Add(VitalsSection("Pre-op vitals", preVitals));

        if (core.ArrivedOn is not null) return Done(id, core.ArrivedOn, null, Tidy(core.Theatre) ?? "Arrived", sections);
        return sections.Count > 1 ? Missing(id, "Arrival not recorded in HIS", sections) : Missing(id);
    }

    private static JourneyStep StepStarted(JourneyCoreRow core, DateTime? start, (DateTime? Start, DateTime? End) anaesthesia, string? typeLabel,
        AnestheticTechniqueRow? tech, IReadOnlyList<IntraOpReadingRow> intra)
    {
        const string id = "or-started";
        var sections = new List<JourneySection>
        {
            new("Start",
            [
                F("Planned start", core.TimeStart), F("Surgery started", Dt(start)), F("Anaesthesia started", Dt(anaesthesia.Start)),
                F("Anaesthesia type", typeLabel), F("ASA class", core.Asa), F("Anaesthetist", core.Anaesthetist),
            ]),
        };
        if (tech is not null)
            sections.Add(new JourneySection("Anaesthetic technique", [F("Technique", tech.Technique), F("Local anaesthetic", tech.LocalAnaesthetic), F("Narcotic", tech.Narcotic), F("Additive", tech.Additive)]));
        if (intra.Count > 0)
            sections.Add(new JourneySection("Intra-op readings", [], intra.Select(r => Row(("Time", r.Time), ("Type", r.ReadingType), ("Value", r.ReadingValue), ("Unit", r.Unit))).ToList()));

        var late = start is not null && HisTime.At(core.OperationDate!.Value, core.TimeStart) is { } planned && start > planned
            ? $", {(int)(start.Value - planned).TotalMinutes} min after plan" : "";
        if (start is not null) return Done(id, start, core.Surgeon, $"Started {start:HH:mm}{late}", sections);
        if (anaesthesia.Start is not null) return Pending(id, anaesthesia.Start, core.Anaesthetist, "Anaesthesia started", sections);
        return Missing(id);
    }

    private static JourneyStep StepEnded(JourneyCoreRow core, DateTime? start, DateTime? end, (DateTime? Start, DateTime? End) anaesthesia,
        NursingOpReportRow? nursing, IReadOnlyList<SpecimenRow> specimens, IReadOnlyList<ImplantRow> implants, PostOpAnesthNoteRow? post)
    {
        const string id = "or-ended";
        var mins = HisTime.Minutes((start, end));
        var sections = new List<JourneySection>
        {
            new("End",
            [
                F("Planned end", core.TimeEnd), F("Surgery ended", Dt(end)), F("Duration", mins is { } m ? $"{m} min" : null),
                F("Anaesthesia ended", Dt(anaesthesia.End)),
            ]),
        };
        if (nursing is not null)
            sections.Add(new JourneySection("Nursing operative report", [F("Notes", nursing.Notes), F("Scrub nurse", nursing.ScrubNurse), F("Circulating nurse", nursing.CirculatingNurse)]));
        if (specimens.Count > 0)
            sections.Add(new JourneySection("Specimens", [], specimens.Select(sp => Row(("Specimen", sp.Specimen), ("Status", sp.Status.ToString(CultureInfo.InvariantCulture)))).ToList()));
        if (implants.Count > 0)
            sections.Add(new JourneySection("Implants", [], implants.Select(i => Row(("Description", i.Description), ("Lot", i.LotNumber), ("Qty", i.Quantity?.ToString(CultureInfo.InvariantCulture)))).ToList()));
        if (post is not null)
            sections.Add(new JourneySection("Post-op anaesthetist notes", [F("Notes", post.Notes), F("Date", Dt(post.NoteDate)), F("By", post.CreatedBy)]));

        if (end is not null) return Done(id, end, core.Surgeon, mins is { } d ? $"Ended {end:HH:mm}, {d} min" : $"Ended {end:HH:mm}", sections);
        if (start is not null) return Pending(id, start, core.Surgeon, "In surgery", sections);
        return Missing(id);
    }

    private static JourneyStep StepPostOpNote(OperativeReportRow? op, DateTime? surgeryEnd)
    {
        const string id = "postop-note";
        if (op is null)
            return surgeryEnd is not null
                ? new JourneyStep(id, OrFlow.Number(id), OrFlow.Label(id), "pending", null, null, "Pending", null, [])
                : Missing(id);
        return Done(id, op.NoteDate, op.CreatedBy ?? op.Surgeon, "Completed",
        [
            new JourneySection("Operative report",
            [
                F("Pre-op diagnosis", op.PreOpDiagnosis), F("Post-op diagnosis", op.PostOpDiagnosis),
                F("Operation", op.Operation), F("Incision", op.Incision), F("Findings", op.Finding),
                F("Procedure", op.Procedure), F("Post-op instructions", op.PostOpInstruction),
                F("Complications", op.Complications), F("Blood loss", op.BloodLoss), F("Blood transfused", op.BloodTransfused),
                F("Wound class", op.WoundClass), F("Sponge count", op.SpongeCount), F("Needle count", op.NeedleCount),
                F("Scrub nurse", op.ScrubNurse), F("Circulating nurse", op.CirculatingNurse),
            ]),
        ]);
    }

    // ── Labs, vitals and recovery (also used after surgery) ────────────────────────────────────────────────────────

    private static JourneyStep StepLabs(int n, string id, string title, List<LabBundle> bundles)
    {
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

    private static JourneySection VitalsSection(string title, List<(JourneyVitalRow Row, DateTime At)> vitals) =>
        new(title, [], vitals.Select(v => Row(
            ("When", Dt(v.At)), ("Nurse", v.Row.Nurse),
            ("BP", v.Row.Systolic is { } s && v.Row.Diastolic is { } d ? $"{s}/{d}" : null),
            ("Pulse", v.Row.Pulse?.ToString()), ("Temp", v.Row.Temperature?.ToString("0.0")),
            ("Resp", v.Row.Respiration?.ToString()), ("SpO₂", v.Row.Spo2?.ToString()),
            ("Weight", v.Row.WeightKg?.ToString("0.#")), ("Height", v.Row.HeightCm?.ToString("0.#")),
            ("BMI", v.Row.Bmi?.ToString("0.0")), ("Pain", v.Row.PainScore?.ToString()),
            ("Blood sugar", v.Row.BloodSugar?.ToString("0.#")), ("HEWS", v.Row.Hews?.ToString()))).ToList());

    private static JourneyStep StepVitals(int n, string id, string title, List<(JourneyVitalRow Row, DateTime At)> vitals)
    {
        if (vitals.Count == 0) return new JourneyStep(id, n, title, "missing", null, null, null, "Not recorded in HIS", []);
        var last = vitals[^1];
        return new JourneyStep(id, n, title, "done", last.At, Tidy(last.Row.Nurse), $"{vitals.Count} reading(s)", null, [VitalsSection("Readings", vitals)]);
    }

    private static JourneyStep StepRecovery(int n, AldreteRow? aldrete, IReadOnlyList<RecoveryMedRow> meds, RecoveryAirwayRow? airway, RecoveryNoteRow? note)
    {
        const string id = "recovery", title = "Recovery (PACU)";
        if (aldrete is null && meds.Count == 0 && airway is null && note is null) return new JourneyStep(id, n, title, "missing", null, null, null, "Not recorded in HIS", []);
        var sections = new List<JourneySection>();
        if (aldrete is not null) sections.Add(new JourneySection("Aldrete score", [F("Score", aldrete.Score?.ToString()), F("When", Dt(aldrete.ScoreDate)), F("Nurse", aldrete.Nurse)]));
        if (airway is not null) sections.Add(new JourneySection("Airway and oxygen", [F("Airway", airway.Airway), F("Oxygen", airway.Oxygen)]));
        if (meds.Count > 0) sections.Add(new JourneySection("Medications", [], meds.Select(m => Row(("Drug", m.Medication), ("Dose", m.Dosage), ("Route", m.Route), ("Time", Dt(m.GivenAt)))).ToList()));
        if (note is not null) sections.Add(new JourneySection("Recovery note", [F("Note", note.Note), F("When", Dt(note.NoteDate)), F("Transferred to", note.TransferredTo), F("Nurse", note.Nurse)]));
        return new JourneyStep(id, n, title, "done", aldrete?.ScoreDate ?? note?.NoteDate ?? meds.FirstOrDefault()?.GivenAt,
            Tidy(aldrete?.Nurse ?? note?.Nurse), aldrete?.Score is { } sc ? $"Aldrete {sc}" : "PACU", null, sections);
    }

    // ── Step helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private static JourneyStep Missing(string id, string message = "Not recorded in HIS", IReadOnlyList<JourneySection>? sections = null) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "missing", null, null, null, message, sections ?? []);

    private static JourneyStep Done(string id, DateTime? when, string? who, string? what, IReadOnlyList<JourneySection> sections) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "done", when, Tidy(who), Tidy(what), null, sections);

    private static JourneyStep Pending(string id, DateTime? when, string? who, string? what, IReadOnlyList<JourneySection> sections) =>
        new(id, OrFlow.Number(id), OrFlow.Label(id), "pending", when, Tidy(who), Tidy(what), null, sections);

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
