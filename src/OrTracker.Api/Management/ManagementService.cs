using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrTracker.Api.Caching;
using OrTracker.Api.His;
using OrTracker.Api.Journey;
using OrTracker.Api.OrBook;

namespace OrTracker.Api.Management;

/// <summary>
/// The hospital's OR performance in totals. HIS is read once per period and the rows are kept a few minutes for everyone, so the filters
/// and the clicks on the graphs are worked out in memory.
/// </summary>
public sealed class ManagementService(IManagementQueries q, IOptions<DashboardOptions> options, IOptions<JourneyOptions> journey, IMemoryCache cache)
{
    private readonly DashboardOptions _o = options.Value;
    private readonly int _antibioticWindow = journey.Value.AntibioticWindowMinutes;
    private readonly int _recoveryMin = journey.Value.AldreteDischargeMin;

    private const int NoSpecialty = 0;
    public const string NoReason = "none";

    /// <summary>A reservation as the KPIs need it. Delay: only on the first planned surgery of a theatre's day.</summary>
    private sealed record Case(DateOnly Day, int TheatreId, string Theatre, int SpecialtyId, string Specialty, bool Emergency, bool Cancelled, bool Done,
        string ReasonId, string Reason, int? Overrun, int? WaitDays, bool FirstCase, int? Delay,
        bool SignedIn, bool AntibioticNotGiven, int? AntibioticBefore,
        int? Actual, bool? SameDay, bool HasRoomTimes, int? Turnover, int? StayDays, int? RecoveryScore);

    private sealed record Loaded(IReadOnlyList<Case> Cases, DateTime At);

    public async Task<ManagementView> BuildAsync(DateOnly from, DateOnly to, ManagementFilter filter, CancellationToken ct)
    {
        var minutes = Math.Clamp(_o.Management.CacheMinutes, 0, 60);
        var loaded = minutes == 0
            ? await LoadAsync(from, to, ct)
            : await cache.KeptAsync($"management|{from:yyyy-MM-dd}|{to:yyyy-MM-dd}", TimeSpan.FromMinutes(minutes), () => LoadAsync(from, to, CancellationToken.None), ct);

        var (size, steps) = Steps(from, to);
        (DateOnly From, DateOnly To)? step = null;
        if (filter.Step is { } s)
        {
            var i = steps.FindIndex(x => x.From == s);
            if (i < 0) throw AppError.Invalid("The selected dates are not a step of this period.");
            step = steps[i];
        }

        IEnumerable<Case> Rows(bool theatre = true, bool specialty = true, bool day = true, bool weekday = true) => loaded.Cases.Where(c =>
            (!theatre || filter.Theatre is null || c.TheatreId == filter.Theatre)
            && (!specialty || filter.Specialty is null || c.SpecialtyId == filter.Specialty)
            && (filter.Emergency is null || c.Emergency == filter.Emergency)
            && (!weekday || filter.Weekday is null || (int)c.Day.DayOfWeek == filter.Weekday)
            && (!day || step is not { } d || (c.Day >= d.From && c.Day <= d.To)));

        var trendRows = Rows(day: false).ToList();
        var all = Rows().ToList();
        return new ManagementView(
            Iso(from), Iso(to), loaded.At, size,
            new ManagementSettings(_o.LateStartMinutes, _antibioticWindow, Math.Max(1, _o.Management.MinimumCases), _o.Management.TurnoverMaxMinutes, _recoveryMin, _o.Management.Targets),
            Measure(all, filter.Reason),
            steps.Select(x => new PeriodStep(Iso(x.From), Iso(x.To), Measure(trendRows.Where(c => c.Day >= x.From && c.Day <= x.To).ToList(), filter.Reason))).ToList(),
            Rows(theatre: false).GroupBy(c => c.TheatreId).Select(g => new KpiGroup(g.Key, g.First().Theatre, Measure(g.ToList(), filter.Reason)))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            Rows(specialty: false).GroupBy(c => c.SpecialtyId).Select(g => new KpiGroup(g.Key, g.First().Specialty, Measure(g.ToList(), filter.Reason)))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            all.Where(c => c.Cancelled).GroupBy(c => c.ReasonId).Select(g => new CancelReason(g.Key, g.First().Reason, g.Count()))
                .OrderByDescending(r => r.Count).ThenBy(r => r.Name).ToList(),
            Rows(weekday: false).GroupBy(c => c.Day.DayOfWeek).OrderBy(g => g.Key)
                .Select(g => new KpiGroup((int)g.Key, g.Key.ToString(), Measure(g.ToList(), filter.Reason))).ToList(),
            loaded.Cases.GroupBy(c => c.TheatreId).Select(g => new FilterOption(g.Key, g.First().Theatre)).OrderBy(o => o.Id).ToList(),
            loaded.Cases.GroupBy(c => c.SpecialtyId).Select(g => new FilterOption(g.Key, g.First().Specialty)).OrderBy(o => o.Name).ToList());
    }

    private static double Completed(KpiGroup g) => g.Kpis.First(k => k.Id == "completed").Value ?? 0;

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The steps of the graphs: days up to 31 days, weeks (from Sunday) up to 26 weeks, then months. Cut to the period.</summary>
    public static (string Size, List<(DateOnly From, DateOnly To)> Steps) Steps(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        var size = days <= 31 ? "day" : days <= 26 * 7 ? "week" : "month";
        var list = new List<(DateOnly, DateOnly)>();
        for (var start = from; start <= to;)
        {
            var end = size switch
            {
                "day" => start,
                "week" => start.AddDays(6 - (int)start.DayOfWeek),
                _ => new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month)),
            };
            list.Add((start, end < to ? end : to));
            start = end.AddDays(1);
        }
        return (size, list);
    }

    private async Task<Loaded> LoadAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rowsT = q.ReservationsAsync(from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue), ct);
        var specialtiesT = q.SpecialtiesAsync(ct);
        var safetyT = q.SafetyAsync(from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue), ct);
        await Task.WhenAll(rowsT, specialtiesT, safetyT);
        var safety = safetyT.Result.GroupBy(s => s.ReservationId).ToDictionary(g => g.Key, g => g.First());
        var specialties = specialtiesT.Result.GroupBy(s => s.DoctorId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.SpecialtyId).First());
        var rows = rowsT.Result.DistinctBy(r => r.ReservationId).ToList();

        // The first planned (not emergency) surgery of each theatre's day, over every reservation: a filter must not make another one the first.
        var first = rows.Where(r => r.Status != 4 && !r.Emergency && HisTime.Parse(r.TimeStart) is not null)
            .GroupBy(r => (r.TheatreId, r.OperationDate.Date))
            .Select(g => g.OrderBy(r => HisTime.Parse(r.TimeStart)).ThenBy(r => r.ReservationId).First().ReservationId)
            .ToHashSet();

        var turnover = Turnovers(rows, safety);
        var cases = rows.Select(r =>
        {
            var cancelled = r.Status == 4;
            var done = !cancelled && OrBookService.IsDone(r.ActualEnd, r.ReservationStatus);
            var sp = r.SurgeonId is { } id ? specialties.GetValueOrDefault(id) : null;
            var booked = HisTime.Minutes(HisTime.Span(r.OperationDate, r.TimeStart, r.TimeEnd));
            var actual = HisTime.Minutes(HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd));
            var sf = safety.GetValueOrDefault(r.ReservationId);
            var incision = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).Start ?? HisTime.Clock(sf?.SurgeryStart);
            var isFirst = done && first.Contains(r.ReservationId);
            var wait = r.RequestDate is { } q0 ? (r.OperationDate.Date - q0.Date).Days : (int?)null;
            var reasonId = r.ReasonCode is null ? NoReason : $"{r.ReasonType}-{r.ReasonCode}";
            return new Case(DateOnly.FromDateTime(r.OperationDate), r.TheatreId, r.Theatre ?? $"OR {r.TheatreId}",
                sp?.SpecialtyId ?? NoSpecialty, sp is null ? "Specialty not recorded" : sp.Specialty ?? $"Specialty {sp.SpecialtyId}",
                r.Emergency, cancelled, done,
                reasonId, r.ReasonCode is null ? "No reason recorded" : r.ReasonText ?? $"Reason {r.ReasonCode} (no text in HIS)",
                done && booked is { } b && actual is { } a ? a - b : null,
                done && wait is >= 0 ? wait : null,
                isFirst, isFirst ? Delay(r) : null,
                sf is { SurgeonSigned: true, AnaesthetistSigned: true }, sf?.AntibioticGiven is false,
                sf is null ? null : JourneyService.AntibioticMinutesBefore(new AntibioticRow { Given = sf.AntibioticGiven, GivenAt = sf.AntibioticAt }, incision, r.OperationDate),
                done ? actual : null,
                cancelled && r.CancelledOn is { } at ? at.Date >= r.OperationDate.Date : null,
                HisTime.Clock(sf?.RoomIn) is not null && HisTime.Clock(sf?.RoomOut) is not null, turnover.TryGetValue(r.ReservationId, out var gap) ? gap : null,
                done && sf?.DischargeDate is { } left && left.Date >= r.OperationDate.Date ? (left.Date - r.OperationDate.Date).Days : null,
                done ? sf?.RecoveryScore : null);
        }).ToList();
        return new Loaded(cases, DateTime.Now);
    }

    /// <summary>
    /// Minutes the theatre stood between the patient before leaving and this one coming in, by reservation, over every surgery done (a filter
    /// must not join two that had another between them). None where either surgery lacks its room times.
    /// </summary>
    private static Dictionary<int, int> Turnovers(IReadOnlyList<ManagementRow> rows, IReadOnlyDictionary<int, SafetyRow> safety)
    {
        var gaps = new Dictionary<int, int>();
        foreach (var day in rows.Where(r => r.Status != 4 && OrBookService.IsDone(r.ActualEnd, r.ReservationStatus)).GroupBy(r => (r.TheatreId, r.OperationDate.Date)))
        {
            var list = day.Select(r =>
            {
                var s = safety.GetValueOrDefault(r.ReservationId);
                var (roomIn, roomOut) = (HisTime.Clock(s?.RoomIn), HisTime.Clock(s?.RoomOut));
                return (r.ReservationId, In: roomIn, Out: roomOut, At: roomIn ?? HisTime.At(r.OperationDate, r.ActualStart) ?? HisTime.At(r.OperationDate, r.TimeStart));
            }).ToList();
            if (list.Any(x => x.At is null)) continue; // the order of the day is not known
            list = list.OrderBy(x => x.At).ThenBy(x => x.ReservationId).ToList();
            foreach (var (a, b) in list.Zip(list.Skip(1)))
                if (a.Out is { } left && b.In is { } came && came >= left) gaps[b.ReservationId] = (int)Math.Round((came - left).TotalMinutes);
        }
        return gaps;
    }

    /// <summary>Minutes from the planned to the actual start. A start just past midnight for a late evening plan is the next day.</summary>
    private static int? Delay(ManagementRow r)
    {
        if (HisTime.Parse(r.TimeStart) is not { } plan || HisTime.Parse(r.ActualStart) is not { } start) return null;
        var m = (int)Math.Round((start - plan).TotalMinutes);
        return m < -720 ? m + 1440 : m;
    }

    private IReadOnlyList<Kpi> Measure(IReadOnlyList<Case> cases, string? reason)
    {
        var done = cases.Where(c => c.Done).ToList();
        var firsts = done.Where(c => c.FirstCase).ToList();
        var starts = firsts.Where(c => c.Delay is not null).ToList();
        var overruns = done.Where(c => c.Overrun is not null).Select(c => c.Overrun!.Value).ToList();
        var waits = done.Where(c => c.WaitDays is not null).Select(c => c.WaitDays!.Value).Order().ToList();
        var antibiotics = done.Where(c => c.AntibioticBefore is not null).ToList();
        var notGiven = done.Count(c => c.AntibioticNotGiven);
        var gaps = done.Where(c => c.Turnover is not null).Select(c => c.Turnover!.Value).ToList();
        var turnovers = gaps.Where(m => m <= _o.Management.TurnoverMaxMinutes).Order().ToList();
        var stays = done.Where(c => c.StayDays is not null).Select(c => c.StayDays!.Value).Order().ToList();
        var scored = done.Where(c => c.RecoveryScore is not null).ToList();
        var minutes = done.Where(c => c.Actual is not null).Select(c => c.Actual!.Value).ToList();
        var cancelledCases = cases.Where(c => c.Cancelled && (reason is null || c.ReasonId == reason)).ToList();
        return
        [
            new("completed", "count", done.Count, done.Count, cases.Count, 0),
            Share("first-case-on-time", starts.Count(c => c.Delay <= _o.LateStartMinutes), starts.Count, firsts.Count - starts.Count),
            Share("cancelled", cases.Count(c => c.Cancelled && (reason is null || c.ReasonId == reason)), cases.Count, 0),
            new("overrun", "minutes", overruns.Count == 0 ? null : Math.Round(overruns.Average(), 1), overruns.Count, overruns.Count, done.Count - overruns.Count),
            new("wait", "days", Median(waits), waits.Count, waits.Count, done.Count - waits.Count),
            Share("emergency", done.Count(c => c.Emergency), done.Count, 0),
            Share("antibiotic", antibiotics.Count(c => c.AntibioticBefore >= 0 && c.AntibioticBefore <= _antibioticWindow), antibiotics.Count,
                done.Count - antibiotics.Count - notGiven) with { Excluded = notGiven },
            Share("who-sign-in", done.Count(c => c.SignedIn), done.Count, 0),
            new("turnover", "minutes", Median(turnovers), turnovers.Count, turnovers.Count, done.Count(c => !c.HasRoomTimes), gaps.Count - turnovers.Count),
            Share("same-day-cancelled", cancelledCases.Count(c => c.SameDay is true), cases.Count, cancelledCases.Count(c => c.SameDay is null)),
            new("stay", "days", Median(stays), stays.Count, stays.Count, done.Count - stays.Count),
            Share("recovery", scored.Count(c => c.RecoveryScore >= _recoveryMin), scored.Count, done.Count - scored.Count),
            new("hours", "hours", minutes.Count == 0 ? null : Math.Round(minutes.Sum() / 60.0, 1), minutes.Count, minutes.Count, done.Count - minutes.Count),
        ];
    }

    private static Kpi Share(string id, int count, int of, int missing) =>
        new(id, "percent", of == 0 ? null : Math.Round(100.0 * count / of, 1), count, of, missing);

    private static double? Median(IReadOnlyList<int> sorted) =>
        sorted.Count == 0 ? null : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2.0;
}
