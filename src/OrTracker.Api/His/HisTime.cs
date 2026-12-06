using System.Globalization;

namespace OrTracker.Api.His;

/// <summary>
/// HIS keeps OR times as text (varchar(11): TimeStart, ActualSugeryStartTime, AnesthesiaStartTime...), apart from OperationDate.
/// They are combined with the date and read defensively: a value that cannot be read is missing, never a guess.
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
        return DateTime.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var t) ? t.TimeOfDay : null;
    }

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
