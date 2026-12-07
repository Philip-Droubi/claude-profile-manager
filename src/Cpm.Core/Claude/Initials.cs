// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.Core.Claude;

/// <summary>Draws a profile icon file and returns its path. Core asks for icons; the app draws them (ProfileIcons).</summary>
public interface IIconMaker
{
    string Make(string id, string displayName, string colorHex);
}

/// <summary>The letters on an avatar or icon: one per word for the first two words, "?" for an empty name.</summary>
public static class Initials
{
    private static readonly char[] Separators = { ' ', '-', '–', '—', '_', '.', '·' };

    public static string Of(string name)
    {
        var words = name.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "?";
        static string First(string w) => StringInfo.GetNextTextElement(w).ToUpperInvariant();
        return words.Length == 1 ? First(words[0]) : First(words[0]) + First(words[1]);
    }
}
