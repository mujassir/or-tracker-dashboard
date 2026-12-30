using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.Caching;
using OrTracker.Api.His;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Er;

/// <summary>Where the OR journey of a patient who went, or is to go, to surgery opens: the surgeon's page of the reservation.</summary>
public sealed record OrJourneyLink(int ReservationId, int DoctorId, string? Doctor);

public sealed record ErPatient(int AssessmentNo, string Mrn, string? Name, int? AgeYears, string? Sex, string? Complaint, string? ErBed, int? Level,
    int DoctorId, string? Doctor, DateTime ArrivedOn, int StayMinutes, string Outcome, bool Admitted, string? Clinic, string? AdmittingDoctor, string? Company,
    ErWait? Wait, IReadOnlyList<ErStep> Steps, OrJourneyLink? OrJourney, ErSurgery? Surgery = null);

/// <summary>The surgery tied to the visit: what, where and when it is planned.</summary>
public sealed record ErSurgery(string? What, string? Surgeon);

/// <summary>The patients no doctor has seen yet: the whole department's, as a count, on every ER doctor's board.</summary>
public sealed record ErUnseen(int Count, int OverTarget, int? LongestMinutes);

public sealed record ErTargets(IReadOnlyDictionary<string, int> DoctorMinutes, int TriageMinutes, int ResultsMinutes, int ConsultMinutes, int BoardingMinutes);

public sealed record ErBoard(DateTime ReadAt, int RefreshSeconds, int MaxHours, ErTargets Targets, ErUnseen Unseen, IReadOnlyList<ErPatient> Patients);

public sealed record ErConsult(string? Doctor, string? Clinic, DateTime AskedOn, DateTime? AnsweredOn, bool Pending, int? Minutes);
public sealed record ErJourney(DateTime ReadAt, ErPatient Patient, IReadOnlyList<ErConsult> Consults);

/// <summary>The visits that arrived in a period, one doctor's or the department's (then with the doctors on them), finished ones too. The counts are of all of them (of the level picked); Patients is one page of the step picked, latest arrival first.</summary>
public sealed record ErPeriodCounts(int Arrived, int InEr, int Seen, int Admitted, int Ward, int Or, int Home, int Unseen, int Surgery = 0);
public sealed record ErPeriodPatients(string From, string To, DateTime ReadAt, ErPeriodCounts Counts, int Page, int PageSize, int Total, IReadOnlyList<ErPatient> Patients, IReadOnlyList<ErDoctorNameRow>? Doctors = null);

/// <summary>The ER board (who is in the ER now) and the journey of one visit. As of now; HIS is only read.</summary>
public sealed class ErService(IErQueries his, IOptions<ErOptions> options, IOptions<PlanningOptions> planning, IMemoryCache cache, ILogger<ErService>? log = null)
{
    private readonly ErOptions _o = options.Value;

    private sealed record Department(DateTime ReadAt, IReadOnlyList<ErFlow> Visits, ILookup<int, int> Assigned);

    /// <summary>
    /// With a doctor: their own patients (HIS's rule, blocked patients left out). Without: the department. HIS is read once a
    /// minute for everyone; a board opened after a quiet time waits for a new reading, as an old one would mislead.
    /// </summary>
    public async Task<ErBoard> BoardAsync(int? doctorId, bool orPages, CancellationToken ct)
    {
        var fresh = TimeSpan.FromSeconds(Math.Clamp(_o.RefreshSeconds, 15, 600));
        var d = await cache.KeptWhileRenewedAsync("er-board", fresh, fresh * 2, () => ReadAsync(new ErScope(OpenSince: DateTime.Now.AddHours(-_o.BoardMaxHours)), CancellationToken.None), ct);
        var open = d.Visits.Where(v => v.Open).ToList();
        var unseen = open.Where(v => v.SeenOn is null && !v.Admitted).Select(v => v.Wait()!).ToList();
        IEnumerable<ErFlow> mine = open;
        if (doctorId is { } id)
        {
            var blocked = (await his.BlockedPatientsAsync(id, ct)).ToHashSet();
            mine = open.Where(v => v.IsOf(id, d.Assigned[v.Row.AssessmentNo]) && !blocked.Contains(v.Row.PatientId));
        }
        return new(d.ReadAt, (int)fresh.TotalSeconds, _o.BoardMaxHours, new(_o.DoctorMinutes, _o.TriageMinutes, _o.ResultsMinutes, _o.ConsultMinutes, _o.BoardingMinutes),
            new(unseen.Count, unseen.Count(w => w.Tone == "red"), unseen.Count > 0 ? unseen.Max(w => w.Minutes) : null),
            // Past target first, then the sickest, then the longest here.
            mine.Select(v => Patient(v, d.ReadAt, doctorId, orPages))
                .OrderBy(p => p.Wait?.Tone switch { "red" => 0, "amber" => 1, _ => 2 }).ThenBy(p => p.Level ?? 9).ThenBy(p => p.ArrivedOn).ToList());
    }

    public const int PageSize = 25;
    /// <summary>A doctor's period is read again at most this often: the live board says what happens now.</summary>
    private static readonly TimeSpan PeriodKeptFor = TimeSpan.FromMinutes(2);

    /// <summary>The department's period is many more visits: kept longer.</summary>
    private static readonly TimeSpan DepartmentKeptFor = TimeSpan.FromMinutes(10);

    /// <summary>The steps a period can be narrowed to.</summary>
    private static readonly Dictionary<string, Func<ErFlow, bool>> PeriodSteps = new()
    {
        ["arrived"] = _ => true, ["seen"] = v => v.SeenOn is not null, ["admitted"] = v => v.Admitted, ["ward"] = v => v.Outcome == "ward", ["or"] = v => v.Row.ReservationId is not null,
        ["home"] = v => v.Outcome == "discharged", ["unseen"] = v => v.Outcome == "unseen",
    };

    /// <summary>The doctor's own patients (as on the board) who arrived in the period, wherever they are now.</summary>
    public async Task<ErPeriodPatients> PatientsAsync(int doctorId, DateOnly from, DateOnly to, string step, int? level, int page, bool orPages, CancellationToken ct)
    {
        var picked = Step(step);
        var scope = Arrivals(from, to) with { DoctorId = doctorId };
        var d = await cache.KeptAsync($"er-patients|{doctorId}|{from:yyyyMMdd}|{to:yyyyMMdd}", PeriodKeptFor, () => ReadAsync(scope, CancellationToken.None), ct);
        var blocked = (await his.BlockedPatientsAsync(doctorId, ct)).ToHashSet();
        var all = d.Visits.Where(v => ArrivedIn(v, from, to) && (level is null || v.Level == level)
            && v.IsOf(doctorId, d.Assigned[v.Row.AssessmentNo]) && !blocked.Contains(v.Row.PatientId)).ToList();
        var (list, at) = PageOf(all, picked, page);
        return Period(from, to, d.ReadAt, all, at, list.Count, OnPage(list, at).Select(v => Patient(v, d.ReadAt, doctorId, orPages)).ToList());
    }

    /// <summary>
    /// Everyone who arrived in the period, for admins; with a doctor, the visits they are the doctor on, as ER Summary counts them. Months of a whole
    /// department are read without names and tests (HIS looks each name up on its own), and in full for the patients of the page shown only.
    /// </summary>
    public async Task<ErPeriodPatients> DepartmentPatientsAsync(DateOnly from, DateOnly to, string step, int? level, int? visitDoctorId, int page, bool orPages, CancellationToken ct)
    {
        var picked = Step(step);
        var key = $"{from:yyyyMMdd}|{to:yyyyMMdd}";
        var d = await cache.KeptAsync($"er-department|{key}", DepartmentKeptFor, () => ReadBareAsync(Arrivals(from, to)), ct);
        var arrived = d.Visits.Where(v => ArrivedIn(v, from, to)).ToList();
        var doctors = await cache.KeptAsync($"er-department-doctors|{key}", DepartmentKeptFor,
            () => his.DoctorNamesAsync(arrived.Select(v => v.Row.DoctorId).Distinct().ToList(), CancellationToken.None), ct);
        var all = arrived.Where(v => (level is null || v.Level == level) && (visitDoctorId is null || v.Row.DoctorId == visitDoctorId)).ToList();
        var (list, at) = PageOf(all, picked, page);
        var ids = OnPage(list, at).Select(v => v.Row.AssessmentNo).ToList();
        var full = ids.Count == 0 ? null
            : await cache.KeptAsync($"er-visits|{string.Join(',', ids)}", PeriodKeptFor, () => ReadAsync(new ErScope(AssessmentNos: ids), CancellationToken.None), ct);
        var byNo = full?.Visits.ToDictionary(v => v.Row.AssessmentNo) ?? [];
        return Period(from, to, d.ReadAt, all, at, list.Count, ids.Where(byNo.ContainsKey).Select(id => Patient(byNo[id], full!.ReadAt, null, orPages)).ToList()) with { Doctors = doctors };
    }

    private static Func<ErFlow, bool> Step(string step) =>
        PeriodSteps.TryGetValue(step, out var f) ? f : throw AppError.Invalid($"'step' is one of {string.Join(", ", PeriodSteps.Keys)}.");

    /// <summary>Entered up to 12 hours after the arrival: read a day more, and keep those who arrived in the period (ArrivedIn).</summary>
    private static ErScope Arrivals(DateOnly from, DateOnly to) => new(From: from.ToDateTime(TimeOnly.MinValue), ToExclusive: to.AddDays(2).ToDateTime(TimeOnly.MinValue));
    private static bool ArrivedIn(ErFlow v, DateOnly from, DateOnly to) => DateOnly.FromDateTime(v.ArrivedOn) is var day && day >= from && day <= to;

    private static (IReadOnlyList<ErFlow> List, int Page) PageOf(IEnumerable<ErFlow> all, Func<ErFlow, bool> picked, int page)
    {
        var list = all.Where(picked).OrderByDescending(v => v.ArrivedOn).ThenByDescending(v => v.Row.AssessmentNo).ToList();
        return (list, Math.Clamp(page, 1, Math.Max(1, (list.Count + PageSize - 1) / PageSize)));
    }
    private static IEnumerable<ErFlow> OnPage(IReadOnlyList<ErFlow> list, int page) => list.Skip((page - 1) * PageSize).Take(PageSize);

    private ErPeriodPatients Period(DateOnly from, DateOnly to, DateTime readAt, IReadOnlyList<ErFlow> all, int page, int total, IReadOnlyList<ErPatient> patients)
    {
        int Count(Func<ErFlow, bool> f) => all.Count(f);
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        return new(from.ToString("yyyy-MM-dd", ci), to.ToString("yyyy-MM-dd", ci), readAt,
            // A visit HIS never closed is not on the board, so it is not counted as in the ER either.
            new(all.Count, Count(v => v.Open && v.Row.CreatedOn >= readAt.AddHours(-_o.BoardMaxHours)), Count(PeriodSteps["seen"]), Count(v => v.Admitted),
                Count(v => v.Outcome == "ward"), Count(v => v.Outcome == "or"), Count(PeriodSteps["home"]), Count(PeriodSteps["unseen"]), Count(PeriodSteps["or"])),
            page, PageSize, total, patients);
    }

    public async Task<ErJourney> JourneyAsync(int assessmentNo, int? doctorId, bool orPages, CancellationToken ct)
    {
        var d = await ReadAsync(new ErScope(AssessmentNo: assessmentNo), ct);
        var v = d.Visits.SingleOrDefault() ?? throw AppError.NotFound("No such ER visit in HIS.");
        if (doctorId is { } id && (!v.IsOf(id, d.Assigned[assessmentNo]) || (await his.BlockedPatientsAsync(id, ct)).Contains(v.Row.PatientId)))
            throw AppError.Forbidden("This patient is not one of yours in HIS.");
        return new(d.ReadAt, Patient(v, d.ReadAt, doctorId, orPages),
            v.Consults.Select(c => new ErConsult(c.Doctor, c.Clinic, c.AskedOn, c.AnsweredOn, c.Status == 1 && c.AnsweredOn is null, ErFlow.Minutes(c.AskedOn, c.AnsweredOn))).ToList());
    }

    /// <summary>The visits' times and outcomes alone: no names, tests, consults or assigned doctors. Shared by everyone who asks.</summary>
    private async Task<Department> ReadBareAsync(ErScope scope)
    {
        var rows = await his.VisitsAsync(scope, names: false, CancellationToken.None);
        var now = ErFlow.Clock();
        var visits = rows.Select(v => ErFlow.Read(v, [], null, _o, planning.Value, now)).ToList();
        ErLinks.Log(log, $"entered {scope.From:yyyy-MM-dd} to {scope.ToExclusive?.AddDays(-1):yyyy-MM-dd}", visits);
        return new(now, visits, Array.Empty<int>().ToLookup(x => x));
    }

    private async Task<Department> ReadAsync(ErScope scope, CancellationToken ct)
    {
        var visits = his.VisitsAsync(scope, names: true, ct);
        var consults = his.ConsultsAsync(scope, ct);
        var tests = his.TestsAsync(scope, ct);
        var assigned = his.AssignedAsync(scope, ct);
        await Task.WhenAll(visits, consults, tests, assigned);
        var now = ErFlow.Clock();
        var byVisit = consults.Result.ToLookup(c => c.AssessmentNo);
        var testsOf = tests.Result.ToDictionary(t => t.AssessmentNo);
        return new(now, visits.Result.Select(v => ErFlow.Read(v, byVisit[v.AssessmentNo].ToList(), testsOf.GetValueOrDefault(v.AssessmentNo), _o, planning.Value, now)).ToList(),
            assigned.Result.ToLookup(a => a.AssessmentNo, a => a.DoctorId));
    }

    private static ErPatient Patient(ErFlow v, DateTime now, int? doctorId, bool orPages)
    {
        var r = v.Row;
        // The OR journey opens for whoever may see it there: an admin, or the surgeon.
        var link = orPages && r.ReservationId is { } res && r.SurgeonId is { } surgeon && (doctorId is null || doctorId == surgeon) ? new OrJourneyLink(res, surgeon, r.Surgeon) : null;
        return new(r.AssessmentNo, r.PatientId.ToString(System.Globalization.CultureInfo.InvariantCulture), r.PatientName, Age(r.DateOfBirth, now), r.Gender switch { 1 => "M", 2 => "F", _ => null },
            r.Complaint, r.ErBed, v.Level, r.DoctorId, r.Doctor, v.ArrivedOn, ErFlow.Minutes(v.ArrivedOn, v.LeftOn ?? now), v.Outcome, v.Admitted, v.Admitted ? r.Clinic : null,
            v.Admitted ? r.AdmittingDoctor : null, r.Company, v.Wait(), ErFlow.Named(r.AssessmentNo, v.Steps), link,
            v.Surgery() is { } what ? new ErSurgery(what, r.Surgeon) : null);
    }

    internal static int? Age(DateTime? born, DateTime now)
    {
        if (born is not { } b || b > now || b.Year < 1900) return null;
        var years = now.Year - b.Year;
        return b.Date > now.Date.AddYears(-years) ? years - 1 : years;
    }
}
