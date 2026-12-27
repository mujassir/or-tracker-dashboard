namespace OrTracker.Api.Management;

/// <summary>
/// One KPI over some reservations. Value: percent (0 to 100), minutes, days or a count, by <see cref="Unit"/>; null when there is nothing
/// to measure. Count of Cases: the numbers behind a percentage. Missing: cases left out because HIS lacks a time or date.
/// Excluded: cases the KPI does not judge (an antibiotic recorded as not given: HIS does not say whether one was needed) or does not count
/// (an admission planned beforehand). Pending: cases whose follow-up days are not over, so the value can still rise.
/// </summary>
public sealed record Kpi(string Id, string Unit, double? Value, int Count, int Cases, int Missing, int Excluded = 0, int Pending = 0);

/// <summary>The KPIs of one step of the period: From and To are the days it covers, cut to the period.</summary>
public sealed record PeriodStep(string From, string To, IReadOnlyList<Kpi> Kpis);

/// <summary>The KPIs of one theatre or specialty.</summary>
public sealed record KpiGroup(int Id, string Name, IReadOnlyList<Kpi> Kpis);

/// <summary>The surgeries done, by payer, insurer, procedure, surgeon, start hour and the like: of the long lists, the ten largest and the one picked.</summary>
public sealed record Mix(string Id, IReadOnlyList<MixItem> Items);
public sealed record MixItem(string Id, string Name, int Count);

public sealed record CancelReason(string Id, string Name, int Count);

public sealed record FilterOption(int Id, string Name);

public sealed record ManagementSettings(int AntibioticWindowMinutes, int FollowUpDays, string NormalHours, string Weekend, int ReportHours, int RequestDays, int MinimumCases, IReadOnlyDictionary<string, double> Targets);

/// <summary>
/// What the user picked. Weekday: 0 Sunday to 6 Saturday. Step: the first day of a step of the period. Reason narrows the cancellations only: the other KPIs have no
/// cancelled cases to narrow. Mix: the item picked of each <see cref="Management.Mix"/>, by its id.
/// </summary>
public sealed record ManagementFilter(int? Theatre = null, int? Specialty = null, bool? Emergency = null, string? Reason = null, DateOnly? Step = null, int? Weekday = null,
    IReadOnlyDictionary<string, string>? Mix = null);

/// <summary>
/// The Management page: totals only. Each graph leaves out its own filter (the theatre graph shows every theatre, the picked one marked), so
/// another bar can be picked; the KPIs follow every filter.
/// </summary>
public sealed record ManagementView(string From, string To, DateTime GeneratedAt, string StepSize, ManagementSettings Settings,
    IReadOnlyList<Kpi> Kpis, IReadOnlyList<PeriodStep> Trend, IReadOnlyList<KpiGroup> Theatres, IReadOnlyList<KpiGroup> Specialties,
    IReadOnlyList<CancelReason> Reasons, IReadOnlyList<KpiGroup> Weekdays, IReadOnlyList<Mix> Mixes, IReadOnlyList<FilterOption> TheatreOptions, IReadOnlyList<FilterOption> SpecialtyOptions);
