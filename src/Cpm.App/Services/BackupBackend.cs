// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;

namespace Cpm.App.Services;

/// <summary>The backups' link to the real code: BackupPlanner, ArchiveWriter, ArchiveReader.Verify, BackupCatalog and
/// RestoreEngine. Writing, checking and undoing run in the JobRunner, one at a time.</summary>
public sealed class BackupBackend : IBackupBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _d;
    private readonly IDialogs? _dialogs;

    public BackupBackend(AppServices s, DiscoveryResult d, IDialogs? dialogs)
    {
        _s = s;
        _d = d;
        _dialogs = dialogs;
    }

    public IReadOnlyList<BackupProfileChoice> Profiles => _d.Profiles.Select(p => new BackupProfileChoice(p.Id, p.DisplayName)).ToList();

    public string BackupFolder
    {
        get
        {
            var saved = _s.Settings.Read("backupFolder");
            return !string.IsNullOrWhiteSpace(saved) && Path.IsPathFullyQualified(saved.Trim()) ? saved.Trim()
                : BackupFolderSuggestion.Suggest(BackupFolderSuggestion.ThisPc(), SystemRoot());
        }
    }

    public bool PasswordByDefault => _s.Settings.Read("passwordByDefault") != "0";
    public IDriveFacts Drives => _s.Drives;
    public string ClaudeDriveRoot => Path.GetPathRoot(_s.Roots.Home) ?? SystemRoot();

    public IReadOnlyList<string> FolderSuggestions =>
        BackupFolderSuggestion.ThisPc()
            .Where(d => d.Type is DriveType.Fixed or DriveType.Removable && d.FreeBytes >= 10L << 30)
            .OrderByDescending(d => d.FreeBytes)
            .Select(d => Path.Combine(d.Root, BackupFolderSuggestion.FolderName))
            .Take(4).ToList();

    public void SaveFolder(string folder)
    {
        if (Path.IsPathFullyQualified(folder)) _s.Settings.Write("backupFolder", folder);
    }

    private static string SystemRoot() => Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } r ? r : @"C:\";

    private RunningDetector Run() => new(_s.Platform, _d.Layout.MainDesktopData);

    private BackupPlanner Planner() => new(_s.Roots, Run(), new SessionIndex(_s.Roots, _s.UtcNow), _s.Drives)
    {
        OtherDataFolders = _d.Profiles.SelectMany(p => new[] { p.Paths.DesktopData, p.Paths.CodeConfig, p.Paths.CodeGlobalState })
            .OfType<string>().Append(_s.Paths.DataDir).ToList(),
    };

    private BackupRequest Request(BackupOptions o)
    {
        var profiles = o.ProfileIds.Select(id => _d.Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
                                                 ?? throw new InvalidOperationException(L.F("The profile {0} was not found. Press F5 and try again.", id))).ToList();
        return new BackupRequest(profiles, o.Preset, o.OnlySessionIds, o.Folder, o.Password, o.IncludeFileHistory, o.IncludeCoworkFiles,
            false, o.Hint, o.SkipDesktopFor);
    }

    public Task<BackupPlan> PlanAsync(BackupOptions o, CancelFlag? c = null) => Task.Run(() => Planner().Plan(Request(o), c ?? new CancelFlag()));

    public Task<IReadOnlyList<BackupProfileChoice>> RunningAsync(IReadOnlyList<string> ids) => Task.Run(() =>
    {
        var run = Run();
        return (IReadOnlyList<BackupProfileChoice>)_d.Profiles
            .Where(p => ids.Contains(p.Id, StringComparer.OrdinalIgnoreCase) && p.Paths.DesktopData != null && Directory.Exists(p.Paths.DesktopData))
            .Select(p => (Profile: p, State: run.GetState(p)))
            .Where(x => x.State is RunState.Running or RunState.Unknown)
            .Select(x => new BackupProfileChoice(x.Profile.Id, x.Profile.DisplayName, StateUnknown: x.State == RunState.Unknown)).ToList();
    });

    public Task<bool> CloseAsync(string id)
    {
        var p = _d.Profiles.FirstOrDefault(x => x.Id == id);
        if (p == null || _dialogs == null) return Task.FromResult(p == null);
        var closer = new ClaudeCloser(Run(), _s.Platform);
        var vm = new CloseClaudeViewModel(p.DisplayName,
            flag => closer.WaitUntilClosedAsync(p, TimeSpan.FromMinutes(10), flag),
            () => closer.ForceClose(p));
        return _dialogs.ShowCloseClaudeAsync(vm);
    }

    public Task<JobResult> WriteAsync(BackupOptions o, IProgressSink sink) => _s.Jobs.Run("backup", (c, p) =>
    {
        RememberFolder(o.Folder);   // so a half-written file left there by a crash is found at the next start
        var req = Request(o);
        var plan = Planner().Plan(req, c);   // Cancel works while it plans too
        var writer = new ArchiveWriter(_s.Registry, _s.Platform, Run(), _s.Paths) { MemorySource = _s.Memory };
        var result = writer.Write(req, plan, c, p);
        Checks().Record(result.ArchivePath, ok: true, _s.UtcNow());   // the writer checked it before giving it its name
        _s.Activity.Add("backup", string.Join(", ", req.Profiles.Select(x => x.Id))
                                  + (o.Password != null ? " (password)" : ""));
        return new JobResult(JobOutcome.Done, null, result);
    }, sink);

    public void Cancel() => _s.Jobs.Cancel();

    public Task<JobResult> CheckAsync(string path, string? password, IProgressSink sink) => _s.Jobs.Run("check backup", (c, p) =>
    {
        try
        {
            using var r = ArchiveReader.Open(path, password);
            var v = r.Verify(c, p);
            Checks().Record(path, v.Ok, _s.UtcNow());
            return new JobResult(JobOutcome.Done, null, v);
        }
        catch (Exception e) when (ArchiveReader.IsReadFailure(e))
        {
            // The drive or the network failed: nothing is known about the content, so nothing is recorded.
            return new JobResult(JobOutcome.Failed, e.Message, BackupCatalog.Unreadable);
        }
        catch (DamagedArchiveException e)
        {
            // Damage found while opening (start, header, directory, manifest) is a check result like a bad file.
            Checks().Record(path, ok: false, _s.UtcNow());
            return new JobResult(JobOutcome.Done, e.Message, new VerifyResult(false, new[] { e.Message }));
        }
    }, sink);

    public void DeleteSession(SessionInfo session, CancelFlag cancel)
    {
        var profile = _d.Profiles.Single(p => p.Id == session.ProfileId);
        var guard = _s.Guard(_d, _s.ShortcutTarget().Exe);
        SessionRemoval.Remove(profile, session, new SessionIndex(_s.Roots), Run(), guard, new Quarantine(_s.Paths, guard), cancel);
    }

    public void DeleteBackup(BackupEntry entry, CancelFlag cancel)
    {
        var path = Path.GetFullPath(entry.Path);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(BackupFolder));
        if (entry.Automatic || Path.GetDirectoryName(path) != folder || !File.Exists(path)
            || !Path.GetExtension(path).Equals(".cpm", StringComparison.OrdinalIgnoreCase) || SafeFs.IsReparsePoint(path))
            throw new GuardRefusedException(path, "invalid path");
        var guard = _s.Guard(_d, _s.ShortcutTarget().Exe);
        guard.AllowForClean(folder, new[] { "*.cpm" });
        cancel.ThrowIfSet();
        new Quarantine(_s.Paths, guard).Move(path, Path.GetFileName(path), GuardIntent.Clean, allowBackupFileCopy: true);
    }

    public void ShowInFolder(string path)
    {
        // A backup file is shown selected in its folder; an automatic backup is a folder of its own.
        if (File.Exists(path) || Directory.Exists(path)) _s.Platform.OpenFolder(path);
    }

    public Task<IReadOnlyList<BackupEntry>> ListAsync()
    {
        var folder = BackupFolder;
        var auto = _s.Paths.AutomaticBackupsDir;
        var checks = Checks();
        return Task.Run(() => checks.Apply(BackupCatalog.List(folder, Directory.Exists(auto) ? Directory.GetDirectories(auto) : Array.Empty<string>())));
    }

    public Task<IReadOnlyList<FinishedRestore>> UndoableAsync() => Task.Run(() => RestoreEngine.ListUndoable(_s.Paths.JournalDir, _s.UtcNow()));

    public FinishedRestore? RestoreOf(BackupEntry automatic, IReadOnlyList<FinishedRestore> undoable)
    {
        var folder = Path.GetFullPath(automatic.Path).TrimEnd('\\', '/');
        foreach (var f in undoable.Where(x => x.Target == RestoreTarget.Replace))
        {
            var j = RestoreJournal.Load(f.JournalPath);
            if (j != null && j.Moves.Any(m => m.Kind == "autobackup" && Path.GetDirectoryName(m.To) is { } d
                                              && string.Equals(Path.GetFullPath(d).TrimEnd('\\', '/'), folder, StringComparison.OrdinalIgnoreCase)))
                return f;
        }
        return null;
    }

    public async Task<string?> UndoAsync(FinishedRestore f)
    {
        var r = await _s.Jobs.Run("undo restore", (c, _) =>
        {
            // A restore as a new profile made its icon and shortcuts after the files: they go with the profile.
            var made = f.Target == RestoreTarget.NewProfile
                ? _d.Profiles.FirstOrDefault(p => string.Equals(p.Id, f.ProfileId, StringComparison.OrdinalIgnoreCase)) : null;
            Engine().UndoCompleted(f, c);
            if (made != null) RemoveIconAndShortcuts(made);
            _s.Activity.Add("undo restore", f.ProfileId);
            return new JobResult(JobOutcome.Done, null);
        }, new NoProgress());
        return r.Outcome == JobOutcome.Done ? null : r.Outcome == JobOutcome.Cancelled ? L.T("The undo was stopped.") : r.Message;
    }

    private void RemoveIconAndShortcuts(Profile p)
    {
        var (exe, _) = _s.ShortcutTarget();
        try { Shortcuts.Remove(p, _s.Roots, _s.Platform, _s.Guard(_d, exe)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var icon = ProfileIcons.PathFor(_s.Paths.IconsDir, p.Id);
        try { if (File.Exists(icon)) File.Delete(icon); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public string? HintOf(string path)
    {
        try { return ArchiveReader.ReadHint(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool FolderExists(string path) => Directory.Exists(path);

    public long? LowMemoryFreeMb()
    {
        var m = _s.Memory != null ? MemoryGuard.Check(_s.Memory) : MemoryGuard.Check();
        return m.IsLow ? m.FreeMb : null;
    }

    /// <summary>The setting that lists the last folders backups were written to.</summary>
    public const string RecentFoldersKey = "recentBackupFolders";

    private void RememberFolder(string folder)
    {
        var list = RecentFolders(_s).Where(f => !string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)).Prepend(folder).Take(5);
        _s.Settings.Write(RecentFoldersKey, string.Join("|", list));
    }

    /// <summary>The saved backup folder and the last folders backups were written to.</summary>
    public static IReadOnlyList<string> RecentFolders(AppServices s) =>
        (s.Settings.Read(RecentFoldersKey) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified).ToList();

    private BackupChecks Checks() => new(Path.Combine(_s.Paths.DataDir, "backup-checks.json"));

    private RestoreEngine Engine()
    {
        var (exe, _) = _s.ShortcutTarget();
        var guard = _s.Guard(_d, exe);
        return new RestoreEngine(_s.Roots, _s.Paths, _s.Platform, guard, _s.Registry, Run(), new Quarantine(_s.Paths, guard)) { Clock = _s.UtcNow };
    }

    /// <summary>Removes finished restores and automatic backups older than 7 days (at start; nothing a restore still needs).</summary>
    public static void PurgeExpired(AppServices s, DiscoveryResult d)
    {
        var (exe, _) = s.ShortcutTarget();
        var guard = s.Guard(d, exe);
        new RestoreEngine(s.Roots, s.Paths, s.Platform, guard, s.Registry, new RunningDetector(s.Platform, d.Layout.MainDesktopData),
            new Quarantine(s.Paths, guard)) { Clock = s.UtcNow }.PurgeExpired();
    }

    private sealed class NoProgress : IProgressSink
    {
        public void Report(JobProgress p) { }
    }
}
