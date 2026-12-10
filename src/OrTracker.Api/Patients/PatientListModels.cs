namespace OrTracker.Api.Patients;

/// <summary>The doctor's surgical patient list (issue #3).</summary>
public sealed record PatientListDto(
    DoctorRef Doctor, string From, string To, string Tab, DateTime GeneratedAt,
    PatientListSettings Settings, IReadOnlyList<string> Theatres, IReadOnlyList<PatientRow> Patients,
    int Total, int Page, int PageSize);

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
}

/// <summary>The details of a patient row that the journey header also shows (filled for the rows on the page).</summary>
public sealed record PatientDetails(string? Diagnosis, string? Ward, string? Bed, string? Surgeon, string? Anaesthetist, string? Asa,
    string? Allergies, DateTime? SurgeryStart, DateTime? SurgeryEnd);

/// <summary>Status: done, pending or missing. Warning: something that stops the patient going ahead as planned.</summary>
public sealed record StageMarker(string Id, string Label, string Status, DateTime? When, string? Who, string? Detail)
{
    public string? Warning { get; init; }
}
