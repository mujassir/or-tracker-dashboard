namespace OrTracker.Api.His;

/// <summary>
/// Settings of the patient list screen (issue #3): how long a wait at each stage is before it is coloured as a warning.
/// Defaults are in hours.
/// </summary>
public sealed class PatientListOptions
{
    /// <summary>
    /// How long a list built with every patient's strip (the dashboard: open-first, a tile or phase filter) is kept, in seconds, so
    /// tile clicks and pages do not read HIS again. HIS changes show after this at the latest. 0 reads HIS on every request.
    /// </summary>
    public int CacheSeconds { get; set; } = 60;

    /// <summary>
    /// Reservations per read of the patients' details (the stage strips): on a real HIS each one costs about a second, so one read of
    /// every patient of a busy doctor runs past the command timeout. Smaller reads, <see cref="DetailsBatchesAtOnce"/> at a time.
    /// </summary>
    public int DetailsBatchSize { get; set; } = 5;

    /// <summary>Detail reads run at the same time (more loads HIS more, for little gain).</summary>
    public int DetailsBatchesAtOnce { get; set; } = 3;

    /// <summary>Wait thresholds in hours, keyed by OR flow step id (Journey/OrFlow): how long a patient may wait on that step.</summary>
    public Dictionary<string, double> WaitThresholdHours { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["admission-request"] = 72,  // to schedule the procedure (OT booking request)
        ["coordinator"] = 72,        // insurer, labs and radiology, anaesthesia appointment
        ["anaesthesia-eval"] = 48,
        ["admission-booking"] = 48,  // admission with the general consent, OR reservation confirmed
        ["or-reception"] = 4,
        ["holding"] = 2,
        ["or"] = 9,                  // theatre and recovery
        ["ward-handover"] = 24,
    };
}
