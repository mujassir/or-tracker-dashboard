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

/// <summary>Status: recorded or missing. Detail is free-form sections the UI expands.</summary>
public sealed record JourneyStep(
    string Id, int Number, string Title, string Status, DateTime? When, string? Who, string? What,
    string? MissingMessage, IReadOnlyList<JourneySection> Sections);

public sealed record JourneySection(string Title, IReadOnlyList<JourneyField> Fields, IReadOnlyList<IReadOnlyDictionary<string, string?>>? Rows = null);

public sealed record JourneyField(string Label, string? Value);
