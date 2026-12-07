// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.Localization;

public class LangFileTests
{
    private const string NL = "\n";

    [Fact]
    public void Lang_file_parses_rtl_pairs_equals_and_br()
    {
        var f = LangFile.Parse("""
            # comment line
            @name = العربية
            @rtl = yes
            en: First line<br>second line
            ar: السطر الأول<br>السطر الثاني
            en: Run <ltr>claude --resume</ltr> in a terminal
            ar: شغّل <ltr>claude --resume</ltr> في الطرفية
            en: Size 16 GB
            ar: الحجم 16 GB
            en: Same text
            ar: =
            """);
        Assert.True(f.Rtl);
        Assert.Equal("العربية", f.Name);
        Assert.Equal("السطر الأول\nالسطر الثاني", f.Map["First line\nsecond line"]);
        Assert.Contains("⁦claude --resume⁩", f.Map["Run claude --resume in a terminal"]);
        Assert.Contains("⁦16 GB⁩", f.Map["Size 16 GB"]);   // a typed number with a unit stays in order
        Assert.Equal("=", f.Map["Same text"]);
    }

    [Fact]
    public void Lang_file_reads_the_font_line()
    {
        Assert.Equal("Segoe UI, Yu Gothic UI", LangFile.Parse("@name = 日本語" + NL + "@font = Segoe UI, Yu Gothic UI" + NL + "en: Back" + NL + "ja: 戻る" + NL).Font);
        Assert.Null(LangFile.Parse("@name = Deutsch" + NL + "en: Back" + NL + "de: Zurück" + NL).Font);
    }
}
