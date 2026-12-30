using System.Globalization;

namespace OrTracker.Api.His;

/// <summary>
/// HIS keeps OR times as text (varchar(11): TimeStart, ActualSugeryStartTime, AnesthesiaStartTime...), apart from OperationDate.
/// They are combined with the date and read defensively: a value that cannot be read is missing, never a guess.
/// 00:00 is missing too: HIS leaves it in a time nobody entered (a surgery "ending" at 00:00 after starting at 14:20).
/// </summary>
public static class HisTime
{
    private static readonly string[] Formats =
    [
        "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "h:mm tt", "hh:mm tt", "h:mm:ss tt", "hh:mm:ss tt", "h:mmtt", "hh:mmtt", "HHmm", "H.mm", "HH.mm",
    ];

    public static TimeSpan? Parse(string? text)
    {
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        return DateTime.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var t) && t.TimeOfDay != TimeSpan.Zero
            ? t.TimeOfDay : null;
    }

    /// <summary>
    /// A HIS date-time that should carry a time of day (the pre-induction form's room / anaesthesia / surgery times): null at exactly
    /// 00:00, which is the date alone, the time never entered.
    /// </summary>
    public static DateTime? Clock(DateTime? at) => at is { } d && d.TimeOfDay != TimeSpan.Zero ? d : null;

    /// <summary>The time as HH:mm, or null when it is missing or unreadable ("16:30:00" reads 16:30).</summary>
    public static string? Text(string? text) => Parse(text) is { } t ? $"{t.Hours:00}:{t.Minutes:00}" : null;

    /// <summary>The date with the text time on it, or null when the time is missing or unreadable.</summary>
    public static DateTime? At(DateTime date, string? time) => Parse(time) is { } t ? date.Date + t : null;

    /// <summary>A start and an end on the day of the operation. An end before its start is after midnight.</summary>
    public static (DateTime? Start, DateTime? End) Span(DateTime date, string? start, string? end)
    {
        var s = At(date, start);
        var e = At(date, end);
        if (s is not null && e is not null && e < s) e = e.Value.AddDays(1);
        return (s, e);
    }

    public static int? Minutes((DateTime? Start, DateTime? End) span) =>
        span.Start is { } s && span.End is { } e ? (int)Math.Round((e - s).TotalMinutes) : null;
}
