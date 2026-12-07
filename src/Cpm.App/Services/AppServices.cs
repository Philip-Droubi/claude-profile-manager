// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.App;

/// <summary>
/// Everything the view models reach outside themselves: the user folders, the platform, the app's own files, the
/// job runner and the clock. Tests build one over a FakeHome and a FakePlatform; demo mode has none.
/// </summary>
public sealed class AppServices
{
    private AppServices(UserRoots roots, IPlatform platform, Func<DateTime> utcNow)
    {
        Roots = roots;
        Platform = platform;
        UtcNow = utcNow;
        Paths = new AppPaths(roots, platform.Os);
        Registry = new ProfileRegistry(Paths.RegistryFile);
        Settings = new AppSettings(Paths.SettingsFile);
        Activity = new ActivityLog(Paths.ActivityLogFile, roots);
        Hkcu = new Cpm.Core.Install.FileRegistry(Path.Combine(Paths.DataDir, "registry.json"));
    }

    public UserRoots Roots { get; }
    public IPlatform Platform { get; }
    public AppPaths Paths { get; }
    public ProfileRegistry Registry { get; }
    public AppSettings Settings { get; }
    public ActivityLog Activity { get; }

    /// <summary>One job that changes files at a time (backup, restore, delete, clean up).</summary>
    public JobRunner Jobs { get; } = new();

    /// <summary>The current user's registry for the installer: a file in the app's data folder unless the app set the
    /// real one (never in tests or with --sandbox).</summary>
    public Cpm.Core.Install.IRegistry Hkcu { get; set; }

    public Func<DateTime> UtcNow { get; }

    /// <summary>Free space, format and sync folders of the drives backups go to (tests give made-up ones).</summary>
    public IDriveFacts Drives { get; set; } = new DriveFacts();

    /// <summary>The memory reading a backup pauses on between files (null: this PC's; tests give a calm one).</summary>
    public Func<(long freeMb, long appMb)>? Memory { get; set; }

    /// <summary>What shortcuts start: the installed copy when there is one, otherwise this running copy.</summary>
    public (string Exe, bool Installed) ShortcutTarget()
    {
        var installed = Path.Combine(Paths.InstallDir, Path.GetFileName(Environment.ProcessPath ?? "ClaudeProfileManager.exe"));
        return File.Exists(installed) ? (installed, true) : (Environment.ProcessPath ?? installed, false);
    }

    /// <summary>The path guard for this PC's layout, as the last discovery found it.</summary>
    public PathGuard Guard(DiscoveryResult d, string appExe) =>
        PathGuard.Create(Roots, Paths, d.Layout.MainDesktopData, d.Profiles.Count > 0 ? d.Profiles[0].Paths.CodeConfig : null,
            Platform.DetectClaude().PackageFamily ?? "", appExe, link => Platform.ReadShortcut(link)?.Target);

    public static AppServices Create(UserRoots roots, IPlatform platform, Func<DateTime>? utcNow = null) =>
        new(roots, platform, utcNow ?? (() => DateTime.UtcNow));
}
