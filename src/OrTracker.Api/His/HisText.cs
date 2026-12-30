using System.Text;
using System.Text.RegularExpressions;

namespace OrTracker.Api.His;

/// <summary>
/// HIS keeps some free text as RTF, from its rich text boxes (the discharge summary's condition, findings, instructions, follow-up and
/// remarks: "{\rtf1\ansi ... stable \par no bleeding \par }"). <see cref="Plain"/> turns it into plain text, one line per paragraph.
/// </summary>
public static partial class HisText
{
    public static bool IsRtf(string? s) => s is not null && s.TrimStart().StartsWith(@"{\rtf", StringComparison.Ordinal);

    /// <summary>
    /// Readable text: RTF read to its text; then each line trimmed, spaces collapsed, no space before punctuation ("3 days ." is
    /// "3 days."), list markers (*, -, •) dropped, the first letter a capital, empty lines left out. More than one line: one bullet
    /// ("• ") per line, joined by line breaks. Null when nothing is left.
    /// </summary>
    public static string? Plain(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var text = IsRtf(s) ? FromRtf(s) : s;
        var lines = text.Split('\n')
            .Select(l => SpaceBeforePunctuation().Replace(Spaces().Replace(l, " ").Trim(), "$1"))
            .Select(l => ListMarker().Replace(l, ""))
            .Where(l => l.Length > 0)
            .Select(l => char.ToUpper(l[0]) + l[1..])
            .ToList();
        return lines.Count switch { 0 => null, 1 => lines[0], _ => string.Join('\n', lines.Select(l => "• " + l)) };
    }

    /// <summary>The text of an RTF document: paragraphs and line breaks as '\n', font tables and other destinations left out.</summary>
    public static string FromRtf(string rtf)
    {
        var sb = new StringBuilder();
        var fonts = new Dictionary<int, int>();          // font number → code page, from the font table
        var docPage = 1252;
        var stack = new Stack<State>();
        var st = new State(false, 1252, 1, false);
        var skipChars = 0;                                // fallback characters to skip after \uN
        var bytes = new List<byte>();
        var fontNo = -1;

        void Flush()
        {
            if (bytes.Count == 0) return;
            if (!st.Skip) sb.Append(Encode(st.CodePage).GetString(bytes.ToArray()));
            bytes.Clear();
        }

        var i = 0;
        while (i < rtf.Length)
        {
            var c = rtf[i];
            if (c == '\\' && i + 1 < rtf.Length && rtf[i + 1] == '\'' && i + 3 < rtf.Length
                && byte.TryParse(rtf.AsSpan(i + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            {
                i += 4;
                if (skipChars > 0) { skipChars--; continue; }
                bytes.Add(b);
                continue;
            }
            Flush();
            switch (c)
            {
                case '{':
                    stack.Push(st);
                    i++;
                    break;
                case '}':
                    if (st.FontTable && fontNo >= 0) fontNo = -1;
                    st = stack.Count > 0 ? stack.Pop() : st;
                    i++;
                    break;
                case '\r' or '\n':
                    i++;
                    break;
                case '\\' when i + 1 < rtf.Length && !char.IsAsciiLetter(rtf[i + 1]):
                {
                    var n = rtf[i + 1];
                    i += 2;
                    if (n == '*') { st = st with { Skip = true }; break; }
                    if (skipChars > 0) { skipChars--; break; }
                    if (st.Skip) break;
                    if (n is '\\' or '{' or '}') sb.Append(n);
                    else if (n == '~') sb.Append(' ');
                    else if (n == '_') sb.Append('-');
                    else if (n is '\r' or '\n') sb.Append('\n'); // "\" then a line break: a paragraph
                    break;
                }
                case '\\':
                {
                    var start = ++i;
                    while (i < rtf.Length && char.IsAsciiLetter(rtf[i])) i++;
                    var word = rtf[start..i];
                    int? arg = null;
                    var numStart = i;
                    if (i < rtf.Length && (rtf[i] == '-' || char.IsAsciiDigit(rtf[i])))
                    {
                        i++;
                        while (i < rtf.Length && char.IsAsciiDigit(rtf[i])) i++;
                        if (int.TryParse(rtf.AsSpan(numStart, i - numStart), out var v)) arg = v;
                    }
                    if (i < rtf.Length && rtf[i] == ' ') i++;   // the space that ends a control word
                    switch (word)
                    {
                        case "ansicpg" when arg is > 0: docPage = arg.Value; st = st with { CodePage = docPage }; break;
                        case "fonttbl": st = st with { Skip = true, FontTable = true }; break;
                        case "f" when st.FontTable && arg is { } f: fontNo = f; fonts[f] = docPage; break;
                        case "fcharset" when st.FontTable && fontNo >= 0 && arg is { } cs: fonts[fontNo] = CharsetPage(cs, docPage); break;
                        case "f" when arg is { } f2: st = st with { CodePage = fonts.TryGetValue(f2, out var cp) ? cp : docPage }; break;
                        case "colortbl" or "stylesheet" or "info" or "pict" or "header" or "footer" or "headerl" or "headerr"
                            or "footerl" or "footerr" or "listtable" or "listoverridetable" or "rsidtbl" or "generator" or "xmlnstbl":
                            st = st with { Skip = true }; break;
                        case "uc" when arg is { } uc: st = st with { Uc = uc }; break;
                        case "u" when arg is { } u:
                            if (!st.Skip) sb.Append((char)(u < 0 ? u + 65536 : u));
                            skipChars = st.Uc;
                            break;
                        case "par" or "line" or "sect" or "page" when !st.Skip: sb.Append('\n'); break;
                        case "tab" or "cell" when !st.Skip: sb.Append(' '); break;
                        case "row" when !st.Skip: sb.Append('\n'); break;
                        case "emdash" when !st.Skip: sb.Append('—'); break;
                        case "endash" when !st.Skip: sb.Append('–'); break;
                        case "bullet" when !st.Skip: sb.Append('•'); break;
                        case "lquote" or "rquote" when !st.Skip: sb.Append('\''); break;
                        case "ldblquote" or "rdblquote" when !st.Skip: sb.Append('"'); break;
                    }
                    break;
                }
                default:
                    i++;
                    if (skipChars > 0) { skipChars--; break; }
                    if (!st.Skip) sb.Append(c);
                    break;
            }
        }
        Flush();
        return sb.ToString();
    }

    private sealed record State(bool Skip, int CodePage, int Uc, bool FontTable);

    /// <summary>The Windows code page of an RTF \fcharset (Arabic 178, Cyrillic 204, ...); 0 and 1 are the document's.</summary>
    private static int CharsetPage(int charset, int docPage) => charset switch
    {
        161 => 1253, 162 => 1254, 163 => 1258, 177 => 1255, 178 => 1256, 186 => 1257, 204 => 1251, 222 => 874, 238 => 1250,
        128 => 932, 129 => 949, 134 => 936, 136 => 950,
        _ => docPage,
    };

    private static Encoding Encode(int codePage)
    {
        try { return CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.Latin1; }
        catch (ArgumentException) { return Encoding.Latin1; }
    }

    [GeneratedRegex(@"[ \t ]+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\s+([.,;:!?])")] private static partial Regex SpaceBeforePunctuation();
    [GeneratedRegex(@"^(?:(?:[*•·]|[-–](?=\s))\s*)+")] private static partial Regex ListMarker();
}
