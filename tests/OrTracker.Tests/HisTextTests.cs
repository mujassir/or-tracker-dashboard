using OrTracker.Api.His;

namespace OrTracker.Tests;

/// <summary>HIS rich text (RTF) read to plain text: the discharge summary's fields as HIS keeps them.</summary>
public sealed class HisTextTests
{
    [Theory]
    [InlineData(@"{\rtf1\ansi\ansicpg1252\deff0\deflang2057{\fonttbl{\f0\fnil\fcharset0 Verdana;}{\f1\fnil\fcharset204 Verdana;}} \viewkind4\uc1\pard\f0\fs17 stable \par no bleeding \f1\par }",
        "• Stable\n• No bleeding")]
    [InlineData(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil\fcharset204 Verdana;}} \viewkind4\uc1\pard\lang1049\f0\fs17 bilateral varicoceles\par \par }",
        "Bilateral varicoceles")]
    [InlineData(@"{\rtf1\ansi\ansicpg1252\deff0\deflang2057{\fonttbl{\f0\fnil\fcharset204 Verdana;}} \viewkind4\uc1\pard\f0\fs17 Scrotum elevation with scrotum support in first 3 days .\par * ICE to scrotum\par * Keep dressing for 48 hours \par * keep sterostrips for 72 hours .\par * No heavy weight lifting for 3 weeks .\fs17\par }",
        "• Scrotum elevation with scrotum support in first 3 days.\n• ICE to scrotum\n• Keep dressing for 48 hours\n• Keep sterostrips for 72 hours.\n• No heavy weight lifting for 3 weeks.")]
    [InlineData(@"{\rtf1\ansi\ansicpg1252\deff0\deflang2057{\fonttbl{\f0\fnil\fcharset204 Verdana;}} \viewkind4\uc1\pard\f0\fs17 Levofloxacin \par * Solpadeine \par * Diclofenac \par * Scrotum elevation with scrotum support in first 3 days .\par }",
        "• Levofloxacin\n• Solpadeine\n• Diclofenac\n• Scrotum elevation with scrotum support in first 3 days.")]
    [InlineData(@"{\rtf1\ansi\ansicpg1252\deff0\deflang2057{\fonttbl{\f0\fnil\fcharset0 Verdana;}{\f1\fnil\fcharset204 Verdana;}} \viewkind4\uc1\pard\f0\fs17 none \f1\par }",
        "None")]
    public void Discharge_summary_rich_text_reads_as_lines(string rtf, string expected) =>
        Assert.Equal(expected, HisText.Plain(rtf));

    [Fact]
    public void Escaped_characters_take_the_font_code_page()
    {
        // é in the document's code page (1252), Arabic (fcharset 178, code page 1256) and Cyrillic (204, 1251) in their fonts, \u with its fallback.
        const string rtf = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0\fnil Verdana;}{\f1\fnil\fcharset178 Arial;}{\f2\fnil\fcharset204 Arial;}}\f0 caf\'e9 \f1\'e3\'d1\'ed\'d6 \f2\'ed\'e0 \u8364?\par}";
        Assert.Equal("Café مريض на €", HisText.Plain(rtf));
    }

    [Fact]
    public void Braces_backslashes_and_hidden_groups()
    {
        Assert.Equal(@"A {b} \c", HisText.Plain(@"{\rtf1 a \{b\} \\c{\*\generator Riched20;}}"));
        Assert.Equal("-5 °C", HisText.Plain(@"{\rtf1 -5 \'b0C}"));   // a minus is not a list marker
    }

    [Fact]
    public void Plain_text_and_empty_rich_text()
    {
        Assert.Null(HisText.Plain(@"{\rtf1\ansi{\fonttbl{\f0 Verdana;}}\f0\par \par }"));
        Assert.Null(HisText.Plain("  "));
        Assert.False(HisText.IsRtf("stable"));
    }
}
