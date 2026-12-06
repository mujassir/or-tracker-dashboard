namespace OrTracker.Api.His;

/// <summary>
/// Settings of the patient list screen (issue #3): how long a wait at each stage is before it is coloured as a warning.
/// Defaults are in hours.
/// </summary>
public sealed class PatientListOptions
{
    /// <summary>Wait thresholds in hours, keyed by stage id (request, labs, vitals, booking, anaesthesia, surgery, postop-vitals, postop-labs).</summary>
    public Dictionary<string, double> WaitThresholdHours { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["request"] = 72,
        ["labs"] = 24,
        ["vitals"] = 12,
        ["booking"] = 48,
        ["anaesthesia"] = 6,
        ["surgery"] = 4,
        ["postop-vitals"] = 4,
        ["postop-labs"] = 24,
    };
}
