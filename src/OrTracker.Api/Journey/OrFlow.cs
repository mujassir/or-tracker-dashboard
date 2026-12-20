using System.Text.RegularExpressions;
using OrTracker.Api.Planning;

namespace OrTracker.Api.Journey;

/// <summary>
/// The hospital's Surgical and OR workflow, as the SME shared it (issue #7): the steps, their numbers (the SME's, which skip 9) and
/// the rule that says whether each is done, pending (started, waiting on something) or missing (nothing in HIS yet).
/// Two pairs of the SME's steps are one step here: admission (4) and booking confirmation (5) are Admission &amp; OT Booking; intra-procedure
/// (8) and recovery room (10) are the Operation Room. The steps are numbered in order.
/// A merged step's parts are kept apart too (<see cref="AdmissionPart"/>, <see cref="BookingPart"/>, <see cref="TheatrePart"/>), for the dashboard tiles that count one part (Admitted, OT reserved, Operated).
/// The journey page and the patient list both use these ids and rules, so the two always agree.
/// After these steps the journey page adds the post-op vitals and labs, and the discharge (<see cref="AfterSteps"/>).
/// </summary>
public static class OrFlow
{
    public static readonly IReadOnlyList<(string Id, int Number, string Label)> Steps =
    [
        ("admission-request", 1, "Admission request"),          // clinical details, procedure scheduled (OT booking request)
        ("coordinator", 2, "OR coordinator follow-up"),          // insurance approval, labs and radiology, anaesthesia appointment
        ("anaesthesia-eval", 3, "Anaesthesia evaluation"),      // fit / unfit, consent, NPO
        ("admission-booking", 4, "Admission & OT Booking"),     // admitted with the general consent; OT reservation confirmed
        ("or-reception", 5, "Ward handover and OR reception"),   // ID check, final pre-op checklist, handover from the ward
        ("holding", 6, "Holding area / pre-op room"),           // pre-medication, final confirmation with surgeon and anaesthetist
        ("or", 7, "Operation Room"),                             // theatre (room in to room out), then recovery (Aldrete discharge criteria)
        ("ward-handover", 8, "Handover from recovery to ward"),  // summary, procedure notes, medications, handover to the ward nurse
    ];

    /// <summary>The steps the journey page shows after the OR flow.</summary>
    public static readonly IReadOnlyList<(string Id, int Number, string Label)> AfterSteps =
    [
        ("postop-vitals", 9, "Post-op vitals"),
        ("postop-labs", 10, "Post-op labs"),
        ("discharge", 11, "Discharge"),                         // discharge plan, the doctor's discharge summary, discharged
    ];

    /// <summary>The parts of the merged steps, by part id: admission and booking (Admission &amp; OT Booking), theatre (Operation Room).</summary>
    public const string AdmissionPart = "admission", BookingPart = "booking", TheatrePart = "theatre";

    private static IEnumerable<(string Id, int Number, string Label)> All => Steps.Concat(AfterSteps);
    public static string Label(string id) => All.First(s => s.Id == id).Label;
    public static int Number(string id) => All.First(s => s.Id == id).Number;

    /// <summary>
    /// HIS books the anaesthesia evaluation as its own OR reservation in this pseudo-theatre, under the same admission request
    /// (as INP_GetORJourneySummary reads it). It is not a surgery: patient lists leave it out.
    /// </summary>
    public const int AnaesthesiaClinicOtId = 999;

    public const string Done = "done", Pending = "pending", Missing = "missing";

    /// <summary>All parts done: done. Nothing at all: missing. Anything in between: pending.</summary>
    public static string Combine(params string[] parts) =>
        parts.All(p => p == Done) ? Done : parts.All(p => p == Missing) ? Missing : Pending;

    // ── 1. Admission request ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Done when the request has its OT booking request (the procedure is scheduled); pending without one.</summary>
    /// <remarks>
    /// <paramref name="reserved"/>: the OR reservation exists and is not cancelled or postponed. Some hospitals reserve the OR directly,
    /// with no OT booking request (day-case packages); the procedure is scheduled all the same.
    /// </remarks>
    public static (string Status, string Text) Request(DateTime? requestDate, int? bookingNo, DateTime? bookingRequestDate, int? bookingStatus,
        bool reserved = false)
    {
        if (requestDate is null) return (Missing, "No admission request");
        var booked = (bookingNo is > 0 || bookingRequestDate is not null) && bookingStatus is not 4;
        if (booked) return (Done, bookingNo is > 0 ? $"Procedure scheduled · OT booking {bookingNo}" : "Procedure scheduled");
        if (reserved) return (Done, "Procedure scheduled · OR reserved without a booking request");
        return (Pending, bookingStatus is 4 ? "OT booking request cancelled" : "Procedure not yet scheduled");
    }

    // ── 2. OR coordinator follow-up ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The insurer's approval. A cash patient (no insurer, no approval) needs none. Approved and partly approved are decided (done);
    /// waiting, further information and rejected hold the case (pending); a cancelled approval or none sent is missing.
    /// </summary>
    public static (string Status, string Text) Approval(bool insured, ApprovalKind? kind, string? label)
    {
        if (kind is null) return insured ? (Missing, "Approval not requested") : (Done, "Cash patient, no approval needed");
        var text = string.IsNullOrWhiteSpace(label) ? InsuranceApproval.Text(kind.Value) : label.Trim();
        return kind switch
        {
            ApprovalKind.Approved => (Done, text),
            ApprovalKind.Partial => (Done, text),
            ApprovalKind.Cancelled => (Missing, text),
            _ => (Pending, text),
        };
    }

    /// <summary>Labs and/or radiology resulted: done when what was ordered has results; pending while any wait; missing when none.</summary>
    public static (string Status, string Text) Investigations(int labOrders, int labOrdersResulted, int radStudies, int radResulted)
    {
        if (labOrders == 0 && radStudies == 0) return (Missing, "No labs or radiology");
        var waiting = (labOrders - labOrdersResulted) + (radStudies - radResulted);
        var parts = new List<string>();
        if (labOrders > 0) parts.Add(labOrders == labOrdersResulted ? "labs resulted" : $"{labOrders - labOrdersResulted} lab order(s) awaiting results");
        if (radStudies > 0) parts.Add(radStudies == radResulted ? "radiology reported" : $"{radStudies - radResulted} radiology report(s) awaited");
        var text = string.Join(", ", parts);
        return (waiting == 0 ? Done : Pending, char.ToUpperInvariant(text[0]) + text[1..]);
    }

    /// <summary>The anaesthesia appointment: the anaesthesia-clinic reservation, or an evaluation already on the surgery's reservation.</summary>
    public static (string Status, string Text) Appointment(DateTime? clinicDate, string? clinicTime, bool evaluated) =>
        clinicDate is { } d ? (Done, $"Anaesthesia appointment {d:d MMM}{(string.IsNullOrWhiteSpace(clinicTime) ? "" : " " + clinicTime.Trim())}")
        : evaluated ? (Done, "Evaluated without a clinic appointment")
        : (Missing, "No anaesthesia appointment");

    // ── 3. Anaesthesia evaluation ─────────────────────────────────────────────────────────────────────────────

    private static readonly Regex UnfitLabel = new(@"\b(not\s+fit|unfit)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>An evaluation whose HIS result label says the patient is not fit (e.g. "Not fit, deferred").</summary>
    public static bool IsUnfit(int? resultCode, string? resultLabel) =>
        resultCode is > 0 && resultLabel is not null && UnfitLabel.IsMatch(resultLabel);

    /// <summary>
    /// Done when HIS holds a result (fit); pending when a form exists without a result, or when the patient was found unfit
    /// (the surgery cannot go ahead as booked); missing without any form.
    /// </summary>
    public static string Evaluation(int? resultCode, bool hasForm, bool unfit = false) =>
        unfit ? Pending : resultCode is > 0 ? Done : hasForm ? Pending : Missing;

    // ── 4. Admission & OT Booking ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Admission &amp; OT Booking from its two parts, which can happen in either order: done when both are (admitted with the general
    /// consent, OR reservation confirmed); missing when neither has started; else pending, saying what is left.
    /// </summary>
    public static (string Status, string Text) AdmissionBooking((string Status, string Text) admission, (string Status, string Text) booking)
    {
        var status = Combine(admission.Status, booking.Status);
        var text = status == Done ? $"{admission.Text} · {booking.Text}"
            : string.Join(" · ", new[] { admission, booking }.Where(x => x.Status != Done).Select(x => x.Text));
        return (status, text);
    }

    // ── Admission as inpatient (part of Admission & OT Booking) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Done when admitted with the general consent; pending when admitted without it.</summary>
    public static (string Status, string Text) Admission(DateTime? admissionDate, bool generalConsent) =>
        admissionDate is null ? (Missing, "Not admitted")
        : generalConsent ? (Done, "Admitted, general consent signed")
        : (Pending, "Admitted, general consent not signed");

    // ── Booking confirmation (part of Admission & OT Booking) ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Approval of the OT booking request, from INP_OTBookingRequest.Status (79 requested, 2 active, 4 cancelled, 42 confirmed,
    /// as INP_GetORJourneySummary names them). A confirmed reservation counts as approved when the request has no status.
    /// </summary>
    public static (string Status, string? Text) BookingApproval(int? bookingStatus, DateTime? confirmedOn) => bookingStatus switch
    {
        42 => (Done, "Confirmed"),
        79 => (Pending, "Requested"),
        2 => (Pending, "Active"),
        4 => (Missing, "Cancelled"),
        null or 0 => confirmedOn is not null ? (Done, "Confirmed") : (Missing, null),
        _ => (Pending, $"Status {bookingStatus}"),
    };

    /// <summary>
    /// The OT booking request with its approval: done when the request is approved (confirmed), pending while it waits for
    /// approval, missing when there is no request or it was cancelled. A confirmed reservation without a request counts as done.
    /// </summary>
    public static (string Status, string Text) Booking(int? bookingNo, DateTime? requestDate, int? bookingStatus, DateTime? confirmedOn)
    {
        var (approval, approvalText) = BookingApproval(bookingStatus, confirmedOn);
        if (bookingNo is not > 0 && requestDate is null)
            return approval == Done ? (Done, "Confirmed") : (Missing, "No booking request");
        var request = bookingNo is > 0 ? $"Request {bookingNo}" : "Requested";
        return (approval, approvalText) switch
        {
            (Done, _) => (Done, $"{request} · approved"),
            (Missing, "Cancelled") => (Missing, $"{request} · cancelled"),
            _ => (Pending, $"{request} · awaiting approval"),
        };
    }

    /// <summary>Done when the OR reservation is confirmed; pending while booked but not confirmed; missing without a reservation.</summary>
    public static (string Status, string Text) BookingConfirmation(bool hasReservation, DateTime? confirmedOn, int? bookingStatus)
    {
        if (bookingStatus is 4) return (Missing, "OT booking cancelled");
        if (!hasReservation) return bookingStatus is > 0 ? (Pending, "OT booking requested, no OR reservation yet") : (Missing, "No OR reservation");
        return confirmedOn is not null ? (Done, "OR reservation confirmed") : (Pending, "OR reservation not yet confirmed");
    }

    // ── 5. Ward handover and OR reception ─────────────────────────────────────────────────────────────────────

    /// <summary>Done when the patient arrived in OR or OR reception received the handover; pending when the ward handed over only.</summary>
    public static (string Status, string Text) Reception(DateTime? arrivedOn, DateTime? endorsedOn, DateTime? receivedOn) =>
        arrivedOn is not null || receivedOn is not null ? (Done, "Received at OR reception")
        : endorsedOn is not null ? (Pending, "Handed over by the ward, not yet received in OR")
        : (Missing, "Not handed over");

    // ── 6. Holding area ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Done when surgeon and anaesthetist both confirmed (WHO sign-in); pending when only one did or the pre-induction check is in.</summary>
    public static (string Status, string Text) Holding(bool surgeonConfirmed, bool anaesthetistConfirmed, bool preInduction) =>
        surgeonConfirmed && anaesthetistConfirmed ? (Done, "Confirmed by surgeon and anaesthetist")
        : surgeonConfirmed ? (Pending, "Anaesthetist confirmation awaited")
        : anaesthetistConfirmed ? (Pending, "Surgeon confirmation awaited")
        : preInduction ? (Pending, "Pre-induction check done, final confirmation awaited")
        : (Missing, "Not recorded");

    // ── Intra-procedure (part of the Operation Room) ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Done at Room Time Out (or, where HIS has no room times, at the end of surgery); pending from the first of the five times;
    /// missing before. The five times in order: room in, anaesthesia start, surgery start, anaesthesia end, room out.
    /// </summary>
    public static (string Status, string Text) IntraOp(DateTime? roomIn, DateTime? anaesthesiaStart, DateTime? surgeryStart,
        DateTime? surgeryEnd, DateTime? anaesthesiaEnd, DateTime? roomOut)
    {
        if (roomOut is not null) return (Done, $"Out of theatre {roomOut:HH:mm}");
        if (roomIn is null && surgeryEnd is not null) return (Done, $"Surgery ended {surgeryEnd:HH:mm}");
        if (surgeryEnd is not null) return (Pending, "Surgery ended, still in theatre");
        if (surgeryStart is not null) return (Pending, "In surgery");
        if (anaesthesiaStart is not null) return (Pending, "Under anaesthesia");
        if (roomIn is not null) return (Pending, "In theatre");
        return (Missing, "Not started");
    }

    /// <summary>Warnings for the five times: any recorded out of order.</summary>
    public static IReadOnlyList<string> IntraOpWarnings(params (string Name, DateTime? At)[] times)
    {
        var list = new List<string>();
        var known = times.Where(t => t.At is not null).ToList();
        for (var i = 1; i < known.Count; i++)
            if (known[i].At < known[i - 1].At) list.Add($"{known[i].Name} is before {known[i - 1].Name.ToLowerInvariant()}");
        return list;
    }

    // ── 7. Operation Room: theatre then recovery ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The Operation Room step from its two parts: the theatre (<see cref="IntraOp"/>) and the recovery room (<see cref="Recovery"/>).
    /// Until the patient is out of theatre, the theatre part says where it stands; then the recovery part: pending until the discharge
    /// criteria are met. Out of theatre with no recovery record counts as done, so the patient moves on to the ward handover.
    /// </summary>
    public static (string Status, string Text) OperationRoom((string Status, string Text) theatre, (string Status, string Text) recovery)
    {
        if (theatre.Status != Done) return theatre;
        return recovery.Status switch
        {
            Done => (Done, $"{theatre.Text} · {recovery.Text}"),
            Pending => (Pending, $"{theatre.Text} · {recovery.Text}"),
            _ => (Done, $"{theatre.Text} · recovery not recorded"),
        };
    }

    // ── Recovery room (part of the Operation Room) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Done when the discharge criteria are met (Aldrete at or above the minimum); pending while in recovery; missing before.</summary>
    public static (string Status, string Text) Recovery(int? score, int minimum, bool anyRecord) =>
        score is { } s && s >= minimum ? (Done, $"Aldrete {s}, discharge criteria met")
        : score is { } s2 ? (Pending, $"Aldrete {s2}, below {minimum}")
        : anyRecord ? (Pending, "In recovery, not yet scored")
        : (Missing, "Not recorded");

    // ── 8. Handover from recovery to the ward ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Done when the patient was transferred (or handed to a ward nurse) and the procedure notes (operative report) are written;
    /// pending when one of them is, or once surgery has ended; missing before.
    /// </summary>
    public static (string Status, string Text) WardHandover(string? transferredTo, string? wardNurse, bool procedureNotes, bool surgeryEnded)
    {
        var handed = !string.IsNullOrWhiteSpace(transferredTo) || !string.IsNullOrWhiteSpace(wardNurse);
        var to = !string.IsNullOrWhiteSpace(transferredTo) ? transferredTo!.Trim() : "ward";
        if (handed && procedureNotes) return (Done, $"Handed over to {to.ToLowerInvariant()}");
        if (handed) return (Pending, $"Handed over to {to.ToLowerInvariant()}, procedure notes pending");
        if (procedureNotes) return (Pending, "Procedure notes written, handover not recorded");
        return surgeryEnded ? (Pending, "Handover pending") : (Missing, "Surgery not finished");
    }

    // ── 11. Discharge ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Done once discharged (the admission's discharge date, else the summary's actual discharge); pending while the discharge summary
    /// is written or a discharge date is expected; missing before (or when the patient was never admitted).
    /// </summary>
    public static (string Status, string Text) Discharge(bool admitted, DateTime? dischargedOn, string? disposition, bool summaryWritten,
        DateTime? expected)
    {
        if (dischargedOn is { } d)
            return (Done, $"Discharged {d:d MMM HH:mm}{(string.IsNullOrWhiteSpace(disposition) ? "" : $" · {disposition.Trim()}")}");
        if (!admitted) return (Missing, "Not admitted");
        if (summaryWritten) return (Pending, "Discharge summary written, not yet discharged");
        if (expected is { } e) return (Pending, $"Expected discharge {e:d MMM}");
        return (Missing, "No discharge plan yet");
    }
}
