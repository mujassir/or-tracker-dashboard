using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.Caching;
using OrTracker.Api.His;
using OrTracker.Api.Management;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Er;

/// <summary>What the user picked: a triage level, and the clinic patients were admitted to.</summary>
public sealed record ErKpiFilter(int? Level = null, int? Clinic = null);

public sealed record ErKpiSettings(int ReturnHours, int MinimumCases, IReadOnlyDictionary<string, int> DoctorMinutes, IReadOnlyDictionary<string, double> Targets);

/// <summary>The ER in totals: no patients. Each graph leaves out its own filter, as on the OR's KPI page.</summary>
public sealed record ErKpiView(string From, string To, DateTime GeneratedAt, string StepSize, ErKpiSettings Settings, IReadOnlyList<Kpi> Kpis,
    IReadOnlyList<PeriodStep> Trend, IReadOnlyList<KpiGroup> Hours, IReadOnlyList<KpiGroup> Weekdays, IReadOnlyList<KpiGroup> Levels,
    IReadOnlyList<KpiGroup> Clinics, IReadOnlyList<KpiGroup> Insurers, IReadOnlyList<KpiGroup> Consults, IReadOnlyList<FilterOption> ClinicOptions);

/// <summary>One ER doctor's visits of the period. InEr: those still in the ER, as the board counts them.</summary>
public sealed record ErDoctorRow(int DoctorId, string? Doctor, int InEr, IReadOnlyList<Kpi> Kpis);
public sealed record ErDoctorTotal(int InEr, IReadOnlyList<Kpi> Kpis);
public sealed record ErDoctorList(string From, string To, DateTime ReadAt, int MinimumCases, IReadOnlyList<ErDoctorRow> Doctors, ErDoctorTotal All);

/// <summary>The ER's KPIs over a period of arrivals. Visits still open are counted as arrivals, and in the waits they have finished.</summary>
public sealed class ErKpiService(IErQueries his, IOptions<ErOptions> options, IOptions<PlanningOptions> planning, IMemoryCache cache)
{
    private readonly ErOptions _o = options.Value;
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);
    public const int MaxDays = 184;

    /// <summary>One visit as the KPIs count it. Returned: null while its follow-up hours are not over, or it does not count for returns.</summary>
    private sealed record Case(ErFlow V, bool? Returned, bool ReturnPending);
    private sealed record Period(DateTime ReadAt, IReadOnlyList<Case> Cases);

    public async Task<ErKpiView> BuildAsync(DateOnly from, DateOnly to, ErKpiFilter f, CancellationToken ct)
    {
        var p = await PeriodAsync(from, to, ct);
        bool Level(Case c) => f.Level is null || c.V.Level == f.Level;
        bool Clinic(Case c) => f.Clinic is null || c.V.Admitted && c.V.Row.ClinicId == f.Clinic;
        var picked = p.Cases.Where(c => Level(c) && Clinic(c)).ToList();
        var ci = CultureInfo.InvariantCulture;

        var days = to.DayNumber - from.DayNumber + 1;
        var size = days <= 31 ? 1 : 7;
        var trend = new List<PeriodStep>();
        for (var s = from; s <= to; s = s.AddDays(size))
        {
            var e = s.AddDays(size - 1) is var x && x > to ? to : x;
            trend.Add(new(s.ToString("yyyy-MM-dd", ci), e.ToString("yyyy-MM-dd", ci), Kpis(picked.Where(c => DateOnly.FromDateTime(c.V.ArrivedOn) is var d && d >= s && d <= e))));
        }
        IReadOnlyList<KpiGroup> Groups(IEnumerable<Case> cases, Func<Case, (int Id, string Name)?> by) => cases.Select(c => (Case: c, Key: by(c))).Where(x => x.Key is not null)
            .GroupBy(x => x.Key!.Value.Id).Select(g => new KpiGroup(g.Key, g.First().Key!.Value.Name, Kpis(g.Select(x => x.Case)))).ToList();
        static IReadOnlyList<KpiGroup> Largest(IReadOnlyList<KpiGroup> g) => g.OrderByDescending(x => x.Kpis[0].Count).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Take(10).ToList();

        var clinics = Groups(p.Cases.Where(Level), c => c.V is { Admitted: true, Row.ClinicId: { } id } ? (id, c.V.Row.Clinic ?? $"Clinic {id}") : null);
        return new(from.ToString("yyyy-MM-dd", ci), to.ToString("yyyy-MM-dd", ci), p.ReadAt, size == 1 ? "day" : "week",
            new(_o.ReturnHours, _o.MinimumCases, _o.DoctorMinutes, _o.Targets), Kpis(picked), trend,
            Groups(picked, c => (c.V.ArrivedOn.Hour, $"{c.V.ArrivedOn.Hour:00}:00")).OrderBy(g => g.Id).ToList(),
            Groups(picked, c => ((int)c.V.ArrivedOn.DayOfWeek, c.V.ArrivedOn.DayOfWeek.ToString())).OrderBy(g => g.Id).ToList(),
            Groups(p.Cases.Where(Clinic), c => c.V.Level is { } l ? (l, $"Level {l}") : (0, "No level")).OrderBy(g => g.Id == 0 ? 9 : g.Id).ToList(),
            Largest(clinics),
            Largest(Groups(picked, c => !c.V.Admitted ? null : c.V.Row.CompanyId is { } co ? (co, c.V.Row.Company ?? $"Insurer {co}") : (0, "No insurer"))),
            picked.SelectMany(c => c.V.Consults).GroupBy(c => c.ClinicId).Select(g => new KpiGroup(g.Key, g.First().Clinic ?? $"Clinic {g.Key}", [Consult(g)]))
                .OrderByDescending(g => g.Kpis[0].Cases + g.Kpis[0].Missing).Take(10).ToList(),
            clinics.Select(g => new FilterOption(g.Id, g.Name)).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The KPIs by the ER doctor on the visit: each visit counts once.</summary>
    public async Task<ErDoctorList> DoctorsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var p = await PeriodAsync(from, to, ct);
        var names = await cache.KeptAsync($"er-kpi-doctors|{from:yyyyMMdd}|{to:yyyyMMdd}", KeepFor,
            () => his.DoctorNamesAsync(p.Cases.Select(c => c.V.Row.DoctorId).Distinct().ToList(), CancellationToken.None), ct);
        var nameOf = names.ToDictionary(n => n.DoctorId, n => n.Name);
        // A visit HIS never closed is not on the board either.
        int InEr(IEnumerable<Case> cases) => cases.Count(c => c.V.Open && c.V.Row.CreatedOn >= p.ReadAt.AddHours(-_o.BoardMaxHours));
        return new(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.ReadAt, _o.MinimumCases,
            p.Cases.GroupBy(c => c.V.Row.DoctorId).Select(g => new ErDoctorRow(g.Key, nameOf.GetValueOrDefault(g.Key), InEr(g), Kpis(g))).ToList(),
            new(InEr(p.Cases), Kpis(p.Cases)));
    }

    private Task<Period> PeriodAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        cache.KeptAsync($"er-kpi|{from:yyyyMMdd}|{to:yyyyMMdd}", KeepFor, () => ReadAsync(from, to), ct);

    private async Task<Period> ReadAsync(DateOnly from, DateOnly to)
    {
        var ct = CancellationToken.None; // shared by everyone who asks: SharedBuild
        // Entered up to 12 hours after the arrival: read a day more, and keep those who arrived in the period.
        var scope = new ErScope(From: from.ToDateTime(TimeOnly.MinValue), ToExclusive: to.AddDays(2).ToDateTime(TimeOnly.MinValue));
        var visits = his.VisitsAsync(scope, names: false, ct);
        var consults = his.ConsultsAsync(scope, ct);
        // Returns: long stays end days after the period, and the return hours start then.
        var later = his.ArrivalsAsync(scope.From!.Value, scope.ToExclusive!.Value.AddDays(3).AddHours(_o.ReturnHours), ct);
        await Task.WhenAll(visits, consults, later);
        var now = ErFlow.Clock();
        var byVisit = consults.Result.ToLookup(c => c.AssessmentNo);
        var byPatient = later.Result.ToLookup(a => (a.PatientType, a.PatientId));
        var cases = visits.Result.Select(v => ErFlow.Read(v, byVisit[v.AssessmentNo].ToList(), null, _o, planning.Value, now))
            .Where(v => DateOnly.FromDateTime(v.ArrivedOn) >= from && DateOnly.FromDateTime(v.ArrivedOn) <= to)
            .Select(v =>
            {
                // Only patients who went home can come back.
                if (v.Outcome is not ("discharged" or "unseen") || v.LeftOn is not { } left) return new Case(v, null, false);
                var until = left.AddHours(_o.ReturnHours);
                var back = byPatient[(v.Row.PatientType, v.Row.PatientId)].Any(a => a.AssessmentNo != v.Row.AssessmentNo && a.CreatedOn > left && a.CreatedOn <= until);
                return new Case(v, back || until <= now ? back : null, !back && until > now);
            }).ToList();
        return new(now, cases);
    }

    private IReadOnlyList<Kpi> Kpis(IEnumerable<Case> cases)
    {
        var all = cases.ToList();
        var v = all.Select(c => c.V).ToList();
        var ended = v.Where(x => !x.Open).ToList();
        var admitted = v.Where(x => x.Admitted).ToList();
        var seen = v.Where(x => x.SeenOn is not null).ToList();
        // Judged against the target of their level; not yet seen, but past it already, is a miss too.
        var judged = v.Where(x => _o.DoctorTarget(x.Level) is not null && (x.SeenOn is not null || x.Wait() is { Id: "doctor", Tone: "red" })).ToList();
        var inTarget = judged.Count(x => x.SeenOn is { } s && ErFlow.Minutes(x.ArrivedOn, s) <= _o.DoctorTarget(x.Level));
        var returns = all.Where(c => c.Returned is not null).ToList();
        var insured = admitted.Where(x => x.Row.CompanyId is not null).ToList();
        return
        [
            new("arrivals", "count", v.Count, v.Count, v.Count, 0),
            Share("admitted", ended.Count(x => x.Admitted), ended.Count, 0, v.Count - ended.Count),
            Median("triage-time", v.Where(x => !x.Open || x.TriageOn is not null).Select(x => ErFlow.Minutes(x.ArrivedOn, x.TriageOn))),
            Median("doctor-time", seen.Select(x => ErFlow.Minutes(x.ArrivedOn, x.SeenOn))),
            Share("seen-in-target", inTarget, judged.Count, seen.Count(x => x.Level is null)),
            Median("boarding", admitted.Where(x => !x.Open).Select(x => ErFlow.Minutes(x.RequestOn, x.LeftOn)), admitted.Count(x => x.Open)),
            Median("stay-admitted", admitted.Where(x => !x.Open).Select(x => ErFlow.Minutes(x.ArrivedOn, x.LeftOn)), admitted.Count(x => x.Open)),
            Median("stay-home", ended.Where(x => x.Outcome == "discharged").Select(x => ErFlow.Minutes(x.ArrivedOn, x.LeftOn))),
            Share("unseen", ended.Count(x => x.Outcome == "unseen"), ended.Count, 0, v.Count - ended.Count),
            Share("returns", returns.Count(c => c.Returned == true), returns.Count, 0, all.Count(c => c.ReturnPending)),
            Consult(v.SelectMany(x => x.Consults)),
            Median("approval-time", insured.Where(x => x.Approval is ApprovalKind.Approved or ApprovalKind.Partial).Select(x => ErFlow.Minutes(x.RequestOn, x.ApprovedOn)),
                insured.Count(x => x.Approval is not (ApprovalKind.Approved or ApprovalKind.Partial))),
        ];
    }

    private static Kpi Consult(IEnumerable<ErConsultRow> consults)
    {
        var all = consults.ToList();
        return Median("consult-time", all.Where(c => c.Status != 1 || c.AnsweredOn is not null).Select(c => ErFlow.Minutes(c.AskedOn, c.AnsweredOn)), all.Count(c => c.Status == 1 && c.AnsweredOn is null));
    }

    private static Kpi Share(string id, int count, int of, int missing, int pending = 0) =>
        new(id, "percent", of > 0 ? Math.Round(100.0 * count / of, 1) : null, count, of, missing, Pending: pending);

    /// <summary>The middle value: a few very long waits do not move it. Null minutes are cases HIS has no time for.</summary>
    private static Kpi Median(string id, IEnumerable<int?> minutes, int pending = 0)
    {
        var all = minutes.ToList();
        var m = all.Where(x => x is not null).Select(x => x!.Value).Order().ToList();
        double? value = m.Count == 0 ? null : m.Count % 2 == 1 ? m[m.Count / 2] : (m[m.Count / 2 - 1] + m[m.Count / 2]) / 2.0;
        return new(id, "minutes", value, m.Count, m.Count, all.Count - m.Count, Pending: pending);
    }
}
