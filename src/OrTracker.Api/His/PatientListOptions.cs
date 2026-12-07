namespace OrTracker.Api.His;

/// <summary>
/// Settings of the patient list screen (issue #3): how long a wait at each stage is before it is coloured as a warning.
/// Defaults are in hours.
/// </summary>
public sealed class PatientListOptions
{
    /// <summary>Wait thresholds in hours, keyed by OR flow step id (Journey/OrFlow): how long a patient may wait on that step.</summary>
    public Dictionary<string, double> WaitThresholdHours { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["admission-request"] = 72,
        ["booking-request"] = 48,
        ["approval"] = 48,
        ["admitted"] = 48,
        ["or-scheduled"] = 48,
        ["anaesthesia-eval"] = 48,
        ["or-labs"] = 24,
        ["or-arrived"] = 4,
        ["or-started"] = 2,
        ["or-ended"] = 6,
        ["postop-note"] = 24,
    };
}
