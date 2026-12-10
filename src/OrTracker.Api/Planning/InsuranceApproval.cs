namespace OrTracker.Api.Planning;

/// <summary>Settings of the surgery planning board (section "Planning").</summary>
public sealed class PlanningOptions
{
    /// <summary>Surgery requests made this many days back or less are on the board while they are open.</summary>
    public int LookbackDays { get; set; } = 90;

    /// <summary>An approval waiting on the insurer this many days or more is flagged.</summary>
    public int InsurerWaitWarnDays { get; set; } = 3;

    /// <summary>A case that is not ready this many days or less before its surgery date is flagged.</summary>
    public int NotReadyWarnDays { get; set; } = 2;

    /// <summary>
    /// HIS_ApprovalMain.Status codes, when a hospital wants to fix their meaning. A code not listed here is read from its HIS label
    /// (STP_Parameter group 4, type 2, through fn_GetParameterDescription), then from the codes HIS's own code uses
    /// (9 approved, 8 partly approved, 10 disapproved, 59 further details requested, 4 cancelled).
    /// </summary>
    public int[] ApprovedStatuses { get; set; } = [];
    public int[] PartialStatuses { get; set; } = [];
    public int[] RejectedStatuses { get; set; } = [];
    public int[] InfoRequestedStatuses { get; set; } = [];
    public int[] CancelledStatuses { get; set; } = [];
}

/// <summary>Where an insurance approval stands.</summary>
public enum ApprovalKind { Pending, InfoRequested, Approved, Partial, Rejected, Cancelled }

/// <summary>Reads an insurance approval's status (HIS_ApprovalMain.Status and its HIS label).</summary>
public static class InsuranceApproval
{
    public static ApprovalKind Classify(int? code, string? label, PlanningOptions o)
    {
        if (code is { } c)
        {
            if (o.CancelledStatuses.Contains(c)) return ApprovalKind.Cancelled;
            if (o.RejectedStatuses.Contains(c)) return ApprovalKind.Rejected;
            if (o.PartialStatuses.Contains(c)) return ApprovalKind.Partial;
            if (o.ApprovedStatuses.Contains(c)) return ApprovalKind.Approved;
            if (o.InfoRequestedStatuses.Contains(c)) return ApprovalKind.InfoRequested;
        }
        var l = (label ?? "").Trim().ToLowerInvariant();
        if (l.Length > 0)
        {
            if (l.Contains("cancel")) return ApprovalKind.Cancelled;
            if (l.Contains("partial")) return ApprovalKind.Partial;
            if (l.Contains("disapprov") || l.Contains("reject") || l.Contains("denied") || l.Contains("declin") || l.Contains("not approved"))
                return ApprovalKind.Rejected;
            if (l.Contains("further") || l.Contains("more info") || l.Contains("information") || l.Contains("detail"))
                return ApprovalKind.InfoRequested;
            if (l.Contains("approv")) return ApprovalKind.Approved;
        }
        return code switch
        {
            9 => ApprovalKind.Approved,
            8 => ApprovalKind.Partial,
            10 => ApprovalKind.Rejected,
            59 => ApprovalKind.InfoRequested,
            4 => ApprovalKind.Cancelled,
            _ => ApprovalKind.Pending,
        };
    }

    /// <summary>A short label for a kind, used when HIS has none.</summary>
    public static string Text(ApprovalKind k) => k switch
    {
        ApprovalKind.Approved => "Approved",
        ApprovalKind.Partial => "Partly approved",
        ApprovalKind.Rejected => "Rejected",
        ApprovalKind.InfoRequested => "Further information requested",
        ApprovalKind.Cancelled => "Cancelled",
        _ => "Awaiting insurer",
    };
}
