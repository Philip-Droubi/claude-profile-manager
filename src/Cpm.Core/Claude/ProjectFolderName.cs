// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Claude;

/// <summary>
/// The folder name Claude Code gives a project under &lt;config&gt;\projects: every character that is not an ASCII
/// letter or digit becomes "-" ("D:\Claude Profile Manager" → "D--Claude-Profile-Manager"). Non-ASCII letters become
/// "-" too, until experiment E7 shows otherwise.
/// </summary>
public static class ProjectFolderName
{
    public const int MaxLength = 200;

    public static string Encode(string cwd)
    {
        var chars = cwd.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (!char.IsAsciiLetterOrDigit(chars[i])) chars[i] = '-';
        return new string(chars);
    }

    /// <summary>True when the encoded name is longer than 200 characters (Claude may shorten such names; E7).</summary>
    public static bool IsTooLong(string cwd) => Encode(cwd).Length > MaxLength;
}
