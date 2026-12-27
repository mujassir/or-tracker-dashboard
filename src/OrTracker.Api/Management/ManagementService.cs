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
    IOptions<OrTracker.Api.Missed.MissedOptions> missed,
    TimeProvider? clock = null)
{
    private readonly DashboardOptions _o = options.Value;
    private readonly int _antibioticWindow = journey.Value.AntibioticWindowMinutes;

    private readonly int _followUp = Math.Clamp(options.Value.Management.FollowUpDays, 1, 90);

    private DateTime Now => (clock ?? TimeProvider.System).GetLocalNow().DateTime;

    private readonly TimeSpan _dayFrom = HisTime.Parse(options.Value.Management.NormalHoursFrom) ?? TimeSpan.FromHours(8);
    private readonly TimeSpan _dayTo = HisTime.Parse(options.Value.Management.NormalHoursTo) ?? TimeSpan.FromHours(16);
    private readonly HashSet<DayOfWeek> _weekend = options.Value.Management.WeekendDays.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Where(d => Enum.TryParse<DayOfWeek>(d, true, out _)).Select(d => Enum.Parse<DayOfWeek>(d, true)).ToHashSet();
    private readonly int _reportHours = Math.Clamp(options.Value.Management.ReportHours, 1, 24 * 30);

    private readonly int _requestDays = Math.Clamp(options.Value.Management.RequestDays, 1, 365);
    private const int LateBookingHours = 24;

    /// <summary>The ways the surgeries are split besides theatre, specialty and weekday, in the order of the page. Limited: only the ten largest are sent. Ordered: by id, not by size.</summary>
    private static readonly (string Id, bool Limited, bool Ordered)[] MixIds =
        [("payer", false, false), ("insurer", true, false), ("procedure", true, false), ("surgeon", true, false), ("anaesthesia", false, false), ("asa", false, false),
         ("hour", false, true), ("age", false, true), ("gender", false, false)];
    /// <summary>The mixes an admission request has too; the others belong to a surgery.</summary>
    private static readonly string[] RequestMixes = ["payer", "insurer", "surgeon", "age", "gender"];
    private static readonly (string Id, string Name)[] NotRecorded = [("none", "Not recorded")];

    private const int NoSpecialty = 0;
    public const string NoReason = "none";

    /// <summary>What followed a discharge. Open: nothing so far, and the follow-up days are not over. Planned: only what was planned before.</summary>
    private enum FollowUp { NotKnown, Nothing, Open, Planned, Unplanned }

    /// <summary>A reservation as the KPIs need it.</summary>
    private sealed record Case(DateOnly Day, int TheatreId, string Theatre, int SpecialtyId, string Specialty, bool Emergency, bool Cancelled, bool Done,
        string ReasonId, string Reason, int? Overrun, int? WaitDays, bool AntibioticNotGiven, int? AntibioticBefore,
        int? Actual, bool? SameDay, int? StayDays, FollowUp Readmission, bool EarlierInStay,
        bool? OutOfHours, Report Report, bool? Infected, int? BloodLoss,
        bool? Died, bool? AgainstAdvice, bool? PreAssessed, bool? Contacted, bool? LateBooking, bool? DayCase, Report Summary, int? AnaesthesiaLead,
        IReadOnlyDictionary<string, (string Id, string Name)[]> Tags);

    /// <summary>A surgical admission request, by the day it was made.</summary>
    private sealed record Ask(DateOnly Day, int SpecialtyId, bool Emergency, FollowUp Surgery, IReadOnlyDictionary<string, (string Id, string Name)[]> Tags);

    private enum Report { NotKnown, OnTime, Late, NotDue }

    private sealed record Loaded(IReadOnlyList<Case> Cases, IReadOnlyList<Ask> Requests, DateTime At);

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

        IEnumerable<Case> Rows(bool theatre = true, bool specialty = true, bool day = true, bool weekday = true, string? mix = null) => loaded.Cases.Where(c =>
            (!theatre || filter.Theatre is null || c.TheatreId == filter.Theatre)
            && (!specialty || filter.Specialty is null || c.SpecialtyId == filter.Specialty)
            && (filter.Emergency is null || c.Emergency == filter.Emergency)
            && (!weekday || filter.Weekday is null || (int)c.Day.DayOfWeek == filter.Weekday)
            && (filter.Mix is null || filter.Mix.All(m => m.Key == mix || c.Tags[m.Key].Any(t => t.Id == m.Value)))
            && (!day || step is not { } d || (c.Day >= d.From && c.Day <= d.To)));

        // A request has no theatre, procedure, anaesthesia, grade or hour: with one of those picked, the KPI of the requests does not apply.
        var asked = filter.Theatre is null && (filter.Mix is null || filter.Mix.Keys.All(RequestMixes.Contains)) ? loaded.Requests : [];
        IEnumerable<Ask> Asks(bool specialty = true, bool day = true, bool weekday = true) => asked.Where(a =>
            (!specialty || filter.Specialty is null || a.SpecialtyId == filter.Specialty)
            && (filter.Emergency is null || a.Emergency == filter.Emergency)
            && (!weekday || filter.Weekday is null || (int)a.Day.DayOfWeek == filter.Weekday)
            && (filter.Mix is null || filter.Mix.All(m => a.Tags[m.Key].Any(t => t.Id == m.Value)))
            && (!day || step is not { } d || (a.Day >= d.From && a.Day <= d.To)));

        IReadOnlyList<Kpi> Measured(IEnumerable<Case> rows, IEnumerable<Ask> asks) => Measure(rows.ToList(), asks.ToList(), filter.Reason);
        var trendAsks = Asks(day: false).ToList();
        var specialtyAsks = Asks(specialty: false).ToLookup(a => a.SpecialtyId);
        var weekdayAsks = Asks(weekday: false).ToLookup(a => a.Day.DayOfWeek);
        var trendRows = Rows(day: false).ToList();
        var all = Rows().ToList();
        return new ManagementView(
            Iso(from), Iso(to), loaded.At, size,
            new ManagementSettings(_antibioticWindow, _followUp, $"{_dayFrom:hh\\:mm} to {_dayTo:hh\\:mm}", string.Join(" or ", _weekend.Order()), _reportHours, _requestDays, Math.Max(1, _o.Management.MinimumCases), _o.Management.Targets),
            Measured(all, Asks()),
            steps.Select(x => new PeriodStep(Iso(x.From), Iso(x.To), Measured(trendRows.Where(c => c.Day >= x.From && c.Day <= x.To), trendAsks.Where(a => a.Day >= x.From && a.Day <= x.To)))).ToList(),
            Rows(theatre: false).GroupBy(c => c.TheatreId).Select(g => new KpiGroup(g.Key, g.First().Theatre, Measured(g, [])))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            Rows(specialty: false).GroupBy(c => c.SpecialtyId).Select(g => new KpiGroup(g.Key, g.First().Specialty, Measured(g, specialtyAsks[g.Key])))
                .OrderByDescending(Completed).ThenBy(g => g.Name).ToList(),
            all.Where(c => c.Cancelled).GroupBy(c => c.ReasonId).Select(g => new CancelReason(g.Key, g.First().Reason, g.Count()))
                .OrderByDescending(r => r.Count).ThenBy(r => r.Name).ToList(),
            Rows(weekday: false).GroupBy(c => c.Day.DayOfWeek).OrderBy(g => g.Key)
                .Select(g => new KpiGroup((int)g.Key, g.Key.ToString(), Measured(g, weekdayAsks[g.Key]))).ToList(),
            MixIds.Select(m =>
            {
                var items = Rows(mix: m.Id).Where(c => c.Done).SelectMany(c => c.Tags[m.Id]).GroupBy(t => t.Id)
                    .Select(g => new MixItem(g.Key, g.First().Name, g.Count()))
                    .OrderByDescending(i => m.Ordered ? 0 : i.Count).ThenBy(i => m.Ordered ? i.Id : i.Name, StringComparer.Ordinal).ToList();
                var picked = filter.Mix?.GetValueOrDefault(m.Id);
                return new Mix(m.Id, m.Limited ? items.Where((x, i) => i < 10 || x.Id == picked).ToList() : items);
            }).ToList(),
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
        var (start, end) = (from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var rowsT = q.ReservationsAsync(start, end, ct);
        var readmissionsT = q.ReadmissionsAsync(start, end, _followUp, ct);
        var specialtiesT = q.SpecialtiesAsync(ct);
        var safetyT = q.SafetyAsync(start, end, ct);
        var proceduresT = q.ProceduresAsync(start, end, ct);
        var requestsT = q.RequestsAsync(start, end, missed.Value.SurgicalAdmissionTypes, ct);
        await Task.WhenAll(rowsT, specialtiesT, safetyT, readmissionsT, proceduresT, requestsT);
        var companies = (await q.CompaniesAsync(rowsT.Result.Select(r => r.CompanyId).Concat(requestsT.Result.Select(r => r.CompanyId)).OfType<int>().Where(i => i > 0).Distinct().ToList(), ct))
            .GroupBy(c => c.CompanyId).ToDictionary(g => g.Key, g => g.First().Name);
        // The surgical procedures only, or all of them on a reservation with none, as on the other pages.
        var procedures = proceduresT.Result.GroupBy(p => p.ReservationId).ToDictionary(g => g.Key, g => g.Any(p => p.Surgical) ? g.Where(p => p.Surgical).ToList() : g.ToList());
        var safety = safetyT.Result.GroupBy(s => s.ReservationId).ToDictionary(g => g.Key, g => g.First());
        var specialties = specialtiesT.Result.GroupBy(s => s.DoctorId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.SpecialtyId).First());
        var rows = rowsT.Result.DistinctBy(r => r.ReservationId).ToList();

        var now = Now;
        var today = DateOnly.FromDateTime(now);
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
            var anaesthesia = HisTime.At(r.OperationDate, r.AnaesthesiaStart) ?? HisTime.Clock(sf?.AnaesthesiaStart);
            var starts = incision ?? HisTime.At(r.OperationDate, r.TimeStart);
            var stayed = lastOfStay.Contains(r.ReservationId) ? sf : null;
            var wentHome = stayed?.DischargeDate;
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
                lastOfStay.Contains(r.ReservationId) && sf?.DischargeDate is { } home && home.Date >= r.OperationDate.Date
                    ? Followed(readmissions[sf.AdmissionNo!.Value].Select(a => a.RequestDate is { } asked && asked.Date < home.Date), DateOnly.FromDateTime(home), today)
                    : FollowUp.NotKnown,
                sf?.AdmissionNo is > 0 && done && !lastOfStay.Contains(r.ReservationId),
                !done ? null : _weekend.Contains(r.OperationDate.DayOfWeek) ? true : incision is { } began ? began.TimeOfDay < _dayFrom || began.TimeOfDay >= _dayTo : null,
                done ? Reported(sf?.ReportedOn, HisTime.Span(r.OperationDate, r.ActualStart, r.ActualEnd).End, now) : Report.NotKnown,
                done ? sf?.Infected : null,
                done ? SurgeryNotes.BloodLossMl(sf?.BloodLoss) ?? (sf?.NursingBloodLoss is > 0 and <= 20_000 and { } ml ? (int)Math.Round(ml) : null) : null,
                stayed?.Died,
                stayed?.AgainstAdvice,
                done && !r.Emergency && sf?.EvaluatedOn is { } seen ? seen.Date < r.OperationDate.Date : null,
                done && r.HasRequest ? sf?.ContactedOn is { } told && told.Date <= r.OperationDate.Date : null,
                done && !r.Emergency && r.BookedOn is { } asked && starts is { } planned ? (planned - asked).TotalHours < LateBookingHours : null,
                wentHome is { } out1 && stayed?.AdmissionDate is { } in1 ? in1.Date == out1.Date : null,
                // A discharge with no time of day is taken as the end of that day.
                wentHome is { } out2 ? Reported(stayed?.SummaryOn, HisTime.Clock(out2) ?? out2.Date.AddDays(1), now) : Report.NotKnown,
                done && anaesthesia is { } asleep && incision is { } first && first >= asleep && first - asleep <= TimeSpan.FromHours(4) ? (int)(first - asleep).TotalMinutes : null,
                new Dictionary<string, (string, string)[]>(Person(r.HasRequest, r.CompanyId, r.Gender, r.DateOfBirth, r.OperationDate))
                {
                    ["hour"] = incision is { } h ? [($"{h.Hour:00}", $"{h.Hour:00}:00")] : NotRecorded,
                    ["anaesthesia"] = r.AnesthesiaType is not > 0 ? NotRecorded : [(r.AnesthesiaType.Value.ToString(CultureInfo.InvariantCulture), AnaesthesiaName(r.AnesthesiaType.Value))],
                    ["asa"] = string.IsNullOrWhiteSpace(r.Asa) ? NotRecorded : [(r.Asa.Trim(), $"ASA {r.Asa.Trim()}")],
                    ["surgeon"] = r.SurgeonId is not > 0 ? NotRecorded : [(r.SurgeonId.Value.ToString(CultureInfo.InvariantCulture), r.Surgeon ?? $"Doctor {r.SurgeonId}")],
                    ["procedure"] = procedures.GetValueOrDefault(r.ReservationId) is { } ps ? ps.DistinctBy(p => p.ProcedureId).Select(p => (p.ProcedureId, p.Name ?? p.ProcedureId)).ToArray() : NotRecorded,
                });
        }).ToList();
        var requests = requestsT.Result.GroupBy(r => r.RequestNo).Select(g =>
        {
            var r = g.First();
            var days = g.Where(o => o.OperationDate is not null && OrBookService.IsDone(o.ActualEnd, o.ReservationStatus)).Select(o => (o.OperationDate!.Value.Date - r.RequestDate.Date).Days);
            return new Ask(DateOnly.FromDateTime(r.RequestDate), r.DoctorId is { } id && specialties.TryGetValue(id, out var sp) ? sp.SpecialtyId : NoSpecialty, r.Emergency,
                days.Any(d => d <= _requestDays) ? FollowUp.Unplanned : DateOnly.FromDateTime(r.RequestDate).AddDays(_requestDays) >= today ? FollowUp.Open : FollowUp.Nothing,
                new Dictionary<string, (string, string)[]>(Person(true, r.CompanyId, r.Gender, r.DateOfBirth, r.RequestDate))
                {
                    ["surgeon"] = r.DoctorId is not > 0 ? NotRecorded : [(r.DoctorId.Value.ToString(CultureInfo.InvariantCulture), r.Doctor ?? $"Doctor {r.DoctorId}")],
                });
        }).ToList();
        return new Loaded(cases, requests, DateTime.Now);

        // What a surgery and a request both say of the patient and the payer. A cash patient has no insurer: not in that graph at all.
        Dictionary<string, (string, string)[]> Person(bool hasRequest, int? company, byte? gender, DateTime? born, DateTime on) => new()
        {
            ["payer"] = !hasRequest ? NotRecorded : company is > 0 ? [("insured", "Insured")] : [("cash", "Cash")],
            ["insurer"] = company is > 0 and { } c ? [(c.ToString(CultureInfo.InvariantCulture), companies.GetValueOrDefault(c) ?? $"Company {c}")] : [],
            ["gender"] = gender switch { 1 => [("1", "Male")], 2 => [("2", "Female")], _ => NotRecorded },
            ["age"] = born is not { } b || b.Date > on.Date ? NotRecorded : [AgeBand(b.Date, on.Date)],
        };
    }

    private static (string Id, string Name) AgeBand(DateTime born, DateTime on)
    {
        var age = on.Year - born.Year - (on.Date < born.AddYears(on.Year - born.Year) ? 1 : 0);
        return age switch { < 18 => ("00", "Under 18"), < 40 => ("18", "18 to 39"), < 65 => ("40", "40 to 64"), _ => ("65", "65 and over") };
    }

    private string AnaesthesiaName(int type) =>
        journey.Value.AnesthesiaTypes.TryGetValue(type, out var l) ? l : _o.AnesthesiaTypes.TryGetValue(type, out var l2) ? l2 : $"Type {type}";

    /// <summary>With no report, late once the hours are over. With no end of surgery it cannot be judged.</summary>
    private Report Reported(DateTime? at, DateTime? ended, DateTime now) =>
        ended is not { } e ? Report.NotKnown
        : (at ?? now) <= e.AddHours(_reportHours) ? (at is null ? Report.NotDue : Report.OnTime) : Report.Late;

    private FollowUp Followed(IEnumerable<bool> planned, DateOnly since, DateOnly today)
    {
        var list = planned.ToList();
        return list.Contains(false) ? FollowUp.Unplanned : since.AddDays(_followUp) >= today ? FollowUp.Open : list.Count > 0 ? FollowUp.Planned : FollowUp.Nothing;
    }

    private IReadOnlyList<Kpi> Measure(IReadOnlyList<Case> cases, IReadOnlyList<Ask> requests, string? reason)
    {
        var done = cases.Where(c => c.Done).ToList();
        var overruns = done.Where(c => c.Overrun is not null).Select(c => c.Overrun!.Value).ToList();
        var waits = done.Where(c => c.WaitDays is not null).Select(c => c.WaitDays!.Value).Order().ToList();
        var antibiotics = done.Where(c => c.AntibioticBefore is not null).ToList();
        var notGiven = done.Count(c => c.AntibioticNotGiven);
        var stays = done.Where(c => c.StayDays is not null).Select(c => c.StayDays!.Value).Order().ToList();
        var minutes = done.Where(c => c.Actual is not null).Select(c => c.Actual!.Value).ToList();
        var cancelledCases = cases.Where(c => c.Cancelled && (reason is null || c.ReasonId == reason)).ToList();
        var bloodLoss = done.Where(c => c.BloodLoss is not null).Select(c => c.BloodLoss!.Value).Order().ToList();
        var stayed = done.Where(c => !c.EarlierInStay).ToList();
        var planned = done.Where(c => !c.Emergency).ToList();
        var leads = done.Where(c => c.AnaesthesiaLead is not null).Select(c => c.AnaesthesiaLead!.Value).Order().ToList();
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
            Follow("readmission", stayed, c => c.Readmission),
            YesNo("out-of-hours", done, c => c.OutOfHours),
            Written("report-on-time", done, c => c.Report),
            YesNo("infection", done, c => c.Infected),
            new("blood-loss", "ml", Median(bloodLoss), bloodLoss.Count, bloodLoss.Count, done.Count - bloodLoss.Count),
            YesNo("deaths", stayed, c => c.Died),
            YesNo("against-advice", stayed, c => c.AgainstAdvice),
            Share("reach-surgery", requests.Count(a => a.Surgery == FollowUp.Unplanned), requests.Count, 0) with { Pending = requests.Count(a => a.Surgery == FollowUp.Open) },
            YesNo("pre-assessed", planned, c => c.PreAssessed) with { Excluded = done.Count - planned.Count },
            YesNo("contacted", done, c => c.Contacted),
            YesNo("late-booking", planned, c => c.LateBooking) with { Excluded = done.Count - planned.Count },
            YesNo("day-case", stayed, c => c.DayCase),
            Written("summary-on-time", stayed, c => c.Summary),
            new("anaesthesia-lead", "minutes", Median(leads), leads.Count, leads.Count, done.Count - leads.Count),
            new("hours", "hours", minutes.Count == 0 ? null : Math.Round(minutes.Sum() / 60.0, 1), minutes.Count, minutes.Count, done.Count - minutes.Count),
        ];
    }

    private static Kpi Written(string id, IReadOnlyList<Case> of, Func<Case, Report> report)
    {
        var (onTime, late, notDue) = (of.Count(c => report(c) == Report.OnTime), of.Count(c => report(c) == Report.Late), of.Count(c => report(c) == Report.NotDue));
        return Share(id, onTime, onTime + late, of.Count - onTime - late - notDue) with { Excluded = notDue };
    }

    private static Kpi YesNo(string id, IReadOnlyList<Case> done, Func<Case, bool?> of)
    {
        var known = done.Select(of).Where(x => x is not null).ToList();
        return Share(id, known.Count(x => x is true), known.Count, done.Count - known.Count);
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
