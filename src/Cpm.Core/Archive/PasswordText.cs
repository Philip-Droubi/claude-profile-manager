// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Localization;

namespace Cpm.Core.Archive;

/// <summary>
/// A backup password as bytes: NFC-normalised UTF-8, so "é" typed as one character or as "e" + accent opens the same
/// file on any PC or keyboard. Spaces are kept as typed; the wizard warns about spaces at either end. A password with a
/// broken character (half of a surrogate pair) is refused: UTF-8 would turn every such half into the same replacement
/// character, so different passwords would open the same file.
/// </summary>
public static class PasswordText
{
    public static byte[] Normalize(string password)
    {
        if (!IsWellFormed(password)) throw new ArgumentException(L.T("The password has a character that cannot be used. Type it again."), nameof(password));
        return Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
    }

    public static bool HasEdgeSpaces(string password) =>
        password.Length > 0 && (char.IsWhiteSpace(password[0]) || char.IsWhiteSpace(password[^1]));

    /// <summary>False when the text holds a lone surrogate.</summary>
    public static bool IsWellFormed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(text[i])) return false;
        }
        return true;
    }
}
