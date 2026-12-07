// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Xunit;

namespace Cpm.Tests.App;

public class ThemeTests
{
    private static IResourceDictionary Dict(ThemeVariant v)
    {
        var tokens = Application.Current!.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .First(d => d.ThemeDictionaries.Count > 0);
        return (IResourceDictionary)tokens.ThemeDictionaries[v];
    }

    private static Color C(IResourceDictionary d, string key) => ((ISolidColorBrush)d[key]!).Color;

    [AvaloniaFact]
    public void Every_light_token_has_a_dark_value()
    {
        var light = Dict(ThemeVariant.Light).Keys.Select(k => k.ToString()).OrderBy(k => k).ToList();
        var dark = Dict(ThemeVariant.Dark).Keys.Select(k => k.ToString()).OrderBy(k => k).ToList();
        Assert.NotEmpty(light);
        Assert.Equal(light, dark);
    }

    [AvaloniaFact]
    public void Text_tokens_meet_4_5_contrast_on_their_surfaces_in_both_themes()
    {
        // Body text on every surface; muted text (notes) on cards only, as Disk Cleanup Helper uses them.
        var pairs = new[]
        {
            ("T_0F172A", "AppBg"), ("T_0F172A", "T_FFFFFF"), ("T_0F172A", "T_F8FAFC"),
            ("T_334155", "AppBg"), ("T_334155", "T_FFFFFF"), ("T_475569", "T_FFFFFF"), ("T_475569", "T_F8FAFC"),
            ("T_64748B", "T_FFFFFF"), ("T_1D4ED8", "T_DBEAFE"), ("T_15803D", "T_DCFCE7"), ("T_B45309", "T_FEF3C7"),
            ("T_B91C1C", "T_FEE2E2"), ("T_6D28D9", "T_EDE9FE"),
        };
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var d = Dict(variant);
            foreach (var (fg, bg) in pairs)
            {
                var ratio = Contrast(C(d, fg), C(d, bg));
                Assert.True(ratio >= 4.5, $"{variant} {fg} on {bg}: {ratio:F2}");
            }
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        var (l1, l2) = (Lum(a), Lum(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }
}
