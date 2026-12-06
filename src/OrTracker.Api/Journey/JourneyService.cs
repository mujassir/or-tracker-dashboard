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
        var consentT = q.ConsentsAsync(core.PatientType, core.PatientId, core.AdmissionNo, ct);
        var preAnT = q.PreAnesthesiaAsync(core.ReservationId, ct);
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
        await Task.WhenAll(reqT, admT, labsT, vitalsT, checkT, safetyT, consentT, preAnT, careT, techT, intraT, postAnT,
            opT, nurseT, specT, implantT, teamT, aldreteT, medsT, airwayT, noteT);

        var orders = labsT.Result;
        var results = await q.LabResultsAsync(orders.Select(o => o.OrderNo).ToList(), ct);
        var resultsByOrder = results.GroupBy(r => r.OrderNo).ToDictionary(g => g.Key, g => (IReadOnlyList<LabResultRow>)g.ToList());

        var (preLabs, postLabs) = SplitLabs(orders, resultsByOrder, surgeryStart);
        var (preVitals, postVitals) = SplitVitals(vitalsT.Result, surgeryStart, surgeryEnd);
        var preAn = preAnT.Result;

        var header = BuildHeader(core, reqT.Result, admT.Result, surgeryStart, surgeryEnd, preAn?.Allergies);
        var comparison = BuildComparison(preLabs, postLabs, preVitals, postVitals);
        var steps = new List<JourneyStep>
        {
            StepAdmissionRequest(reqT.Result),
            StepAdmission(admT.Result),
            StepLabs(3, "preop-labs", "Pre-op labs", preLabs),
            StepVitals(4, "preop-vitals", "Pre-op vitals", preVitals),
            StepReadiness(checkT.Result, safetyT.Result, consentT.Result),
            StepBooking(core),
            StepAnaesthesia(core, anesthesiaSpan, preAn, careT.Result, techT.Result, intraT.Result, postAnT.Result),
            StepSurgery(core, surgeryStart, surgeryEnd, opT.Result, nurseT.Result, specT.Result, implantT.Result, teamT.Result),
            StepRecovery(aldreteT.Result, medsT.Result, airwayT.Result, noteT.Result),
            StepVitals(10, "postop-vitals", "Post-op vitals", postVitals),
            StepLabs(11, "postop-labs", "Post-op labs", postLabs),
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

    private static JourneyStep StepAdmissionRequest(AdmissionRequestDetailRow? r)
    {
        if (r is null) return Missing(1, "admission-request", "Admission request");
        var fields = new List<JourneyField>
        {
            F("Requested", Dt(r.RequestDate)), F("Expected admission", Dt(r.ExpectedAdmission)),
            F("Requesting doctor", r.RequestingDoctor), F("Admitting doctor", r.AdmittingDoctor), F("Referring doctor", r.ReferringDoctor),
            F("Diagnosis", r.Diagnosis), F("Plan of care", r.PlanOfCare), F("Main line of treatment", r.MainLineOfTreatment),
            F("Pre-op orders", r.PreOpOrders), F("Risk factors", r.RiskFactors),
            F("Past medical history", r.PastMedicalHistory), F("Past surgical history", r.PastSurgicalHistory),
            F("Estimated cost", r.EstimatedCost?.ToString("0.##", CultureInfo.InvariantCulture)),
            F("Type of admission", r.TypeOfAdmission), F("Emergency", r.Emergency ? "Yes" : "No"),
        };
        return Recorded(1, "admission-request", "Admission request", r.RequestDate, r.RequestingDoctor,
            Tidy(r.Diagnosis) ?? "Admission requested", [new JourneySection("Admission request", fields)]);
    }

    private static JourneyStep StepAdmission(AdmissionDetailRow? a)
    {
        if (a is null) return Missing(2, "admission", "Admission");
        var fields = new List<JourneyField>
        {
            F("Admitted", Dt(a.AdmissionDate)), F("Discharged", Dt(a.DischargeDate)),
            F("Admitting doctor", a.AdmittingDoctor), F("Performing doctor", a.PerformingDoctor),
            F("Room", a.RoomId?.ToString()), F("Bed", a.BedId?.ToString()),
            F("Consent taken", a.ConsentTaken ? "Yes" : "No"), F("From ER", a.FromEr ? "Yes" : "No"), F("ICU", a.InIcu ? "Yes" : "No"),
        };
        return Recorded(2, "admission", "Admission", a.AdmissionDate, a.AdmittingDoctor,
            a.RoomId is { } r ? $"Room {r}, bed {a.BedId}" : "Admitted", [new JourneySection("Admission", fields)]);
    }

    private static JourneyStep StepLabs(int n, string id, string title, List<LabBundle> bundles)
    {
        if (bundles.Count == 0) return Missing(n, id, title);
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
            var rows = b.Results.Select(r => new Dictionary<string, string?>
            {
                ["Test"] = r.TestName ?? r.TestCode,
                ["Value"] = r.Value ?? r.TextResult,
                ["Unit"] = ExtractUnit(r.Range),
                ["Reference"] = r.Range,
                ["Flag"] = string.IsNullOrWhiteSpace(r.CriticalFlag) ? r.Flag : $"critical {r.CriticalFlag}",
                ["Collected"] = Join(Dt(r.CollectedOn), r.CollectedBy),
                ["Received"] = Join(Dt(r.ReceivedOn), r.ReceivedBy),
                ["Resulted"] = Join(Dt(r.ResultedOn), r.ResultedBy),
            } as IReadOnlyDictionary<string, string?>).ToList();
            sections.Add(new JourneySection($"Order {b.Order.OrderNo}", fields, rows));
        }
        return Recorded(n, id, title, when, who, $"{bundles.Sum(b => b.Results.Count)} test(s) across {bundles.Count} order(s)", sections);
    }

    private static JourneyStep StepVitals(int n, string id, string title, List<(JourneyVitalRow Row, DateTime At)> vitals)
    {
        if (vitals.Count == 0) return Missing(n, id, title);
        var rows = vitals.Select(v => new Dictionary<string, string?>
        {
            ["When"] = Dt(v.At), ["Nurse"] = v.Row.Nurse,
            ["BP"] = v.Row.Systolic is { } s && v.Row.Diastolic is { } d ? $"{s}/{d}" : null,
            ["Pulse"] = v.Row.Pulse?.ToString(), ["Temp"] = v.Row.Temperature?.ToString("0.0"),
            ["Resp"] = v.Row.Respiration?.ToString(), ["SpO₂"] = v.Row.Spo2?.ToString(),
            ["Weight"] = v.Row.WeightKg?.ToString("0.#"), ["Height"] = v.Row.HeightCm?.ToString("0.#"),
            ["BMI"] = v.Row.Bmi?.ToString("0.0"), ["Pain"] = v.Row.PainScore?.ToString(),
            ["Blood sugar"] = v.Row.BloodSugar?.ToString("0.#"), ["HEWS"] = v.Row.Hews?.ToString(),
        } as IReadOnlyDictionary<string, string?>).ToList();
        var last = vitals[^1];
        return Recorded(n, id, title, last.At, last.Row.Nurse, $"{vitals.Count} reading(s)", [new JourneySection("Readings", [], rows)]);
    }

    private static JourneyStep StepReadiness(IReadOnlyList<ChecklistRow> check, SafetyChecklistRow? safety, IReadOnlyList<ConsentRow> consents)
    {
        if (check.Count == 0 && safety is null && consents.Count == 0) return Missing(5, "readiness", "Pre-op readiness");
        var sections = new List<JourneySection>();
        DateTime? when = check.Select(c => c.EndorsedOn).FirstOrDefault(t => t is not null)
            ?? safety?.DoctorVerifyOn ?? consents.Select(c => c.SignedOn).FirstOrDefault();
        string? who = Tidy(check.Select(c => c.EndorsedBy).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)))
            ?? Tidy(safety?.DoctorVerifyBy) ?? Tidy(consents.Select(c => c.SignedBy).FirstOrDefault());
        if (check.Count > 0)
        {
            sections.Add(new JourneySection("Pre-op checklist",
                [F("Items", check.Count.ToString()), F("Endorsed by", check[0].EndorsedBy), F("Endorsed on", Dt(check[0].EndorsedOn)),
                 F("Received by", check[0].ReceivedBy), F("Received on", Dt(check[0].ReceivedOn))],
                check.Select(c => new Dictionary<string, string?>
                {
                    ["Item"] = c.LineItemId.ToString(), ["Yes"] = c.IsYes is true ? "Yes" : c.IsYes is false ? "No" : null, ["Comments"] = c.Comments,
                } as IReadOnlyDictionary<string, string?>).ToList()));
        }
        if (safety is not null)
        {
            sections.Add(new JourneySection("WHO surgical safety checklist",
            [
                F("Doctor verified", Join(Dt(safety.DoctorVerifyOn), safety.DoctorVerifyBy)),
                F("Anaesthetist verified", Join(Dt(safety.AnaesthetistVerifyOn), safety.AnaesthetistVerifyBy)),
            ]));
        }
        if (consents.Count > 0)
        {
            sections.Add(new JourneySection("Consent forms", [],
                consents.Select(c => new Dictionary<string, string?> { ["Form"] = c.ConsentName, ["Signed"] = Dt(c.SignedOn), ["By"] = c.SignedBy }
                    as IReadOnlyDictionary<string, string?>).ToList()));
        }
        return Recorded(5, "readiness", "Pre-op readiness", when, who, "Checklist / consent", sections);
    }

    private static JourneyStep StepBooking(JourneyCoreRow core)
    {
        if (core.BookingNo is not > 0 && core.BookedOn is null && core.ConfirmedOn is null && core.OperationDate is null)
            return Missing(6, "booking", "OR booking");
        var fields = new List<JourneyField>
        {
            F("Request date", Dt(core.BookingRequestDate)), F("Planned date", Dt(core.PlannedSurgery ?? core.OperationDate)),
            F("Priority", core.Priority?.ToString()), F("Assistants", core.AssistantDoctors),
            F("Booked", Join(Dt(core.BookedOn), core.BookedByName)),
            F("Confirmed", Join(Dt(core.ConfirmedOn), core.ConfirmedByName)),
            F("Rescheduled", Join(Dt(core.RescheduledOn), core.RescheduledByName)),
            F("Arrived", Dt(core.ArrivedOn)),
            F("Reschedule reason", core.RescheduleReason), F("Cancel reason", core.CancelReason),
            F("Theatre", core.Theatre), F("Planned start", core.TimeStart), F("Planned end", core.TimeEnd),
        };
        return Recorded(6, "booking", "OR booking", core.ConfirmedOn ?? core.BookedOn ?? core.BookingRequestDate,
            core.ConfirmedByName ?? core.BookedByName, Tidy(core.Theatre) ?? "OR booking", [new JourneySection("OR booking", fields)]);
    }

    private JourneyStep StepAnaesthesia(JourneyCoreRow core, (DateTime? Start, DateTime? End) span,
        PreAnesthesiaRow? pre, AnesthesiaCarePlanRow? care, AnestheticTechniqueRow? tech,
        IReadOnlyList<IntraOpReadingRow> intra, PostOpAnesthNoteRow? post)
    {
        var typeLabel = core.AnesthesiaType is { } t
            ? (_o.AnesthesiaTypes.TryGetValue(t, out var l) ? l : _dash.AnesthesiaTypes.TryGetValue(t, out var l2) ? l2 : $"Type {t}")
            : null;
        if (span.Start is null && pre is null && care is null && tech is null && intra.Count == 0 && post is null && typeLabel is null)
            return Missing(7, "anaesthesia", "Anaesthesia");
        var sections = new List<JourneySection>
        {
            new("Timing and type",
            [
                F("Start", Dt(span.Start)), F("End", Dt(span.End)), F("Anaesthetist", core.Anaesthetist),
                F("Type", typeLabel), F("ASA class", core.Asa),
            ]),
        };
        if (pre is not null)
        {
            sections.Add(new JourneySection("Pre-anaesthesia assessment",
            [
                F("Allergies", pre.Allergies), F("Current medication", pre.CurrentMedication),
                F("Previous anaesthesia", pre.PreviousAnesthesia), F("Airway", pre.Airway),
                F("Lab results", pre.LabResults), F("ECG", pre.Ecg), F("CXR", pre.Cxr), F("Echo", pre.Echo),
                F("Notes (II)", pre.Part2Notes), F("Notes (III)", pre.Part3Notes),
            ]));
        }
        if (care is not null) sections.Add(new JourneySection("Care plan", [F("Date", Dt(care.PlanDate)), F("Plan", care.Plan), F("By", care.CreatedBy)]));
        if (tech is not null) sections.Add(new JourneySection("Technique", [F("Technique", tech.Technique), F("Local anaesthetic", tech.LocalAnaesthetic), F("Narcotic", tech.Narcotic), F("Additive", tech.Additive)]));
        if (intra.Count > 0)
        {
            sections.Add(new JourneySection("Intra-op readings", [],
                intra.Select(r => new Dictionary<string, string?> { ["Time"] = r.Time, ["Type"] = r.ReadingType, ["Value"] = r.ReadingValue, ["Unit"] = r.Unit }
                    as IReadOnlyDictionary<string, string?>).ToList()));
        }
        if (post is not null) sections.Add(new JourneySection("Post-op anaesthetist notes", [F("Notes", post.Notes), F("Date", Dt(post.NoteDate)), F("By", post.CreatedBy)]));
        return Recorded(7, "anaesthesia", "Anaesthesia", span.Start, core.Anaesthetist,
            typeLabel is null ? "Anaesthesia" : $"{typeLabel}, ASA {core.Asa ?? "—"}", sections);
    }

    private static JourneyStep StepSurgery(JourneyCoreRow core, DateTime? start, DateTime? end,
        OperativeReportRow? op, NursingOpReportRow? nursing, IReadOnlyList<SpecimenRow> specimens,
        IReadOnlyList<ImplantRow> implants, IReadOnlyList<TeamMemberRow> team)
    {
        if (start is null && op is null && nursing is null && specimens.Count == 0 && implants.Count == 0)
            return Missing(8, "surgery", "Surgery");
        var mins = HisTime.Minutes((start, end));
        var sections = new List<JourneySection>
        {
            new("Timing and team",
            [
                F("Planned", $"{core.TimeStart ?? "—"} – {core.TimeEnd ?? "—"}"),
                F("Actual start", Dt(start)), F("Actual end", Dt(end)), F("Duration", mins is { } m ? $"{m} min" : null),
                F("Surgeon", op?.Surgeon ?? core.Surgeon), F("Assistants", op?.Assistant),
                F("Anaesthetist", op?.Anaesthetist ?? core.Anaesthetist),
                F("Scrub nurse", op?.ScrubNurse ?? nursing?.ScrubNurse),
                F("Circulating nurse", op?.CirculatingNurse ?? nursing?.CirculatingNurse),
            ]),
        };
        if (team.Count > 0)
        {
            sections.Add(new JourneySection("OR team", [],
                team.Select(t => new Dictionary<string, string?>
                {
                    ["Role"] = t.MedicalStaffType switch { 1 => "Surgeon", 2 => "Anaesthetist", 3 => "Scrub nurse", 4 => "Circulating nurse", _ => $"Type {t.MedicalStaffType}" },
                    ["Name"] = t.Name,
                } as IReadOnlyDictionary<string, string?>).ToList()));
        }
        if (op is not null)
        {
            sections.Add(new JourneySection("Operative report",
            [
                F("Pre-op diagnosis", op.PreOpDiagnosis), F("Post-op diagnosis", op.PostOpDiagnosis),
                F("Operation", op.Operation), F("Incision", op.Incision), F("Findings", op.Finding),
                F("Procedure", op.Procedure), F("Post-op instructions", op.PostOpInstruction),
                F("Complications", op.Complications), F("Blood loss", op.BloodLoss), F("Blood transfused", op.BloodTransfused),
                F("Wound class", op.WoundClass), F("Sponge count", op.SpongeCount), F("Needle count", op.NeedleCount),
            ]));
        }
        if (nursing is not null) sections.Add(new JourneySection("Nursing operative report", [F("Notes", nursing.Notes)]));
        if (specimens.Count > 0)
        {
            sections.Add(new JourneySection("Specimens", [],
                specimens.Select(s => new Dictionary<string, string?> { ["Specimen"] = s.Specimen, ["Status"] = s.Status.ToString() }
                    as IReadOnlyDictionary<string, string?>).ToList()));
        }
        if (implants.Count > 0)
        {
            sections.Add(new JourneySection("Implants", [],
                implants.Select(i => new Dictionary<string, string?> { ["Description"] = i.Description, ["Lot"] = i.LotNumber, ["Qty"] = i.Quantity?.ToString() }
                    as IReadOnlyDictionary<string, string?>).ToList()));
        }
        return Recorded(8, "surgery", "Surgery", start, op?.Surgeon ?? core.Surgeon, Lines(core.Procedures) ?? op?.Operation ?? "Surgery", sections);
    }

    private static JourneyStep StepRecovery(AldreteRow? aldrete, IReadOnlyList<RecoveryMedRow> meds, RecoveryAirwayRow? airway, RecoveryNoteRow? note)
    {
        if (aldrete is null && meds.Count == 0 && airway is null && note is null) return Missing(9, "recovery", "Recovery (PACU)");
        var sections = new List<JourneySection>();
        if (aldrete is not null) sections.Add(new JourneySection("Aldrete score", [F("Score", aldrete.Score?.ToString()), F("When", Dt(aldrete.ScoreDate)), F("Nurse", aldrete.Nurse)]));
        if (airway is not null) sections.Add(new JourneySection("Airway and oxygen", [F("Airway", airway.Airway), F("Oxygen", airway.Oxygen)]));
        if (meds.Count > 0)
        {
            sections.Add(new JourneySection("Medications", [],
                meds.Select(m => new Dictionary<string, string?> { ["Drug"] = m.Medication, ["Dose"] = m.Dosage, ["Route"] = m.Route, ["Time"] = Dt(m.GivenAt) }
                    as IReadOnlyDictionary<string, string?>).ToList()));
        }
        if (note is not null) sections.Add(new JourneySection("Recovery note", [F("Note", note.Note), F("When", Dt(note.NoteDate)), F("Transferred to", note.TransferredTo), F("Nurse", note.Nurse)]));
        return Recorded(9, "recovery", "Recovery (PACU)", aldrete?.ScoreDate ?? note?.NoteDate ?? meds.FirstOrDefault()?.GivenAt,
            aldrete?.Nurse ?? note?.Nurse, aldrete?.Score is { } s ? $"Aldrete {s}" : "PACU", sections);
    }

    private static JourneyStep Missing(int n, string id, string title) =>
        new(id, n, title, "missing", null, null, null, "Not recorded in HIS", []);

    private static JourneyStep Recorded(int n, string id, string title, DateTime? when, string? who, string? what, IReadOnlyList<JourneySection> sections) =>
        new(id, n, title, "recorded", when, Tidy(who), Tidy(what), null, sections);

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
