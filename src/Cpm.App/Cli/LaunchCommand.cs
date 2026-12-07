// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.ComponentModel;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.App.Cli;

/// <summary>
/// "--launch &lt;id&gt;" (what a profile shortcut runs): opens Claude as the profile, with no window of our own.
/// Exit codes: 0 started, 1 failed, 2 no such profile, 3 the profile is being restored, 4 Claude is not installed.
/// </summary>
public static class LaunchCommand
{
    public static int Run(string profileId, UserRoots r, IPlatform p, Action<string>? showError = null)
    {
        var paths = new AppPaths(r, p.Os);
        var log = new ActivityLog(paths.ActivityLogFile, r);
        showError ??= NativeMessage.ShowError;

        int Fail(int code, string message)
        {
            log.Add("launch", message);
            showError(message);
            return code;
        }

        try
        {
            // Folders made from inside Claude's package view would land in its private copy: start again outside.
            if (p.IsInsideClaudePackageView())
            {
                if (Environment.ProcessPath != null && p.RelaunchOutsideClaude(Environment.ProcessPath, Shortcuts.Arguments(profileId)))
                    return 0;
                return Fail(1, L.T("Claude could not be opened from here. Use the profile's shortcut instead."));
            }

            var d = new ProfileDiscovery(r, p, new ProfileRegistry(paths.RegistryFile)).Discover();
            var cmp = p.Os == OsKind.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var profile = d.Profiles.FirstOrDefault(x => string.Equals(x.Id, profileId, cmp));
            if (profile == null || (profile.Kind != ProfileKind.Main && profile.Paths.DesktopData == null))
                return Fail(2, L.F("There is no Claude profile called \"{0}\". Open Profile Manager for Claude to see your profiles.", profileId));
            if (RestoreJournal.IsBusy(paths.JournalDir, profile.Id))
                return Fail(3, L.F("{0} is being restored. Wait until the restore finishes, then open it again.", profile.DisplayName));

            var install = p.DetectClaude();
            if (install.Kind == InstallKind.None || install.LauncherPath == null)
                return Fail(4, L.T("Claude is not installed on this PC. Install Claude, then try again."));

            // SPEC R14: folders first. Skipped in safe mode, where the app changes nothing.
            if (!d.Layout.SafeMode)
            {
                var guard = PathGuard.Create(r, paths, d.Layout.MainDesktopData, d.Profiles[0].Paths.CodeConfig,
                    install.PackageFamily ?? "", Environment.ProcessPath ?? "", link => p.ReadShortcut(link)?.Target);
                Launcher.EnsureFolders(profile, r, guard, p.Os);
            }

            var spec = Launcher.Build(profile, install, p.Os, p.UserEnvironmentVariable(Launcher.ConfigDirVariable));
            p.StartProcess(spec.Exe, spec.Args, spec.Env);
            log.Add("launch", profile.Id);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            return Fail(1, L.F("Claude could not be opened: {0}", e.Message));
        }
    }
}
