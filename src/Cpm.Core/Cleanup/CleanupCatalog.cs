// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;

namespace Cpm.Core.Cleanup;

/// <summary>Every item of the Clean up tab (SPEC §6 C1–C3), in the order the tab shows them.</summary>
public static class CleanupCatalog
{
    private static readonly string[] None = Array.Empty<string>();

    private static (string Code, IReadOnlyList<CleanupItem> List)? _items;

    /// <summary>The items in the current language (made again when the language changed: the window is rebuilt then).</summary>
    public static IReadOnlyList<CleanupItem> Items
    {
        get
        {
            var current = _items;
            if (current is { } c && c.Code == L.Code) return c.List;
            var list = Build();
            _items = (L.Code, list);
            return list;
        }
    }

    public static CleanupItem Get(string id) => Items.First(i => i.Id == id);

    private static IReadOnlyList<CleanupItem> Build() => new List<CleanupItem>
    {
        // ---- Safe
        new("desktop-caches", CleanupGroup.Safe, CleanupScope.PerProfile, CleanupMode.DeleteFiles,
            L.T("Claude's caches"), L.T("Your chats, sessions, settings and sign-in."), L.T("Nothing: Claude makes them again (it may start a little slower once)."),
            NeedsProfileClosed: true, NeedsNoCliForConfig: false, NeedsNothingRunning: false, DefaultDays: 0,
            Finders.DesktopCacheNames, Finders.DesktopCaches),
        new("old-logs", CleanupGroup.Safe, CleanupScope.PerProfile, CleanupMode.DeleteFiles,
            L.T("Old logs"), L.T("The logs of the last days."), L.T("Logs older than the days you choose."),
            false, false, false, 7, new[] { "*.log", "*/*.log", "*/*/*.log" }, Finders.OldLogs)
        { Roots = c => c.Profile?.Paths.LogDirs ?? Array.Empty<string>() },
        new("code-temp", CleanupGroup.Safe, CleanupScope.PerConfig, CleanupMode.DeleteFiles,
            L.T("Claude Code's temporary files"), L.T("Your sessions, settings, skills and sign-in."), L.T("Shell snapshots, telemetry waiting to be sent, caches and records of sessions that ended."),
            false, true, false, 0, Finders.CodeTempPatterns, Finders.CodeTemp),
        new("temp-claude", CleanupGroup.Safe, CleanupScope.Global, CleanupMode.DeleteFiles,
            L.T("Claude's files in the Windows temporary folder"), L.T("Everything of the last days."), L.T("Temporary files older than the days you choose."),
            false, false, true, 2, None, Finders.TempClaude),
        new("cli-nodejs-cache", CleanupGroup.Safe, CleanupScope.Global, CleanupMode.DeleteFiles,
            L.T("Claude Code's MCP logs"), L.T("The logs of the last days."), L.T("Logs of MCP servers older than the days you choose."),
            false, false, true, 7, None, Finders.CliNodejsCache),
        new("leftovers", CleanupGroup.Safe, CleanupScope.Global, CleanupMode.Quarantine,
            L.T("Leftovers of deleted profiles"), L.T("Every profile you have."), L.T("Logs of deleted profiles, and launchers that open nothing."),
            false, false, false, 0, None, Finders.Leftovers),
        new("replaced-launchers", CleanupGroup.Safe, CleanupScope.Global, CleanupMode.Quarantine,
            L.T("Old launchers replaced by shortcuts"), L.T("The shortcuts this app made."), L.T("The old scripts that opened the same profiles."),
            false, false, false, 0, None, Finders.ReplacedLaunchers),
        new("state-copies", CleanupGroup.Safe, CleanupScope.PerConfig, CleanupMode.DeleteFiles,
            L.T("Extra copies of Claude Code's settings file"), L.T("The settings file and its newest 3 copies."), L.T("Half-written temporary copies and older copies."),
            false, true, false, 0, new[] { "backups/.claude.json.backup.*", ".claude.json.tmp.*" }, Finders.StateCopies)
        { Roots = c => new[] { c.Profile?.Paths.CodeConfig, Finders.GlobalStateFolder(c) }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase) },
        new("partial-downloads", CleanupGroup.Safe, CleanupScope.PerProfile, CleanupMode.DeleteFiles,
            L.T("Interrupted Claude Code downloads"), L.T("Every Claude Code that works."), L.T("Downloads that stopped halfway."),
            true, false, false, 0, new[] { "claude-code/*/download.*.partial" }, Finders.PartialDownloads),

        // ---- Your call
        new("old-claude-code", CleanupGroup.YourCall, CleanupScope.PerProfile, CleanupMode.DeleteFiles,
            L.T("Old Claude Code versions"), L.T("The version Claude uses now, and any version a session is pinned to."), L.T("Older versions. Claude downloads a version again if it needs one."),
            true, false, false, 0, new[] { "claude-code/*" }, Finders.OldClaudeCode),
        new("old-file-history", CleanupGroup.YourCall, CleanupScope.PerConfig, CleanupMode.DeleteFiles,
            L.T("Old undo history"), L.T("Undo history of the last days."), L.T("Rewinding (undoing edits) in sessions older than the days you choose."),
            false, true, false, 30, new[] { "file-history/*" }, Finders.OldFileHistory),
        new("old-sessions", CleanupGroup.YourCall, CleanupScope.PerProfile, CleanupMode.ArchiveThenQuarantine,
            L.T("Old sessions"), L.T("Sessions used in the last days, and a backup of the old ones."), L.T("Old sessions from Claude's lists. They are backed up first and kept 7 days for undo."),
            true, true, false, 90, new[] { "projects/*/*", "file-history/*", "claude-code-sessions/*/*/local_*.json", "side-session-notes/*" }, Finders.OldSessions)
        { Roots = c => new[] { c.Profile?.Paths.CodeConfig, c.Profile?.Paths.DesktopData }.OfType<string>() },
        new("old-auto-backups", CleanupGroup.YourCall, CleanupScope.Global, CleanupMode.DeleteFiles,
            L.T("Old automatic backups"), L.T("Automatic backups of the last 7 days (an undo of a restore needs them)."), L.T("The copies of profiles a restore replaced, older than 7 days."),
            false, false, false, 7, None, Finders.OldAutoBackups),
        new("quarantine", CleanupGroup.YourCall, CleanupScope.Global, CleanupMode.DeleteFiles,
            L.T("Deleted items kept for undo"), L.T("Nothing of these items."), L.T("The undo of deleted profiles, sessions and cleaned items: they are deleted for good now."),
            false, false, false, 0, None, Finders.QuarantineHolders),
        new("old-backup-folders", CleanupGroup.YourCall, CleanupScope.Global, CleanupMode.Quarantine,
            L.T("Backup folders made by the old instructions"), L.T("Your profiles as they are now."), L.T("Claude-*-OldBackup-* folders on the desktop. One may be the only copy of a deleted profile."),
            false, false, false, 0, None, Finders.OldBackupFolders),

        // ---- Only shown
        new("cowork-vm", CleanupGroup.OnlyShown, CleanupScope.PerProfile, CleanupMode.Info,
            L.T("Cowork's virtual machine"), "", "", false, false, false, 0, None, Finders.CoworkVm)
        {
            Note = L.T("Claude manages this. Both ways to free it also delete things: Settings > This computer > System > Storage removes inactive chats and Cowork tasks you choose; Help > Troubleshooting > Delete Cowork Data and Restart removes all local Cowork sessions, tasks and memory. Local Cowork history exists only on this computer, so back up first."),
        },
        new("claude-code-current", CleanupGroup.OnlyShown, CleanupScope.PerProfile, CleanupMode.Info,
            L.T("The Claude Code version in use"), "", "", false, false, false, 0, None, Finders.ClaudeCodeCurrent),
        new("package-other-apps", CleanupGroup.OnlyShown, CleanupScope.Global, CleanupMode.Info,
            L.T("Other programs' data inside Claude"), "", "", false, false, false, 0, None, Finders.PackageOtherApps)
        { Note = L.T("Data of programs you ran inside Claude. Windows deletes it if Claude is uninstalled.") },
        new("largest-sessions", CleanupGroup.OnlyShown, CleanupScope.PerProfile, CleanupMode.Info,
            L.T("The largest sessions"), "", "", false, false, false, 0, None, Finders.LargestSessions),
    };
}
