// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.RegularExpressions;
using Cpm.Core.Localization;

namespace Cpm.Core.Claude;

/// <summary>
/// Profile names and the folder names made from them. The name rule is the old Add-Claude-Profile script's: a letter
/// or digit first, then letters, digits, spaces, "-" and "_", at most 40 characters.
/// </summary>
public static partial class SlugRules
{
    [GeneratedRegex(@"^[\p{L}\p{Nd}][\p{L}\p{Nd} _-]{0,39}$")]
    private static partial Regex NameRule();

    /// <summary>Null when the name can be used, otherwise the reason (translated).</summary>
    public static string? ValidateName(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return L.T("Enter a name.");
        if (displayName.Length > 40) return L.T("Use at most 40 characters.");
        if (!NameRule().IsMatch(displayName)) return L.T("Use letters, digits, spaces, - and _ only, and start with a letter or a digit.");
        if (IsReserved(ToSlug(displayName))) return L.T("Claude uses this name itself. Choose another one.");
        return null;
    }

    /// <summary>Every run of characters that are not letters or digits becomes "-", then the ends are trimmed and the
    /// result is lower-cased: "Client A" → "client-a".</summary>
    public static string ToSlug(string displayName)
    {
        var sb = new StringBuilder(displayName.Length);
        var dash = false;
        foreach (var ch in displayName)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); dash = false; }
            else if (!dash) { sb.Append('-'); dash = true; }
        }
        return sb.ToString().Trim('-').ToLowerInvariant();
    }

    /// <summary>Folder names Claude uses for itself: "Claude-Data" (the main profile) and "Claude-3p".</summary>
    public static bool IsReserved(string slug) =>
        slug.Length == 0 || slug.Equals("data", StringComparison.OrdinalIgnoreCase) || slug.Equals("3p", StringComparison.OrdinalIgnoreCase);
}
