using System.Globalization;
using System.Text.RegularExpressions;

namespace OrTracker.Api.Management;

/// <summary>What the KPIs read out of the operative report's free text. Doubtful text is read the cautious way: as a complication, and as no amount.</summary>
public static partial class SurgeryNotes
{
    [GeneratedRegex(@"^(no|non|none|nil|nill|n\s*/?\s*a|without|nothing|uneventful|unremarkable)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Negative();

    [GeneratedRegex(@"\b(but|except|however|apart from)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Exception();

    [GeneratedRegex(@"(?<a>\d+(\.\d+)?)\s*(ml|cc)?\s*((-|–|to)\s*(?<b>\d+(\.\d+)?))?\s*(?<u>millilit\w*|mls?|cc|lit\w*|ltr?s?|l)?\b(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Amount();

    /// <summary>Something is written that does not say there was none ("None", "No complications", "N/A", "-").</summary>
    public static bool HasComplication(string? text)
    {
        var s = text?.Trim() ?? "";
        return s.Any(char.IsLetter) && (!Negative().IsMatch(s) || Exception().IsMatch(s));
    }

    /// <summary>
    /// Millilitres: "150 ml", "100-200cc" (the middle), "1.5 L", a bare number, or 0 for "nil". Null when no amount can be read ("minimal", "2 units").
    /// </summary>
    public static int? BloodLossMl(string? text)
    {
        var s = Regex.Replace(text?.Trim() ?? "", @"(?<=\d),(?=\d{3}\b)", "");
        if (s.Length == 0) return null;
        if (Negative().IsMatch(s) && !s.Any(char.IsDigit)) return 0;
        var m = Amount().Match(s);
        if (!m.Success || (!m.Groups["u"].Success && m.Groups["rest"].Value.Any(char.IsLetter))) return null;
        double N(string g) => double.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
        var amount = m.Groups["b"].Success ? (N("a") + N("b")) / 2 : N("a");
        if (m.Groups["u"].Value.StartsWith("l", StringComparison.OrdinalIgnoreCase)) amount *= 1000;
        return amount <= 20_000 ? (int)Math.Round(amount) : null;
    }
}
