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
    ErWait? Wait, IReadOnlyList<ErStep> Steps, OrJourneyLink? OrJourney);

/// <summary>The patients no doctor has seen yet: the whole department's, as a count, on every ER doctor's board.</summary>
public sealed record ErUnseen(int Count, int OverTarget, int? LongestMinutes);

public sealed record ErTargets(IReadOnlyDictionary<string, int> DoctorMinutes, int TriageMinutes, int ResultsMinutes, int ConsultMinutes, int BoardingMinutes);

public sealed record ErBoard(DateTime ReadAt, int RefreshSeconds, int MaxHours, ErTargets Targets, ErUnseen Unseen, IReadOnlyList<ErPatient> Patients);

public sealed record ErConsult(string? Doctor, string? Clinic, DateTime AskedOn, DateTime? AnsweredOn, bool Pending, int? Minutes);
public sealed record ErJourney(DateTime ReadAt, ErPatient Patient, IReadOnlyList<ErConsult> Consults);

/// <summary>One doctor's visits that arrived in a period, finished ones too. The counts are of all of them (of the level picked); Patients is one page of the step picked, latest arrival first.</summary>
public sealed record ErPeriodCounts(int Arrived, int InEr, int Seen, int Admitted, int Ward, int Or, int Home, int Unseen);
public sealed record ErPeriodPatients(string From, string To, DateTime ReadAt, ErPeriodCounts Counts, int Page, int PageSize, int Total, IReadOnlyList<ErPatient> Patients);

/// <summary>The ER board (who is in the ER now) and the journey of one visit. As of now; HIS is only read.</summary>
public sealed class ErService(IErQueries his, IOptions<ErOptions> options, IOptions<PlanningOptions> planning, IMemoryCache cache)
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

    /// <summary>The steps a doctor's period can be narrowed to.</summary>
    private static readonly Dictionary<string, Func<ErFlow, bool>> PeriodSteps = new()
    {
        ["arrived"] = _ => true, ["seen"] = v => v.SeenOn is not null, ["admitted"] = v => v.Admitted, ["moved"] = v => v.Outcome is "ward" or "or",
        ["home"] = v => v.Outcome == "discharged", ["unseen"] = v => v.Outcome == "unseen",
    };

    /// <summary>The doctor's own patients (as on the board) who arrived in the period, wherever they are now.</summary>
    public async Task<ErPeriodPatients> PatientsAsync(int doctorId, DateOnly from, DateOnly to, string step, int? level, int page, bool orPages, CancellationToken ct)
    {
        if (!PeriodSteps.TryGetValue(step, out var picked)) throw AppError.Invalid($"'step' is one of {string.Join(", ", PeriodSteps.Keys)}.");
        // Entered up to 12 hours after the arrival: read a day more, and keep those who arrived in the period.
        var scope = new ErScope(From: from.ToDateTime(TimeOnly.MinValue), ToExclusive: to.AddDays(2).ToDateTime(TimeOnly.MinValue), DoctorId: doctorId);
        var d = await cache.KeptAsync($"er-patients|{doctorId}|{from:yyyyMMdd}|{to:yyyyMMdd}", PeriodKeptFor, () => ReadAsync(scope, CancellationToken.None), ct);
        var blocked = (await his.BlockedPatientsAsync(doctorId, ct)).ToHashSet();
        var all = d.Visits.Where(v => DateOnly.FromDateTime(v.ArrivedOn) is var day && day >= from && day <= to && (level is null || v.Level == level)
            && v.IsOf(doctorId, d.Assigned[v.Row.AssessmentNo]) && !blocked.Contains(v.Row.PatientId)).ToList();
        int Count(Func<ErFlow, bool> f) => all.Count(f);
        var list = all.Where(picked).OrderByDescending(v => v.ArrivedOn).ThenByDescending(v => v.Row.AssessmentNo).ToList();
        page = Math.Clamp(page, 1, Math.Max(1, (list.Count + PageSize - 1) / PageSize));
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        return new(from.ToString("yyyy-MM-dd", ci), to.ToString("yyyy-MM-dd", ci), d.ReadAt,
            // A visit HIS never closed is not on the board, so it is not counted as in the ER either.
            new(all.Count, Count(v => v.Open && v.Row.CreatedOn >= d.ReadAt.AddHours(-_o.BoardMaxHours)), Count(PeriodSteps["seen"]), Count(v => v.Admitted),
                Count(v => v.Outcome == "ward"), Count(v => v.Outcome == "or"), Count(PeriodSteps["home"]), Count(PeriodSteps["unseen"])),
            page, PageSize, list.Count, list.Skip((page - 1) * PageSize).Take(PageSize).Select(v => Patient(v, d.ReadAt, doctorId, orPages)).ToList());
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
            v.Admitted ? r.AdmittingDoctor : null, r.Company, v.Wait(), ErFlow.Named(r.AssessmentNo, v.Steps), link);
    }

    internal static int? Age(DateTime? born, DateTime now)
    {
        if (born is not { } b || b > now || b.Year < 1900) return null;
        var years = now.Year - b.Year;
        return b.Date > now.Date.AddYears(-years) ? years - 1 : years;
    }
}
