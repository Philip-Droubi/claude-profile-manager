// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Paths;

/// <summary>Where the app keeps its own files. Folders are not created here; whoever writes creates them.</summary>
public sealed class AppPaths
{
    public AppPaths(UserRoots r, OsKind os)
    {
        DataDir = Path.Combine(r.LocalAppData, "ClaudeProfileManager");
        SettingsFile = Path.Combine(DataDir, "settings.ini");
        RegistryFile = Path.Combine(DataDir, "profiles.json");
        LogsDir = Path.Combine(DataDir, "logs");
        QuarantineDir = Path.Combine(DataDir, "quarantine");
        QuarantineIndex = Path.Combine(QuarantineDir, "index.json");
        JournalDir = Path.Combine(DataDir, "journal");
        StagingDir = Path.Combine(DataDir, "staging");
        BackupStagingDir = Path.Combine(DataDir, "backup-staging");
        AutomaticBackupsDir = Path.Combine(DataDir, "automatic-backups");
        IconsDir = Path.Combine(DataDir, "icons");
        InstallDir = os == OsKind.Mac
            ? Path.Combine(r.LocalPrograms, "Profile Manager for Claude.app")
            : Path.Combine(r.LocalPrograms, "Claude Profile Manager");
    }

    public string DataDir { get; }
    public string SettingsFile { get; }
    public string RegistryFile { get; }
    public string LogsDir { get; }
    public string ActivityLogFile => Path.Combine(LogsDir, "activity.log");
    public string QuarantineDir { get; }
    public string QuarantineIndex { get; }
    public string JournalDir { get; }
    public string StagingDir { get; }

    /// <summary>Where a backup copies an app's data aside (apart from the restores' staging, which their clean-up sweeps).</summary>
    public string BackupStagingDir { get; }
    public string AutomaticBackupsDir { get; }
    public string IconsDir { get; }
    public string InstallDir { get; }
}
