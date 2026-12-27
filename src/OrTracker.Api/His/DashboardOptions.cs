namespace OrTracker.Api.His;

/// <summary>
/// Settings of the doctor dashboard (issue #1). They live in the app's settings because HIS does not hold them:
/// the app has no database of its own.
/// </summary>
public sealed class DashboardOptions
{
    /// <summary>A post-op HEWS score at or above this needs the doctor's attention.</summary>
    public int HewsThreshold { get; set; } = 5;

    /// <summary>A surgery that starts more than this many minutes after the planned start counts as a late start.</summary>
    public int LateStartMinutes { get; set; } = 15;

    /// <summary>
    /// A booking or surgery longer than its procedures' standard OR time (HIS's needed time) by more than this many minutes is shown as
    /// over standard: the OR Book's booked slot, the journey's surgery time. 20 unless Dashboard:OrStandardToleranceMinutes is set
    /// (0: any minute over).
    /// </summary>
    public int OrStandardToleranceMinutes { get; set; } = 20;

    /// <summary>"Needs my attention" looks at surgeries starting within this many hours.</summary>
    public int SurgeryWindowHours { get; set; } = 24;

    /// <summary>Results and booking requests older than this many days are no longer listed under "Needs my attention".</summary>
    public int AttentionLookbackDays { get; set; } = 14;

    /// <summary>The post-op recovery trend covers this many hours after the end of surgery.</summary>
    public int RecoveryHours { get; set; } = 72;

    /// <summary>
    /// A cancel or reschedule reason with a word that starts with one of these counts as caused by missing pre-op work.
    /// The reason texts come from HIS (STP_Parameter); they are matched without regard to case.
    /// </summary>
    public string[] PreOpReasonKeywords { get; set; } =
        ["lab", "anaesth", "anesth", "consent", "checklist", "pre-op", "preop", "pre op", "investigation", "payment", "approval"];

    /// <summary>
    /// Labels of INP_OTReservation.AnesthesiaType. HIS does not give them (to confirm with the HIS team), so a code
    /// without a label here shows as "Type n".
    /// </summary>
    public Dictionary<int, string> AnesthesiaTypes { get; set; } = [];

    /// <summary>The Management page (Dashboard:Management). It also uses LateStartMinutes.</summary>
    public ManagementOptions Management { get; set; } = new();
}

/// <summary>Settings of the Management page. Every one has a default, as the server's own settings may not have the section.</summary>
public sealed class ManagementOptions
{
    /// <summary>The period's reservations are kept this many minutes for everyone, so filters do not read HIS again. 0: not kept; 60 at most.</summary>
    public int CacheMinutes { get; set; } = 10;

    /// <summary>With fewer cases than this a percentage, average or median is not shown as a headline: the numbers behind it are.</summary>
    public int MinimumCases { get; set; } = 10;

    /// <summary>A gap between two surgeries of a theatre longer than this is time with nothing planned, not a turnover: left out.</summary>
    public int TurnoverMaxMinutes { get; set; } = 120;

    /// <summary>
    /// Targets by KPI id, drawn on its graph: first-case-on-time, cancelled, same-day-cancelled, antibiotic, who-sign-in, recovery (percent),
    /// turnover (minutes), wait, stay (days). None until management agrees them.
    /// </summary>
    public Dictionary<string, double> Targets { get; set; } = [];
}
