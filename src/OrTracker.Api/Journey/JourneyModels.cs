namespace OrTracker.Api.Journey;

/// <summary>One surgical patient's detailed journey (issue #4).</summary>
public sealed record JourneyDto(
    JourneyHeader Header,
    IReadOnlyList<ComparisonRow> Comparison,
    IReadOnlyList<JourneyStep> Steps,
    DateTime GeneratedAt,
    JourneySettings Settings);

public sealed record JourneySettings(IReadOnlyList<string> ComparisonLabCodes);

public sealed record JourneyHeader(
    int ReservationId, int AdmissionRequestNo, int AdmissionNo, int PatientId, string? PatientName,
    string? Mrn, int? AgeYears, string? Sex, string? AdmissionNumber, string? Ward, string? Bed,
    string? Diagnosis, string? Procedures, string? Theatre, DateTime? OrDate,
    string? PrimarySurgeon, string? Anaesthetist, string? Asa, string? Priority, string? Allergies,
    DateTime? SurgeryStart, DateTime? SurgeryEnd);

/// <summary>Direction: up, down, flat or null when either side is missing. Highlight when out of range or change exceeds the threshold.</summary>
public sealed record ComparisonRow(
    string Kind, string Key, string Label, string? Unit,
    string? PreValue, DateTime? PreAt, string? PostValue, DateTime? PostAt,
    string? Change, string? Direction, bool Highlight, string? Detail);

/// <summary>
/// Status: done, pending or missing. Detail is free-form sections the UI expands. Warning: something that stops the patient going
/// ahead as planned (an unfit evaluation, a rejected approval, times out of order). AfterSurgery: a step after the OR flow.
/// </summary>
public sealed record JourneyStep(
    string Id, int Number, string Title, string Status, DateTime? When, string? Who, string? What,
    string? MissingMessage, IReadOnlyList<JourneySection> Sections)
{
    public string? Warning { get; init; }
    public bool AfterSurgery { get; init; }
    /// <summary>What happened inside the step, by time: the UI draws them as the step's own timeline.</summary>
    public IReadOnlyList<JourneyEvent> Events { get; init; } = [];
}

/// <summary>
/// One timed event inside a step. Planned: a time set ahead (expected admission, the surgery slot), not something that happened.
/// Note: something to look at (recorded long after it happened, done after surgery started). Section: the title of the step's section
/// that holds the event's detail, which the UI scrolls to.
/// </summary>
public sealed record JourneyEvent(DateTime At, string Label, string? Who = null, bool Planned = false, string? Note = null, string? Section = null);

public sealed record JourneySection(string Title, IReadOnlyList<JourneyField> Fields, IReadOnlyList<IReadOnlyDictionary<string, string?>>? Rows = null);

/// <summary>A label and its value. Tone "warn": the value needs a look (such as a surgery longer than its standard OR time).</summary>
public sealed record JourneyField(string Label, string? Value)
{
    public string? Tone { get; init; }
}
