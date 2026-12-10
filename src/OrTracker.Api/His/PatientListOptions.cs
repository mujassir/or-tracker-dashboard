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
        ["admission-request"] = 72,  // to schedule the procedure (OT booking request)
        ["coordinator"] = 72,        // insurer, labs and radiology, anaesthesia appointment
        ["anaesthesia-eval"] = 48,
        ["admitted"] = 24,           // general consent
        ["booking-confirmed"] = 48,
        ["or-reception"] = 4,
        ["holding"] = 2,
        ["intra-op"] = 6,
        ["recovery"] = 3,
        ["ward-handover"] = 24,
    };
}
