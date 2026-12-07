// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;

namespace Cpm.Core.Restore;

/// <summary>
/// SPEC R9 for each entry of a backup being restored: the §8 allow-list is checked again, whatever the backup says
/// about itself. Sign-in and identity files come back only from a recorded "Full copy for this PC" restored into the
/// same profile (New or Replace); programs, the VM, caches and locks never come back.
/// </summary>
public static class RestoreEntryRules
{
    /// <summary>Null when the entry may be restored, otherwise the rule that refuses it.</summary>
    /// <param name="root">desktopData, codeConfig, codeGlobalState or coworkFiles.</param>
    /// <param name="fullCopyOfThisProfile">The archive is ours (backups-written.json), a full copy, and goes back into the
    /// same profile id as a New or Replace restore.</param>
    public static string? Refusal(string root, string rel, bool fullCopyOfThisProfile)
    {
        switch (root)
        {
            case "coworkFiles":
                return null;   // the user's own files; a restore only adds them
            case "codeGlobalState":
                if (rel == "projects.json") return null;
                return fullCopyOfThisProfile && rel == ".claude.json" ? null : "global state copies";
            case "codeConfig":
            case "desktopData":
                var normal = ExclusionRules.Exclude(root, rel, BackupPreset.SessionsAndSettings, includeFileHistory: true);
                if (normal == null) return null;
                return fullCopyOfThisProfile ? ExclusionRules.Exclude(root, rel, BackupPreset.FullCopyThisPc, includeFileHistory: true) : normal;
            default:
                return "unknown root";
        }
    }
}
