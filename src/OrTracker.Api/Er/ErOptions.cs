namespace OrTracker.Api.Er;

/// <summary>Settings of the ER module (section "Er"). Codes and wording differ per hospital: confirm them with the HIS team.</summary>
public sealed class ErOptions
{
    /// <summary>Minutes from arrival to the first doctor, by triage level (1 to 5). The CTAS targets; level 1 is "immediately", given a few minutes to be recorded.</summary>
    public Dictionary<string, int> DoctorMinutes { get; set; } = new() { ["1"] = 5, ["2"] = 15, ["3"] = 30, ["4"] = 60, ["5"] = 120 };

    /// <summary>Targets of the other waits, in minutes: arrival to triage, order to result, consult asked to answered, decision to admit to leaving the ER.</summary>
    public int TriageMinutes { get; set; } = 10;
    public int ResultsMinutes { get; set; } = 120;
    public int ConsultMinutes { get; set; } = 60;
    public int BoardingMinutes { get; set; } = 240;

    /// <summary>A wait past this share of its target is amber.</summary>
    public int AmberPercent { get; set; } = 75;

    /// <summary>The board asks again this often, and HIS is read at most this often for everyone together.</summary>
    public int RefreshSeconds { get; set; } = 60;

    /// <summary>A visit still open in HIS after this many hours is taken as never closed, and is not on the board.</summary>
    public int BoardMaxHours { get; set; } = 72;

    /// <summary>INP_ERAssessment.Status: in the ER (2, as HIS's own ER lists read it), and cancelled or deleted.</summary>
    public int ActiveStatus { get; set; } = 2;
    public int[] CancelledStatuses { get; set; } = []; // empty: 4 and 5, as in HIS's other tables
    public int[] Cancelled => CancelledStatuses.Length > 0 ? CancelledStatuses : [4, 5];

    /// <summary>An emergency admission request this many hours after the visit was closed still belongs to it.</summary>
    public int RequestLinkHours { get; set; } = 4;

    /// <summary>An OR arrival this many hours after the visit was closed is another matter, such as a surgery weeks later, and not where the patient went from the ER.</summary>
    public int OrAfterHours { get; set; } = 24;
    /// <summary>A nurse's handover received this shortly before the OR arrival was the handover on the way to the OR, not a stay on a ward.</summary>
    public int OrHandoverMinutes { get; set; } = 60;

    /// <summary>A visit within this many hours after going home counts as a return.</summary>
    public int ReturnHours { get; set; } = 72;

    /// <summary>A median or percentage from fewer cases is not shown as a figure.</summary>
    public int MinimumCases { get; set; } = 5;

    /// <summary>Targets drawn on the KPI page, by KPI id, such as "seen-in-target": 90. None by default.</summary>
    public Dictionary<string, double> Targets { get; set; } = [];

    public int? DoctorTarget(int? level) => level is { } l && DoctorMinutes.TryGetValue(l.ToString(System.Globalization.CultureInfo.InvariantCulture), out var m) ? m : null;
}
