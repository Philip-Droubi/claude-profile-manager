// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Update;

namespace Cpm.Core.Install;

/// <summary>What an uninstall would meet: why it cannot run now, and the data it would keep unless asked.</summary>
public sealed record UninstallPlan(IReadOnlyList<string> Blockers, long QuarantineBytes, long AutomaticBackupBytes, int KeptItems);

/// <summary>
/// "Install on this PC" for the current user (no admin): the exe in %LOCALAPPDATA%\Programs\Claude Profile Manager, a
/// Start menu and a desktop shortcut, the Settings > Apps entry, and the profile shortcuts pointed at the installed copy.
/// Uninstall removes only those; the profiles and Claude's data always stay.
/// </summary>
public sealed class Installer
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ClaudeProfileManager";
    public const string ExeName = "ClaudeProfileManager.exe";

    private readonly IRegistry _reg;
    private readonly UserRoots _r;
    private readonly AppPaths _app;
    private readonly IPlatform _p;
    private readonly PathGuard _g;
    private readonly JobRunner? _jobs;
    private readonly Func<bool> _journalOpen;

    public Installer(IRegistry reg, UserRoots r, AppPaths app, IPlatform p, PathGuard g, JobRunner? jobs = null, Func<bool>? journalOpen = null)
    {
        _reg = reg;
        _r = r;
        _app = app;
        _p = p;
        _g = g;
        _jobs = jobs;
        _journalOpen = journalOpen ?? (() => RestoreEngine.FindUnfinished(app.JournalDir) != null);
    }

    public string InstalledExe => Path.Combine(_app.InstallDir, ExeName);
    public bool IsInstalled => File.Exists(InstalledExe) && _reg.ReadKey(UninstallKey) != null;

    private IEnumerable<string> AppShortcuts()
    {
        yield return Path.Combine(_r.Desktop, PathGuard.AppShortcutName);
        if (_r.StartMenuPrograms.Length > 0) yield return Path.Combine(_r.StartMenuPrograms, PathGuard.AppShortcutName);
    }

    /// <summary>The profile shortcuts this app made ("--launch"), on the desktop and in the Start menu folder.</summary>
    private IEnumerable<(string Link, ShortcutSpec Spec)> ProfileShortcuts()
    {
        var places = new List<string> { _r.Desktop };
        if (_r.StartMenuPrograms.Length > 0) places.Add(Path.Combine(_r.StartMenuPrograms, PathGuard.StartMenuFolderName));
        foreach (var dir in places.Where(Directory.Exists))
            foreach (var link in Directory.EnumerateFiles(dir, "*.lnk"))
            {
                if (Path.GetFileName(link).Equals(PathGuard.AppShortcutName, StringComparison.OrdinalIgnoreCase)) continue;
                var s = _p.ReadShortcut(link);
                if (s != null && Path.GetFileName(s.Target).Equals(ExeName, StringComparison.OrdinalIgnoreCase)
                    && s.Arguments.StartsWith("--launch", StringComparison.Ordinal))
                    yield return (link, s);
            }
    }

    private void Require(string path, GuardIntent intent)
    {
        var check = _g.Check(path, intent);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
    }

    /// <summary>Copies the exe into the install folder and makes the shortcuts and the Apps entry.</summary>
    public void Install(string currentExe, string? version = null)
    {
        if (_p.Os != OsKind.Windows) throw new PlatformNotSupportedException(L.T("Installing is for Windows only."));
        var target = InstalledExe;
        Require(_app.InstallDir, GuardIntent.Install);
        Require(target, GuardIntent.Install);
        Directory.CreateDirectory(_app.InstallDir);
        if (!Path.GetFullPath(currentExe).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            File.Copy(currentExe, target, overwrite: true);

        foreach (var link in AppShortcuts())
        {
            Require(link, GuardIntent.Install);
            _p.CreateShortcut(new ShortcutSpec(link, target, "", target, "Profile Manager for Claude", _app.InstallDir));
        }
        version ??= VersionText.Parse(FileVersionInfo.GetVersionInfo(target).ProductVersion)?.ToString(2) ?? "";
        _reg.WriteKey(UninstallKey, new Dictionary<string, object>
        {
            ["DisplayName"] = "Profile Manager for Claude",
            ["DisplayVersion"] = version,
            ["Publisher"] = "Philip Droubi",
            ["DisplayIcon"] = target,
            ["InstallLocation"] = _app.InstallDir,
            ["UninstallString"] = "\"" + target + "\" --uninstall",
            ["NoModify"] = 1,
            ["NoRepair"] = 1,
            ["EstimatedSize"] = (int)(new FileInfo(target).Length / 1024),
        });

        // The profile shortcuts start the installed copy from now on, so they keep working when the download is deleted.
        foreach (var (link, s) in ProfileShortcuts().ToList())
            if (!s.Target.Equals(target, StringComparison.OrdinalIgnoreCase) && _g.Check(link, GuardIntent.CreateProfile).Allowed)
                _p.CreateShortcut(s with { Target = target, WorkingDir = _app.InstallDir });
    }

    /// <summary>Why it cannot uninstall now (a task runs, a restore did not finish), and what it keeps by default.</summary>
    public UninstallPlan PlanUninstall()
    {
        var blockers = new List<string>();
        if (_jobs?.IsBusy == true) blockers.Add(L.T("A task is running. Wait until it finishes, then uninstall."));
        if (_journalOpen()) blockers.Add(L.T("A restore did not finish. Open the app, finish or undo it, then uninstall."));
        return new UninstallPlan(blockers, Bytes(_app.QuarantineDir), Bytes(_app.AutomaticBackupsDir), Items(_app.QuarantineDir) + Items(_app.AutomaticBackupsDir));
    }

    private static long Bytes(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

    private static int Items(string dir) => Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).Count() : 0;

    /// <summary>Removes the app's shortcuts, Apps entry and install folder; with the user's yes, the profile shortcuts
    /// (they would stop working) and the deleted items and automatic backups. When the app runs from the install folder,
    /// a hidden command removes the folder after it exits.</summary>
    public void Uninstall(UninstallPlan plan, bool removeProfileShortcuts, bool deleteKeptData, string? runningExe = null)
    {
        var now = PlanUninstall();
        if (plan.Blockers.Count > 0 || now.Blockers.Count > 0)
            throw new InvalidOperationException(string.Join(" ", plan.Blockers.Concat(now.Blockers).Distinct()));

        foreach (var link in AppShortcuts())
            if (File.Exists(link) && _g.Check(link, GuardIntent.Install).Allowed) File.Delete(link);

        if (removeProfileShortcuts)
        {
            foreach (var (link, _) in ProfileShortcuts().ToList())
                if (_g.Check(link, GuardIntent.DeleteProfile).Allowed) File.Delete(link);
            var folder = Path.Combine(_r.StartMenuPrograms, PathGuard.StartMenuFolderName);
            if (_r.StartMenuPrograms.Length > 0 && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()
                && _g.Check(folder, GuardIntent.DeleteProfile).Allowed)
                Directory.Delete(folder);
        }

        if (deleteKeptData)
        {
            _g.AllowForClean(_app.DataDir, new[] { "quarantine/*", "automatic-backups/*" });
            foreach (var dir in new[] { _app.QuarantineDir, _app.AutomaticBackupsDir }.Where(Directory.Exists))
            {
                foreach (var d in Directory.EnumerateDirectories(dir).ToList()) SafeFs.RemoveTree(d, _g, GuardIntent.Clean, everything: true);
                foreach (var f in Directory.EnumerateFiles(dir).ToList())
                    if (_g.Check(f, GuardIntent.Clean).Allowed) File.Delete(f);
            }
        }

        _reg.DeleteKey(UninstallKey);

        // Only the app's own folder, and only when it is where the installer puts it.
        var install = Path.GetFullPath(_app.InstallDir).TrimEnd(Path.DirectorySeparatorChar);
        if (!install.EndsWith(Path.Combine("Programs", "Claude Profile Manager"), StringComparison.OrdinalIgnoreCase)
            || !Directory.Exists(install) || !_g.Check(install, GuardIntent.Install).Allowed) return;
        var fromThere = runningExe != null && Path.GetFullPath(runningExe).StartsWith(install + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (fromThere) _p.StartHidden("cmd.exe", new[] { "/c", "timeout", "4", "&", "rd", "/s", "/q", install });
        else Directory.Delete(install, recursive: true);
    }
}
