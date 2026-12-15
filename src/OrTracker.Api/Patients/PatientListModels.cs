namespace OrTracker.Api.Patients;

/// <summary>The doctor's surgical patient list (issue #3).</summary>
public sealed record PatientListDto(
    DoctorRef Doctor, string From, string To, string Tab, DateTime GeneratedAt,
    PatientListSettings Settings, IReadOnlyList<string> Theatres, IReadOnlyList<PatientRow> Patients,
    int Total, int Page, int PageSize)
{
    /// <summary>The journey milestones of every patient that matches (before the stage filter); only when the list built every row (openFirst).</summary>
    public IReadOnlyList<JourneyMilestone>? Milestones { get; init; }

    /// <summary>The order of the rows: "open-first" (in-progress journeys first, every row built) or "date" (surgery order).</summary>
    public string? Order { get; init; }

    /// <summary>The period's cancelled surgeries, on the counts-only answer (not in Total).</summary>
    public int? Cancelled { get; init; }
}

/// <summary>
/// One tile of the dashboard's journey funnel: of the patients, how many reached the milestone, how many wait at it now and how
/// many are held up there (unfit, rejected by the insurer). <see cref="Stage"/> is the OR flow step to filter the list by (none for Planned).
/// </summary>
public sealed record JourneyMilestone(string Id, string Label, string? Stage, int Reached, int Waiting, int Held, int Total, string Hint)
{
    /// <summary>On the Planned and Claims tiles: the patients split in parts (where the surgery stands; where the claim stands).</summary>
    public IReadOnlyList<JourneyPhase>? Phases { get; init; }
}

/// <summary>A part of the Planned or Claims tile; <see cref="Id"/> is the list's phase or claim filter.</summary>
public sealed record JourneyPhase(string Id, string Label, int Count, string Hint);

public sealed record DoctorRef(int DoctorId, string Name);

public sealed record PatientListSettings(IReadOnlyDictionary<string, double> WaitThresholdHours);

public sealed record PatientRow(
    int ReservationId, int AdmissionRequestNo, int AdmissionNo, int PatientId, string? PatientName,
    string? Mrn, int? AgeYears, string? Sex, string? Procedures, string? Theatre,
    DateTime? OrDate, DateTime? OrTime, string? Priority, bool Emergency,
    IReadOnlyList<StageMarker> Stages, string? WaitingStep, string? WaitText,
    double? WaitHours, bool WaitWarning, string? CurrentStage)
{
    public PatientDetails? Details { get; init; }

    /// <summary>The status of each part of a merged step (OrFlow part ids: admission, booking, theatre), for the tiles that count one part.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyDictionary<string, string>? Parts { get; init; }

    /// <summary>The reservation was cancelled: only in the list of the Planned tile's cancelled part.</summary>
    public bool Cancelled { get; init; }

    /// <summary>Where the claim stands, for the Claims tile: cash, requested, approved or not-requested (<see cref="PatientListService.ClaimState"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Claim { get; init; } = "not-requested";
}

/// <summary>The details of a patient row that the journey header also shows (filled for the rows on the page).</summary>
public sealed record PatientDetails(string? Diagnosis, string? Ward, string? Bed, string? Surgeon, string? Anaesthetist, string? Asa,
    string? Allergies, DateTime? SurgeryStart, DateTime? SurgeryEnd);

/// <summary>Status: done, pending or missing. Warning: something that stops the patient going ahead as planned.</summary>
public sealed record StageMarker(string Id, string Label, string Status, DateTime? When, string? Who, string? Detail)
{
    public string? Warning { get; init; }
}
