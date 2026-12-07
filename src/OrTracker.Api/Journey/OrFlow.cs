namespace OrTracker.Api.Journey;

/// <summary>
/// The OR flow the OR team follows, step by step. The journey page and the patient list both use these ids, in this order.
/// After these 10, the journey page adds what happens after surgery (recovery, post-op vitals, post-op labs).
/// Every step is done, pending (started, waiting on something) or missing (nothing in HIS yet).
/// </summary>
public static class OrFlow
{
    public static readonly IReadOnlyList<(string Id, string Label)> Steps =
    [
        ("admission-request", "Admission request"), // with the requesting doctor
        ("booking-request", "OT booking request"), // with its approval: done once the request is confirmed
        ("admitted", "Patient admitted"),
        ("or-scheduled", "OR scheduled"), // with the OR doctors and team, done once the reservation is confirmed
        ("anaesthesia-eval", "Anaesthesia evaluation"),
        ("or-labs", "OR lab results"),
        ("or-arrived", "OR arrived"),
        ("or-started", "OR started"),
        ("or-ended", "OR ended"),
        ("postop-note", "Post-operative note"),
    ];

    public static string Label(string id) => Steps.First(s => s.Id == id).Label;
    public static int Number(string id) => Steps.Select((s, i) => (s.Id, i)).First(x => x.Id == id).i + 1;

    /// <summary>
    /// HIS books the anaesthesia evaluation as its own OR reservation in this pseudo-theatre, under the same admission request
    /// (as INP_GetORJourneySummary reads it). It is not a surgery: patient lists leave it out.
    /// </summary>
    public const int AnaesthesiaClinicOtId = 999;

    /// <summary>
    /// Approval of the OT booking request, from INP_OTBookingRequest.Status (79 requested, 2 active, 4 cancelled, 42 confirmed,
    /// as INP_GetORJourneySummary names them). A confirmed reservation counts as approved when the request has no status.
    /// </summary>
    public static (string Status, string? Text) Approval(int? bookingStatus, DateTime? confirmedOn) => bookingStatus switch
    {
        42 => ("done", "Confirmed"),
        79 => ("pending", "Requested"),
        2 => ("pending", "Active"),
        4 => ("missing", "Cancelled"),
        null or 0 => confirmedOn is not null ? ("done", "Confirmed") : ("missing", null),
        _ => ("pending", $"Status {bookingStatus}"),
    };

    /// <summary>
    /// The OT booking request step, approval included: done when the request is approved (confirmed), pending while it waits for
    /// approval, missing when there is no request or it was cancelled. A confirmed reservation without a request counts as done.
    /// </summary>
    public static (string Status, string Text) Booking(int? bookingNo, DateTime? requestDate, int? bookingStatus, DateTime? confirmedOn)
    {
        var (approval, approvalText) = Approval(bookingStatus, confirmedOn);
        if (bookingNo is not > 0 && requestDate is null)
            return approval == "done" ? ("done", "Confirmed") : ("missing", "No booking request");
        var request = bookingNo is > 0 ? $"Request {bookingNo}" : "Requested";
        return (approval, approvalText) switch
        {
            ("done", _) => ("done", $"{request} · approved"),
            ("missing", "Cancelled") => ("missing", $"{request} · cancelled"),
            _ => ("pending", $"{request} · awaiting approval"),
        };
    }

    /// <summary>Anaesthesia evaluation: done when HIS holds the evaluation result; pending when a form exists without a result.</summary>
    public static string Evaluation(int? resultCode, bool hasForm) =>
        resultCode is > 0 ? "done" : hasForm ? "pending" : "missing";
}
