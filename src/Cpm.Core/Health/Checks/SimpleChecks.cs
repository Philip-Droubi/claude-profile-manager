// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.Core.Health.Checks;

/// <summary>Claude Desktop: how it is installed, its version, and (Store install) whether its command is turned on.</summary>
public sealed class ClaudeInstalledCheck : ICheck
{
    public string Id => "claude-installed";

    public HealthCheck Run(HealthContext ctx)
    {
        var i = ctx.Install;
        var title = L.T("Claude Desktop");
        if (i.Kind == InstallKind.None)
            return new HealthCheck(Id, HealthStatus.Problem, title,
                L.T("Claude Desktop is not installed. Get it from claude.ai/download or the Microsoft Store, open it once, then press Check again."), null);
        var kind = i.Kind == InstallKind.Msix ? L.T("Microsoft Store") : L.T("Standalone");
        var version = i.Version != null ? L.Ltr(i.Version) : L.T("version unknown");
        if (i.Kind == InstallKind.Msix && i.LauncherPath == null)
            return new HealthCheck(Id, HealthStatus.Attention, title,
                L.F("{0} · {1}. Its command (the app execution alias) is turned off, so the profiles cannot open it. Turn it on in Settings > Apps > Advanced app settings > App execution aliases.", kind, version), null);
        return new HealthCheck(Id, HealthStatus.Ok, title, L.F("{0} · {1}", kind, version), null);
    }

    public bool Fix(HealthContext ctx) => false;
}

/// <summary>Safe mode (SPEC R11): a Claude layout this app does not know is only read.</summary>
public sealed class LayoutKnownCheck : ICheck
{
    public string Id => "layout-known";

    public HealthCheck Run(HealthContext ctx)
    {
        var l = ctx.Discovery.Layout;
        return l.SafeMode
            ? new HealthCheck(Id, HealthStatus.Problem, L.T("How Claude keeps its files"),
                L.T("This Claude version stores data in a way this app doesn't know yet. Backups, restores, cleaning and deleting are turned off to keep your data safe. Look for an update of this app.")
                + (l.Reason != null ? " " + l.Reason : ""), null)
            : new HealthCheck(Id, HealthStatus.Ok, L.T("How Claude keeps its files"), L.F("Known: {0}", l.Kind.ToString()), null);
    }

    public bool Fix(HealthContext ctx) => false;
}

/// <summary>SPEC R12: opened from inside Claude, the app sees Claude's package view of the files.</summary>
public sealed class InsideClaudeCheck : ICheck
{
    public string Id => "inside-claude";

    public HealthCheck Run(HealthContext ctx) => ctx.Platform.IsInsideClaudePackageView()
        ? new HealthCheck(Id, HealthStatus.Problem, L.T("Opened inside Claude"),
            L.T("This app was opened from inside Claude, so Windows shows it a different view of your files. Reopen it correctly."), "reopen")
        : new HealthCheck(Id, HealthStatus.Ok, L.T("Opened inside Claude"), L.T("No: the app sees your real files."), null);

    public bool Fix(HealthContext ctx) => ctx.Platform.RelaunchOutsideClaude(ctx.AppExe, "");
}

/// <summary>A profile Windows keeps inside Claude's package folder: deleted with Claude if it is uninstalled.</summary>
public sealed class ProfileInPackageFolderCheck : ICheck
{
    public string Id => "profile-in-package-folder";

    public HealthCheck Run(HealthContext ctx)
    {
        var inside = ctx.Discovery.Profiles.Where(p => p.Paths.DesktopDataVirtualized).ToList();
        var title = L.T("Profiles inside Claude's package folder");
        return inside.Count == 0
            ? new HealthCheck(Id, HealthStatus.Ok, title, L.T("None: every profile is in its own folder."), null)
            : new HealthCheck(Id, HealthStatus.Attention, title,
                L.F("Windows keeps {0} inside Claude's package folder: uninstalling Claude deletes it. Back it up now; moving it out comes in a later version.",
                    string.Join(", ", inside.Select(p => p.DisplayName))), "backup") { ProfileIds = inside.Select(p => p.Id).ToList() };
    }

    public bool Fix(HealthContext ctx) => false;   // the tab opens the back-up wizard
}

/// <summary>
/// A profile's launcher that opens nothing. Our shortcut whose app moved: Fix makes the shortcuts again. An old script
/// whose folder is gone: said, with where to go (Clean up takes the script, the card's menu makes a working shortcut);
/// no Fix, as the old shortcut that starts the script is not this app's to replace.
/// </summary>
public sealed class LauncherBrokenCheck : ICheck
{
    public string Id => "launcher-broken";

    private static bool HasDesktop(Profile p) => p.Kind != ProfileKind.CodeOnly && p.Paths.DesktopData != null;

    internal static List<Profile> MovedApp(HealthContext ctx) => ctx.Discovery.Profiles.Where(p => HasDesktop(p) &&
        p.Shortcuts.Any(link => ctx.Platform.ReadShortcut(link) is { } s && s.Arguments.Contains("--launch", StringComparison.OrdinalIgnoreCase)
                                && !File.Exists(s.Target))).ToList();

    private static List<Profile> OldScripts(HealthContext ctx) => ctx.Discovery.Profiles.Where(p => p.Launchers.Any(l => l.Broken)).ToList();

    public HealthCheck Run(HealthContext ctx)
    {
        var moved = MovedApp(ctx);
        var scripts = OldScripts(ctx);
        var title = L.T("Shortcuts and launchers");
        if (moved.Count == 0 && scripts.Count == 0) return new HealthCheck(Id, HealthStatus.Ok, title, L.T("Every profile's launcher works."), null);
        var parts = new List<string>();
        if (moved.Count > 0)
            parts.Add(L.F("The shortcuts of {0} open nothing (this app was moved). Fix makes them again.", string.Join(", ", moved.Select(p => p.DisplayName))));
        if (scripts.Count > 0)
            parts.Add(L.F("The old launcher script of {0} opens nothing. Clean up removes it (Leftovers of deleted profiles); Make the shortcuts again on the profile's card gives it a working shortcut.",
                string.Join(", ", scripts.Select(p => p.DisplayName))));
        return new HealthCheck(Id, HealthStatus.Attention, title, string.Join(" ", parts), moved.Count > 0 ? Id : null);
    }

    public bool Fix(HealthContext ctx)
    {
        var moved = MovedApp(ctx);
        foreach (var p in moved) ctx.RequireNoRestore(p);
        foreach (var p in moved) ShortcutMissingCheck.Make(ctx, p);
        return true;
    }
}

/// <summary>An extra profile with no shortcut (Windows: desktop and Start menu "Claude &lt;name&gt;").</summary>
public sealed class ShortcutMissingCheck : ICheck
{
    public string Id => "shortcut-missing";

    private static List<Profile> Missing(HealthContext ctx) => ctx.Platform.Os != OsKind.Windows ? new List<Profile>()
        : ctx.Discovery.Profiles.Where(p => p.Kind == ProfileKind.Extra && p.Shortcuts.Count == 0).ToList();

    public HealthCheck Run(HealthContext ctx)
    {
        var missing = Missing(ctx);
        var title = L.T("Profile shortcuts");
        // Said, not alarmed: a profile can be made without shortcuts on purpose.
        return missing.Count == 0
            ? new HealthCheck(Id, HealthStatus.Ok, title, L.T("Every extra profile has a shortcut."), null)
            : new HealthCheck(Id, HealthStatus.Info, title, L.F("No shortcut for {0}. Fix makes one on the desktop and in the Start menu.", string.Join(", ", missing.Select(p => p.DisplayName))), Id);
    }

    public bool Fix(HealthContext ctx)
    {
        var missing = Missing(ctx);
        foreach (var p in missing) ctx.RequireNoRestore(p);
        foreach (var p in missing) Make(ctx, p);
        return true;
    }

    internal static void Make(HealthContext ctx, Profile p)
    {
        var icon = ctx.Icons.Make(p.Id, p.DisplayName, p.Registered?.Color ?? ProfileColors.Default(p.Id));
        Shortcuts.Remove(p, ctx.Roots, ctx.Platform, ctx.Guard);
        Shortcuts.Create(p, ctx.AppExe, icon, desktop: true, startMenu: true, ctx.Roots, ctx.Platform, ctx.Guard);
    }
}

/// <summary>A user-wide CLAUDE_CONFIG_DIR sends every profile's Claude Code to one folder.</summary>
public sealed class UserConfigDirCheck : ICheck
{
    public string Id => "user-config-dir";

    public HealthCheck Run(HealthContext ctx)
    {
        var v = ctx.Platform.UserEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var title = L.T("CLAUDE_CONFIG_DIR for your user");
        return string.IsNullOrWhiteSpace(v)
            ? new HealthCheck(Id, HealthStatus.Ok, title, L.T("Not set: each profile uses its own Claude Code folder."), null)
            : new HealthCheck(Id, HealthStatus.Attention, title,
                L.F("It is set to {0} for your whole user, so a Claude opened outside this app uses that folder. The profiles opened by this app still get their own. This app does not change your environment; remove it in Settings > System > About > Advanced system settings > Environment Variables if you did not set it on purpose.", L.LtrPath(v)), null);
    }

    public bool Fix(HealthContext ctx) => false;
}

/// <summary>The system drive under 10 GB free: Claude and its updates need room.</summary>
public sealed class LowDiskCheck : ICheck
{
    public const long Limit = 10L << 30;
    public string Id => "low-disk";

    public HealthCheck Run(HealthContext ctx)
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } r ? r : Path.GetPathRoot(ctx.Roots.Home) ?? "/";
        long free;
        try { free = ctx.Drives?.For(root).FreeBytes ?? new DriveInfo(root).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { free = -1; }
        var title = L.T("Free space on the system drive");
        var gb = (free / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
        if (free < 0) return new HealthCheck(Id, HealthStatus.Info, title, L.T("Could not be read."), null);
        return free < Limit
            ? new HealthCheck(Id, HealthStatus.Attention, title, L.F("Only {0} GB free on {1}. Claude's updates and the Cowork VM need room: the Clean up tab shows what can go.", gb, L.Ltr(root)), null)
            : new HealthCheck(Id, HealthStatus.Ok, title, L.F("{0} GB free on {1}", gb, L.Ltr(root)), null);
    }

    public bool Fix(HealthContext ctx) => false;
}

/// <summary>Claude's version changed since the last run: its folders are found again.</summary>
public sealed class ClaudeUpdatedCheck : ICheck
{
    public const string Key = "lastClaudeVersion";
    public string Id => "claude-updated";

    public HealthCheck Run(HealthContext ctx)
    {
        var now = ctx.Install.Version;
        var last = ctx.Settings.Read(Key);
        var title = L.T("Claude updates");
        if (now == null || last == null || last == now)
            return new HealthCheck(Id, HealthStatus.Ok, title, now != null ? L.F("Claude {0}, as at the last check.", L.Ltr(now)) : L.T("No version to compare."), null);
        return new HealthCheck(Id, HealthStatus.Attention, title,
            L.F("Claude was updated from {0} to {1}. An update can change where Claude keeps things: Fix finds the profiles again and remembers this version.", L.Ltr(last), L.Ltr(now)), Id);
    }

    /// <summary>Remembers the version (the tab then finds the profiles again).</summary>
    public bool Fix(HealthContext ctx)
    {
        if (ctx.Install.Version is { } v) ctx.Settings.Write(Key, v);
        return true;
    }
}
