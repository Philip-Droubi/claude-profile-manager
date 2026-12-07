// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.RegularExpressions;

namespace Cpm.Core.Archive;

/// <summary>Decides for one file whether it goes in, and if not, under which rule name it is counted.</summary>
public static class ExclusionRules
{
    public const string NotAllowed = "not in the allow-list";
    public const string UndoHistory = "undo history (not ticked)";
    public const string NotSelected = "not one of the chosen sessions";

    private static readonly Dictionary<string, Regex> Cache = new();

    /// <param name="root">"codeConfig" or "desktopData".</param>
    /// <param name="rel">The path inside the root, with "/" separators.</param>
    /// <returns>Null when the file goes in, otherwise the rule that leaves it out.</returns>
    public static string? Exclude(string root, string rel, BackupPreset preset, bool includeFileHistory)
    {
        foreach (var (rule, patterns) in BackupAllowList.Never)
        {
            if (preset == BackupPreset.FullCopyThisPc && !BackupAllowList.FullCopySkips.Contains(rule)) continue;
            // Records may sit under claude-code-sessions; "sessions/**" means the Claude Code folder's sessions\ only.
            if (patterns.Any(p => Matches(p, rel))) return rule;
        }
        if (preset == BackupPreset.FullCopyThisPc) return null;

        if (root == "codeConfig")
        {
            if (Matches(BackupAllowList.FileHistory, rel)) return includeFileHistory ? null : UndoHistory;
            return BackupAllowList.CodeConfig.Any(p => Matches(p, rel)) ? null : NotAllowed;
        }
        if (root == "desktopData") return BackupAllowList.DesktopData.Any(p => Matches(p, rel)) ? null : NotAllowed;
        return null;   // coworkFiles: the whole folder, when ticked
    }

    /// <summary>"dir/**" matches the folder's contents; "*" stays inside one name; patterns are case-insensitive.</summary>
    public static bool Matches(string pattern, string rel)
    {
        Regex rx;
        lock (Cache)
        {
            if (!Cache.TryGetValue(pattern, out rx!))
            {
                var body = Regex.Escape(pattern).Replace(@"\*\*", "\u0001").Replace(@"\*", "[^/]*").Replace("\u0001", ".*");
                rx = Cache[pattern] = new Regex("^" + body + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }
        return rx.IsMatch(rel);
    }
}
