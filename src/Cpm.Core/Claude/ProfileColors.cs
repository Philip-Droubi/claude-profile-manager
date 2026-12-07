// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.Core.Claude;

/// <summary>
/// The profile colours. An avatar is a disc in the profile colour with white initials, so every colour keeps white
/// text at 4.5:1 or better; the disc looks the same in the light and the dark theme.
/// </summary>
public static class ProfileColors
{
    public static readonly IReadOnlyList<string> Palette = new[]
    {
        "#2563EB",   // blue (the main profile)
        "#7C3AED",   // violet
        "#DB2777",   // pink
        "#DC2626",   // red
        "#C2410C",   // orange
        "#A16207",   // amber
        "#15803D",   // green
        "#0F766E",   // teal
        "#0E7490",   // cyan
        "#4F46E5",   // indigo
    };

    /// <summary>The colour a profile gets until the user picks one: blue for the main profile, otherwise one of the
    /// other nine, chosen from the id so it never changes between runs.</summary>
    public static string Default(string id)
    {
        if (id == Profile.MainId) return Palette[0];
        uint hash = 2166136261;   // FNV-1a: string.GetHashCode differs on every run
        foreach (var ch in id.ToLowerInvariant())
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return Palette[1 + (int)(hash % (uint)(Palette.Count - 1))];
    }

    /// <summary>The contrast ratio of white text on the colour (WCAG 2).</summary>
    public static double ContrastWithWhite(string hex)
    {
        var v = uint.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static double Ch(uint c) { var s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        var lum = 0.2126 * Ch((v >> 16) & 0xFF) + 0.7152 * Ch((v >> 8) & 0xFF) + 0.0722 * Ch(v & 0xFF);
        return 1.05 / (lum + 0.05);
    }
}
