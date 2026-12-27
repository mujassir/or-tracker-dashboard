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
public sealed class ManagementService(IManagementQueries q, IOptions<DashboardOptions> options, IOptions<JourneyOptions> journey, IMemoryCache cache,
    TimeProvider? clock = null)
{
    private readonly DashboardOptions _o = options.Value;
    private readonly int _antibioticWindow = journey.Value.AntibioticWindowMinutes;

    private readonly int _followUp = Math.Clamp(options.Value.Management.FollowUpDays, 1, 90);

    private DateOnly Today => DateOnly.FromDateTime((clock ?? TimeProvider.System).GetLocalNow().DateTime);

    private const int NoSpecialty = 0;
    public const string NoReason = "none";

    /// <summary>What followed a surgery or a discharge. Open: nothing so far, and the follow-up days are not over. Planned: only what was planned before.</summary>
    private enum FollowUp { NotKnown, Nothing, Open, Planned, Unplanned }

    /// <summary>A reservation as the KPIs need it.</summary>
    private sealed record Case(DateOnly Day, int TheatreId, string Theatre, int SpecialtyId, string Specialty, bool Emergency, bool Cancelled, bool Done,
        string ReasonId, string Reason, int? Overrun, int? WaitDays, bool AntibioticNotGiven, int? AntibioticBefore,
        int? Actual, bool? SameDay, int? StayDays, bool Rescheduled, FollowUp Return, FollowUp Readmission, bool EarlierInStay);

    private sealed record Loaded(IReadOnlyList<Case> Cases, DateTime At);

    public async Task<ManagementView> BuildAsync(DateOnly from, DateOnly to, ManagementFilter filter, CancellationToken ct)
    {
        var minutes = Math.Clamp(_o.Management.CacheMinutes, 0, 60);
        var loaded = minutes == 0
            ? await LoadAsync(from, to, ct)
            : await cache.KeptAsync($"management|{from:yyyy-MM-dd}|{to:yyyy-MM-dd}", TimeSpan.FromMinutes(minutes), () => LoadAsync(from, to, CancellationToken.None), ct);

        var today = Today;
        var (size, steps) = Steps(from, to);
        (DateOnly From, DateOnly To)? step = null;
        if (filter.Step is { } s)
        {
            var i = steps.FindIndex(x => x.From == s);
            if (i < 0) throw AppError.Invalid("The selected dates are not a step of this period.");
            step = steps[i];
        }

        IEnumerable<Case> Rows(bool theatre = true, bool specialty = true, bool day = true, bool weekday = true, bool priority = true) => loaded.Cases.Where(c =>
            (!theatre || filter.Theatre is null || c.TheatreId == filter.Theatre)
            && (!specialty || filter.Specialty is null || c.SpecialtyId == filter.Specialty)
            && (!priority || filter.Emergency is null || c.Emergency == filter.Emergency)
            && (!weekday || filter.Weekday is null || (int)c.Day.DayOfWeek == filter.Weekday)
            && (!day || step is not { } d || (c.Day >= d.From && c.Day <= d.To)));

        // A theatre is open whoever operates: the specialty and the priority narrow the hours used, never the hours open.
        double Open(IEnumerable<Case> rows) => OpenMinutes(rows, today);
        IEnumerable<Case> Theatre(bool theatre = true, bool day = true, bool weekday = true) => Rows(theatre, false, day, weekday, false);
        IReadOnlyList<Kpi> Measured(IReadOnlyList<Case> rows, double open) => Measure(rows, filter.Reason, open, today);

        var openAll = Open(Theatre());
        var openTrend = Theatre(day: false).ToList();
        var openTheatres = Theatre(theatre: false).ToLookup(c => c.TheatreId);
        var openWeekdays = Theatre(weekday: false).ToLookup(c => c.Day.DayOfWeek);
        var trendRows = Rows(day: false).ToList();
        var all = Rows().ToList();
        return new ManagementView(
            Iso(from), Iso(to), loaded.At, size,
            new ManagementSettings(_antibioticWindow, _followUp, HoursPerDay, HoursPerWeek, Math.Max(1, _o.Management.MinimumCases), _o.Management.Targets),
            Measured(all, openAll),
            steps.Select(x => new PeriodStep(Iso(x.From), Iso(x.To), Measured(trendRows.Where(c => c.Day >= x.From && c.Day <= x.To).ToList(),
                Open(openTrend.Where(c => c.Day >= x.From && c.Day <= x.To))))).ToList(),
            Rows(theatre: false).GroupBy(c => c.TheatreId).Select(g => new KpiGroup(g.Key, g.First().Theatre, Measured(g.ToList(), Open(openTheatres[g.Key]))))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            Rows(specialty: false).GroupBy(c => c.SpecialtyId).Select(g => new KpiGroup(g.Key, g.First().Specialty, Measured(g.ToList(), openAll)))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            all.Where(c => c.Cancelled).GroupBy(c => c.ReasonId).Select(g => new CancelReason(g.Key, g.First().Reason, g.Count()))
                .OrderByDescending(r => r.Count).ThenBy(r => r.Name).ToList(),
            Rows(weekday: false).GroupBy(c => c.Day.DayOfWeek).OrderBy(g => g.Key)
                .Select(g => new KpiGroup((int)g.Key, g.Key.ToString(), Measured(g.ToList(), Open(openWeekdays[g.Key])))).ToList(),
            loaded.Cases.GroupBy(c => c.TheatreId).Select(g => new FilterOption(g.Key, g.First().Theatre)).OrderBy(o => o.Id).ToList(),
            loaded.Cases.GroupBy(c => c.SpecialtyId).Select(g => new FilterOption(g.Key, g.First().Specialty)).OrderBy(o => o.Name).ToList());
    }

    private double HoursPerDay => Math.Clamp(_o.Management.TheatreHoursPerDay, 0, 24);
    private double HoursPerWeek => Math.Clamp(_o.Management.TheatreHoursPerWeek, 0, 168);

    /// <summary>
    /// Minutes the theatres were open: the hours of a day for every day before today with a reservation, a cancelled one included, and for
    /// each theatre at most the hours of a week, Sunday to Saturday.
    /// </summary>
    private double OpenMinutes(IEnumerable<Case> rows, DateOnly today) => 60 * rows.Where(c => c.Day < today).Select(c => (c.TheatreId, c.Day)).Distinct()
        .GroupBy(x => (x.TheatreId, Week: x.Day.AddDays(-(int)x.Day.DayOfWeek))).Sum(w => Math.Min(w.Count() * HoursPerDay, HoursPerWeek));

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
        var (start, end) = (from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var rowsT = q.ReservationsAsync(start, end, ct);
        var surgeriesT = q.SurgeriesAsync(start, end.AddDays(_followUp), ct);
        var readmissionsT = q.ReadmissionsAsync(start, end, _followUp, ct);
        var specialtiesT = q.SpecialtiesAsync(ct);
        var safetyT = q.SafetyAsync(start, end, ct);
        await Task.WhenAll(rowsT, specialtiesT, safetyT, surgeriesT, readmissionsT);
        var safety = safetyT.Result.GroupBy(s => s.ReservationId).ToDictionary(g => g.Key, g => g.First());
        var specialties = specialtiesT.Result.GroupBy(s => s.DoctorId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.SpecialtyId).First());
        var rows = rowsT.Result.DistinctBy(r => r.ReservationId).ToList();

        var today = Today;
        var returns = Returns(surgeriesT.Result, today);
        var readmissions = readmissionsT.Result.ToLookup(a => a.AdmissionNo);
        // A stay with several surgeries is one discharge: it counts once, for the last of them.
        var lastOfStay = rows.Where(r => r.Status != 4 && OrBookService.IsDone(r.ActualEnd, r.ReservationStatus) && safety.GetValueOrDefault(r.ReservationId)?.AdmissionNo is > 0)
            .GroupBy(r => safety[r.ReservationId].AdmissionNo)
            .Select(g => g.OrderBy(r => r.OperationDate).ThenBy(r => HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).Start).ThenBy(r => r.ReservationId).Last().ReservationId).ToHashSet();

        var cases = rows.Select(r =>
        {
            var cancelled = r.Status == 4;
            var done = !cancelled && OrBookService.IsDone(r.ActualEnd, r.ReservationStatus);
            var sp = r.SurgeonId is { } id ? specialties.GetValueOrDefault(id) : null;
            var booked = HisTime.Minutes(HisTime.Span(r.OperationDate, r.TimeStart, r.TimeEnd));
            var actual = HisTime.Minutes(HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd));
            var sf = safety.GetValueOrDefault(r.ReservationId);
            var incision = HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).Start ?? HisTime.Clock(sf?.SurgeryStart);
            var wait = r.RequestDate is { } q0 ? (r.OperationDate.Date - q0.Date).Days : (int?)null;
            var reasonId = r.ReasonCode is null ? NoReason : $"{r.ReasonType}-{r.ReasonCode}";
            return new Case(DateOnly.FromDateTime(r.OperationDate), r.TheatreId, r.Theatre ?? $"OR {r.TheatreId}",
                sp?.SpecialtyId ?? NoSpecialty, sp is null ? "Specialty not recorded" : sp.Specialty ?? $"Specialty {sp.SpecialtyId}",
                r.Emergency, cancelled, done,
                reasonId, r.ReasonCode is null ? "No reason recorded" : r.ReasonText ?? $"Reason {r.ReasonCode} (no text in HIS)",
                done && booked is { } b && actual is { } a ? a - b : null,
                done && wait is >= 0 ? wait : null,
                sf?.AntibioticGiven is false,
                sf is null ? null : JourneyService.AntibioticMinutesBefore(new AntibioticRow { Given = sf.AntibioticGiven, GivenAt = sf.AntibioticAt }, incision, r.OperationDate),
                done ? actual : null,
                cancelled && r.CancelledOn is { } at ? at.Date >= r.OperationDate.Date : null,
                done && sf?.DischargeDate is { } left && left.Date >= r.OperationDate.Date ? (left.Date - r.OperationDate.Date).Days : null,
                r.RescheduledOn is not null,
                done ? returns.GetValueOrDefault(r.ReservationId) : FollowUp.NotKnown,
                lastOfStay.Contains(r.ReservationId) && sf?.DischargeDate is { } home && home.Date >= r.OperationDate.Date
                    ? Followed(readmissions[sf.AdmissionNo!.Value].Select(a => a.RequestDate is { } asked && asked.Date < home.Date), DateOnly.FromDateTime(home), today)
                    : FollowUp.NotKnown,
                sf?.AdmissionNo is > 0 && done && !lastOfStay.Contains(r.ReservationId));
        }).ToList();
        return new Loaded(cases, DateTime.Now);
    }

    private FollowUp Followed(IEnumerable<bool> planned, DateOnly since, DateOnly today)
    {
        var list = planned.ToList();
        return list.Contains(false) ? FollowUp.Unplanned : since.AddDays(_followUp) >= today ? FollowUp.Open : list.Count > 0 ? FollowUp.Planned : FollowUp.Nothing;
    }

    /// <summary>
    /// For each surgery done, whether the same patient was operated on again within the follow-up days. Planned: booked, or asked for on a
    /// request of its own, before the day of the first. Reservations of one surgery (the same main reservation) are not a return, nor is a
    /// second one the same day unless its times say it began after the first ended.
    /// </summary>
    private Dictionary<int, FollowUp> Returns(IReadOnlyList<PatientSurgeryRow> rows, DateOnly today)
    {
        var result = new Dictionary<int, FollowUp>();
        var done = rows.Where(r => OrBookService.IsDone(r.ActualEnd, r.ReservationStatus)).DistinctBy(r => r.ReservationId);
        foreach (var patient in done.GroupBy(r => (r.PatientType, r.PatientId)))
        {
            var list = patient.ToList();
            foreach (var first in list)
            {
                var ended = HisTime.Span(first.OperationDate, first.ActualStart, first.ActualEnd).End;
                var later = list.Where(r => r.ReservationId != first.ReservationId
                    && (r.MainReservationId ?? r.ReservationId) != (first.MainReservationId ?? first.ReservationId)
                    && (r.OperationDate.Date - first.OperationDate.Date).Days is var gap && gap >= 0 && gap <= _followUp
                    && (gap > 0 || HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).Start >= ended));
                result[first.ReservationId] = Followed(later.Select(r => r.BookedOn?.Date < first.OperationDate.Date
                    || (r.RequestNo != first.RequestNo && r.RequestDate?.Date < first.OperationDate.Date)), DateOnly.FromDateTime(first.OperationDate), today);
            }
        }
        return result;
    }

    private IReadOnlyList<Kpi> Measure(IReadOnlyList<Case> cases, string? reason, double openMinutes, DateOnly today)
    {
        var done = cases.Where(c => c.Done).ToList();
        var overruns = done.Where(c => c.Overrun is not null).Select(c => c.Overrun!.Value).ToList();
        var waits = done.Where(c => c.WaitDays is not null).Select(c => c.WaitDays!.Value).Order().ToList();
        var antibiotics = done.Where(c => c.AntibioticBefore is not null).ToList();
        var notGiven = done.Count(c => c.AntibioticNotGiven);
        var stays = done.Where(c => c.StayDays is not null).Select(c => c.StayDays!.Value).Order().ToList();
        var minutes = done.Where(c => c.Actual is not null).Select(c => c.Actual!.Value).ToList();
        var past = done.Where(c => c.Day < today).ToList();
        var used = past.Sum(c => c.Actual ?? 0);
        var cancelledCases = cases.Where(c => c.Cancelled && (reason is null || c.ReasonId == reason)).ToList();
        return
        [
            new("completed", "count", done.Count, done.Count, cases.Count, 0),
            Share("cancelled", cases.Count(c => c.Cancelled && (reason is null || c.ReasonId == reason)), cases.Count, 0),
            new("overrun", "minutes", overruns.Count == 0 ? null : Math.Round(overruns.Average(), 1), overruns.Count, overruns.Count, done.Count - overruns.Count),
            new("wait", "days", Median(waits), waits.Count, waits.Count, done.Count - waits.Count),
            Share("emergency", done.Count(c => c.Emergency), done.Count, 0),
            Share("antibiotic", antibiotics.Count(c => c.AntibioticBefore >= 0 && c.AntibioticBefore <= _antibioticWindow), antibiotics.Count,
                done.Count - antibiotics.Count - notGiven) with { Excluded = notGiven },
            Share("same-day-cancelled", cancelledCases.Count(c => c.SameDay is true), cases.Count, cancelledCases.Count(c => c.SameDay is null)),
            new("stay", "days", Median(stays), stays.Count, stays.Count, done.Count - stays.Count),
            new("theatre-use", "percent", openMinutes <= 0 ? null : Math.Round(100 * used / openMinutes, 1), (int)Math.Round(used / 60.0), (int)Math.Round(openMinutes / 60),
                past.Count(c => c.Actual is null)),
            Share("rescheduled", cases.Count(c => c.Rescheduled), cases.Count, 0),
            Follow("return-to-theatre", done, c => c.Return),
            Follow("readmission", done.Where(c => !c.EarlierInStay).ToList(), c => c.Readmission),
            new("hours", "hours", minutes.Count == 0 ? null : Math.Round(minutes.Sum() / 60.0, 1), minutes.Count, minutes.Count, done.Count - minutes.Count),
        ];
    }

    private static Kpi Follow(string id, IReadOnlyList<Case> done, Func<Case, FollowUp> of)
    {
        var known = done.Select(of).Where(f => f != FollowUp.NotKnown).ToList();
        return Share(id, known.Count(f => f == FollowUp.Unplanned), known.Count, done.Count - known.Count) with
        {
            Excluded = known.Count(f => f == FollowUp.Planned), Pending = known.Count(f => f == FollowUp.Open),
        };
    }

    private static Kpi Share(string id, int count, int of, int missing) =>
        new(id, "percent", of == 0 ? null : Math.Round(100.0 * count / of, 1), count, of, missing);

    private static double? Median(IReadOnlyList<int> sorted) =>
        sorted.Count == 0 ? null : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2.0;
}
