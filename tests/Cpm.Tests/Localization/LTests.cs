// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.Localization;

public class LTests : IDisposable
{
    private const string Arabic = """
        @name = العربية
        @rtl = yes
        en: Back up now
        ar: نسخ احتياطي الآن
        en: Backed up {0} to {1}
        ar: نُسخ {0} احتياطيًا إلى {1}
        en: {0} items
        ar: لا عناصر | عنصر واحد | عنصران | {0} عناصر | {0} عنصرًا | {0} عنصر
        en: Keep English
        ar: =
        """;

    public static Stream? Open(string name) => name switch
    {
        "ar.lang" => new MemoryStream(Encoding.UTF8.GetBytes(Arabic)),
        "ja.lang" => new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", "@name = 日本語", "@font = Segoe UI, Yu Gothic UI", "en: Back up now", "ja: 今すぐバックアップ"))),
        _ => null,
    };

    [Fact]
    public void A_font_line_gives_the_language_its_font()
    {
        L.Init("ja", Open);
        Assert.Equal("Segoe UI, Yu Gothic UI", L.Font);
        L.Init("ar", Open);
        Assert.Null(L.Font);
        L.Init("en", Open);
        Assert.Null(L.Font);
    }

    public void Dispose() => L.Init("en", Open);

    private static string Lp(long n) => L.P(n, "1 item", "{0} items");

    [Fact]
    public void Missing_translation_falls_back_to_english()
    {
        L.Init("ar", Open);
        Assert.Equal("نسخ احتياطي الآن", L.T("Back up now"));
        Assert.Equal("Not translated yet", L.T("Not translated yet"));
        Assert.Equal("Keep English", L.T("Keep English"));
    }

    [Fact]
    public void F_keeps_placeholders_and_wraps_values_ltr_in_rtl()
    {
        L.Init("ar", Open);
        var s = L.F("Backed up {0} to {1}", "omair", @"D:\Claude Backups");
        Assert.Contains("\u2066omair\u2069", s);
        Assert.Contains("\u2066D:\\Claude Backups\u2069", s);
        L.Init("en", Open);
        Assert.Equal(@"Backed up omair to D:\Claude Backups", L.F("Backed up {0} to {1}", "omair", @"D:\Claude Backups"));
    }

    [Fact]
    public void Arabic_plural_has_six_forms()
    {
        L.Init("ar", Open);
        Assert.Equal("لا عناصر", Lp(0));
        Assert.Equal("عنصر واحد", Lp(1));
        Assert.Equal("عنصران", Lp(2));
        Assert.Equal("3 عناصر", Lp(3));
        Assert.Equal("11 عنصرًا", Lp(11));
        Assert.Equal("100 عنصر", Lp(100));
    }

    [Fact]
    public void English_plural_and_numbers_use_western_digits()
    {
        L.Init("en", Open);
        Assert.Equal("1 item", Lp(1));
        Assert.Equal("1,000 items", Lp(1000));
        Assert.False(L.IsRtl);
        Assert.Equal("en", L.Code);
    }

    [Fact]
    public void Unknown_language_falls_back_to_english()
    {
        L.Init("xx", Open);
        Assert.Equal("en", L.Code);
        Assert.Equal("Back up now", L.T("Back up now"));
    }
}
