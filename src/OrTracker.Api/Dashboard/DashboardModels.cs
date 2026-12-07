namespace OrTracker.Api.Dashboard;

/// <summary>What the doctor dashboard shows (issue #1). Every time, person and value comes from a HIS record; nothing is stored by the app.</summary>
public sealed record DashboardDto(
    DoctorRef Doctor, string From, string To, DateTime GeneratedAt, DashboardSettings Settings,
    AttentionSection Attention, IReadOnlyList<RecoveryPatient> Recovery, IReadOnlyList<SurgeryCard> Surgeries,
    DisruptionSection Disruptions, OrTimeSection OrTime);

public sealed record DoctorRef(int DoctorId, string Name);

/// <summary>The thresholds in use, so the screen can say what "above the threshold" means.</summary>
public sealed record DashboardSettings(int HewsThreshold, int LateStartMinutes, int SurgeryWindowHours, int RecoveryHours, int AttentionLookbackDays);

// ── 1. Needs my attention ──

/// <summary>Kind: labs, readiness, booking or hews. Urgency: critical, high or normal.</summary>
public sealed record AttentionItem(
    string Kind, string Urgency, string Title, string Detail, int PatientId, string? PatientName,
    int? ReservationId, int? AdmissionNo, int? BookingNo, DateTime? At);

public sealed record AttentionSection(IReadOnlyList<AttentionItem> Items, int Critical, int High, int Normal);

// ── 2. Post-op recovery trend ──

public sealed record RecoveryPoint(DateTime At, int? Systolic, int? Diastolic, int? Pulse, double? Temperature, int? Spo2, int? Hews);

/// <summary>Alert: "above" (HEWS at or over the threshold), "rising", or null.</summary>
public sealed record RecoveryPatient(
    int ReservationId, int AdmissionNo, int PatientId, string? PatientName, string? Procedures,
    DateTime SurgeryEnd, double HoursSinceSurgery, int? LatestHews, string? Alert, IReadOnlyList<RecoveryPoint> Points);

// ── 3. Surgery summary cards ──

/// <summary>Histopathology: none (no specimen), no-order (specimen sent, no histopathology order found), pending, or back.</summary>
public sealed record SurgeryCard(
    int ReservationId, int AdmissionNo, int PatientId, string? PatientName, string? Procedures, string? Surgeon, string? Theatre,
    DateTime OperationDate, DateTime? PlannedStart, DateTime? PlannedEnd, DateTime? ActualStart, DateTime? ActualEnd,
    int? PlannedMinutes, int? ActualMinutes, int? StartDelayMinutes, string? AnesthesiaType, string? Asa,
    string? BloodLoss, string? Complications, int Specimens, string Histopathology);

// ── 4. Cancellations and reschedules ──

public sealed record ReasonCount(string Reason, int Cancelled, int Rescheduled, int Total, bool PreOp);

public sealed record DisruptionItem(
    string Kind, DateTime When, int PatientId, string? PatientName, int? ReservationId, int? BookingNo, string Reason, bool ReasonRecorded, bool PreOp);

/// <summary>PreOpShare is the part of all cancels and reschedules whose reason is about missing pre-op work; null when there are none.</summary>
public sealed record DisruptionSection(
    int Cancelled, int Rescheduled, int Total, int PreOp, double? PreOpShare, IReadOnlyList<ReasonCount> ByReason,
    IReadOnlyList<DisruptionItem> Items, IReadOnlyList<string> PreOpKeywords);

// ── 5. Booked against actual OR time ──

public sealed record OrTimeGroup(
    string Key, int Cases, int Timed, double? AvgPlannedMinutes, double? AvgActualMinutes, double? AvgDifferenceMinutes,
    int StartsMeasured, int LateStarts, double? AvgStartDelayMinutes);

public sealed record OrTimeSection(OrTimeGroup Overall, IReadOnlyList<OrTimeGroup> BySurgeon, IReadOnlyList<OrTimeGroup> ByProcedure);
