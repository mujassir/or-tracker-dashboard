namespace OrTracker.Api.His;

/// <summary>
/// Settings of the detailed journey screen (issue #4). They live in the app's settings because HIS does not hold them.
/// </summary>
public sealed class JourneyOptions
{
    /// <summary>
    /// Lab test codes (LAB_TestMain.TestCode) shown in the pre-op vs post-op comparison panel, in display order.
    /// </summary>
    public string[] ComparisonLabCodes { get; set; } = ["HB", "WBC", "PLT", "CREAT", "UREA", "NA", "K", "GLU"];

    /// <summary>
    /// Absolute change that marks a lab comparison as noteworthy (keyed by TestCode, same units as the result).
    /// A code missing here still shows its change, but is not highlighted for magnitude alone.
    /// </summary>
    public Dictionary<string, double> LabChangeThresholds { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HB"] = 2.0,
        ["WBC"] = 3.0,
        ["PLT"] = 50,
        ["CREAT"] = 20,
        ["UREA"] = 3,
        ["NA"] = 5,
        ["K"] = 0.5,
        ["GLU"] = 2.0,
    };

    /// <summary>Absolute change that marks a vitals comparison as noteworthy.</summary>
    public Dictionary<string, double> VitalChangeThresholds { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["systolic"] = 20,
        ["diastolic"] = 15,
        ["pulse"] = 20,
        ["temperature"] = 1.0,
        ["spo2"] = 3,
        ["hews"] = 2,
    };

    /// <summary>Labels of INP_OTReservation.AnesthesiaType (shared with the dashboard when configured there).</summary>
    public Dictionary<int, string> AnesthesiaTypes { get; set; } = [];

    /// <summary>The Aldrete score at or above which the patient meets the discharge criteria from recovery (the Operation Room step).</summary>
    public int AldreteDischargeMin { get; set; } = 9;

    /// <summary>
    /// Names of the Aldrete criteria by INP_RecoveryRoomAldreteScore.ScoreTypeID (each scored 0–2). The default is the modified
    /// Aldrete score's usual order; HIS names them on its screen, not in a table, so confirm the order with the HIS team.
    /// </summary>
    public Dictionary<int, string> AldreteCriteria { get; set; } = new()
    {
        [1] = "Activity", [2] = "Respiration", [3] = "Circulation (BP)", [4] = "Consciousness", [5] = "Oxygen saturation",
    };

    /// <summary>
    /// HIS_PreOperativeCheckList.LineItemID of the patient identity check (wristband / ID verified) at OR reception (step 6).
    /// Empty: the step shows the checklist without naming an ID check.
    /// </summary>
    public int[] IdVerificationItemIds { get; set; } = [];

    /// <summary>EMR_ConsentFormLog.ConsentID of the general (admission) consent (step 4). The admission's consent flag is used as well.</summary>
    public int[] GeneralConsentIds { get; set; } = [];

    /// <summary>How many days before the admission request radiology counts as pre-op (step 2).</summary>
    public int RadiologyLookbackDays { get; set; } = 30;

    /// <summary>The pre-op antibiotic should be given at most this many minutes before incision (step 6, Holding).</summary>
    public int AntibioticWindowMinutes { get; set; } = 60;
}
