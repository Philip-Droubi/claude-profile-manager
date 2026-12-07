// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Cli;
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Remap;
using Cpm.Core.Restore;
using Cpm.Core.Safety;

namespace Cpm.App.Services;

/// <summary>The restore wizard's link to the real code: ArchiveReader, PathMap, RestoreEngine (in the JobRunner), the
/// icon and shortcut makers, the launcher and SignInWatcher.</summary>
public sealed class RestoreBackend : IRestoreBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _d;
    private readonly IDialogs? _dialogs;
    private DiscoveryResult? _after;   // the profiles found again after the restore (a new profile is among them)

    public RestoreBackend(AppServices s, DiscoveryResult d, IDialogs? dialogs)
    {
        _s = s;
        _d = d;
        _dialogs = dialogs;
    }

    /// <summary>Tests: sets the engine's own test hooks before a restore.</summary>
    public Action<RestoreEngine>? EngineHookForTest { get; set; }

    public IReadOnlyList<RestoreProfileTarget> Profiles =>
        _d.Profiles.Select(p => new RestoreProfileTarget(p.Id, p.DisplayName, p.Kind == ProfileKind.Main)).ToList();

    public Task<IReadOnlyList<BackupEntry>> ListAsync() => new BackupBackend(_s, _d, _dialogs).ListAsync();

    public bool IsEncrypted(string path) => ArchiveReader.IsEncrypted(path);

    public string? HintOf(string path)
    {
        try { return ArchiveReader.ReadHint(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DamagedArchiveException) { return null; }
    }

    public Task<OpenResult> OpenAsync(string path, string? password) => Task.Run(() =>
    {
        try
        {
            using var r = ArchiveReader.Open(path, password);
            return new OpenResult(r.Manifest, OpenProblem.None, null);
        }
        catch (WrongPasswordException) { return new OpenResult(null, password == null ? OpenProblem.NeedsPassword : OpenProblem.WrongPassword, null); }
        catch (UnsupportedFormatException) { return new OpenResult(null, OpenProblem.Newer, null); }
        catch (Exception e) when (ArchiveReader.IsReadFailure(e) || e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return new OpenResult(null, OpenProblem.Unreadable, e.Message);
        }
        catch (Exception e) when (e is DamagedArchiveException or InvalidDataException or IOException)
        {
            return new OpenResult(null, OpenProblem.Damaged, Path.GetFileName(path), e.Message);
        }
    });

    // Each profile of the backup goes to its target's folders: a new profile's are made where the engine makes them.
    private PathMap Map(RestoreDraft d)
    {
        var roots = new Dictionary<string, (string desktop, string config)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, c) in d.Choices)
        {
            if (c.Target == RestoreTarget.NewProfile)
            {
                roots[pid] = (Path.Combine(_s.Roots.RoamingAppData, "Claude-" + c.TargetProfileId), Path.Combine(_s.Roots.Home, ".claude-" + c.TargetProfileId));
                continue;
            }
            var p = _d.Profiles.FirstOrDefault(x => string.Equals(x.Id, c.TargetProfileId, StringComparison.OrdinalIgnoreCase));
            if (p?.Paths.DesktopData != null && p.Paths.CodeConfig != null) roots[pid] = (p.Paths.DesktopData, p.Paths.CodeConfig);
        }
        return PathMap.FromManifest(d.Manifest, _s.Roots, d.FolderChoices, roots);
    }

    public string MapFolder(RestoreDraft d, string cwd) => Map(d).Map(cwd) ?? cwd;

    public bool FolderExists(string path) => Directory.Exists(path);

    private RestoreRequest Request(RestoreDraft d) => new(d.ArchivePath, d.Password, d.Choices, Map(d),
        d.Allowed.ToHashSet(StringComparer.Ordinal), d.Retention, d.Conflicts);

    private RestoreEngine Engine() => Engine(_d);

    private RestoreEngine Engine(DiscoveryResult d)
    {
        var (exe, _) = _s.ShortcutTarget();
        var guard = _s.Guard(d, exe);
        return new RestoreEngine(_s.Roots, _s.Paths, _s.Platform, guard, _s.Registry, Run(d), new Quarantine(_s.Paths, guard)) { Clock = _s.UtcNow };
    }

    private RunningDetector Run(DiscoveryResult d) => new(_s.Platform, d.Layout.MainDesktopData);

    public Task<RestorePreview> PreviewAsync(RestoreDraft d) => Task.Run(() => Engine().Preview(Request(d)));

    public async Task<JobResult> ApplyAsync(RestoreDraft d, IProgressSink sink)
    {
        var req = Request(d);
        var r = await _s.Jobs.Run("restore", (c, p) =>
        {
            var before = RestoreEngine.ListUndoable(_s.Paths.JournalDir, _s.UtcNow()).Select(f => f.JournalPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var engine = Engine();
            EngineHookForTest?.Invoke(engine);
            var result = engine.Apply(req, c, p);
            return result.Outcome == JobOutcome.Done ? result : PutBackFinished(before, d, result);
        }, sink);
        _after = null;
        return r;
    }

    // SPEC R7, all or nothing: the engine puts back the profile it was working on when it stopped; the profiles it had
    // finished before are undone here, newest first. Those that cannot be undone (their Claude was opened, say) stay
    // restored: the result names them and lists their ids, so the wizard can say so and the lists are found again.
    private JobResult PutBackFinished(HashSet<string> before, RestoreDraft d, JobResult result)
    {
        var targets = d.Choices.Values.Select(c => c.TargetProfileId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var finished = RestoreEngine.ListUndoable(_s.Paths.JournalDir, _s.UtcNow())
            .Where(f => !before.Contains(f.JournalPath) && targets.Contains(f.ProfileId)).ToList();
        if (finished.Count == 0) return result;
        var engine = Engine(new ProfileDiscovery(_s.Roots, _s.Platform, _s.Registry).Discover());   // it knows the new profiles
        var kept = new List<string>();
        var problems = new List<string>();
        foreach (var f in finished)
        {
            try { engine.UndoCompleted(f, new CancelFlag()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                kept.Add(f.ProfileId);
                problems.Add(e.Message);
            }
        }
        if (kept.Count == 0) return result;
        var names = kept.Select(id => d.Choices.Values.FirstOrDefault(c => string.Equals(c.TargetProfileId, id, StringComparison.OrdinalIgnoreCase))?.NewDisplayName
                                      ?? _d.Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? id);
        return new JobResult(JobOutcome.Failed,
            L.F("The restore stopped, but {0} could not be put back: {1} Undo it on the Backup tab once that is fixed.", string.Join(", ", names), string.Join(" ", problems)),
            (IReadOnlyList<string>)kept);
    }

    public void Cancel() => _s.Jobs.Cancel();

    /// <summary>A restore that did not finish (the app closed, the PC turned off): finished from where it stopped, or undone.</summary>
    public Task<JobResult> ResumeAsync(PendingRestore p, bool finish, IProgressSink sink) => _s.Jobs.Run(finish ? "finish restore" : "undo restore", (_, _) =>
    {
        if (finish) Engine().Finish(p);
        else Engine().Undo(p);
        _s.Activity.Add(finish ? "finish restore" : "undo unfinished restore", p.ProfileId);
        return new JobResult(JobOutcome.Done, null);
    }, sink);

    private DiscoveryResult After() => _after ??= new ProfileDiscovery(_s.Roots, _s.Platform, _s.Registry).Discover();

    public Task<string?> FinishNewProfileAsync(string id, bool shortcuts) => Task.Run(() =>
    {
        var d = After();
        var p = d.Profiles.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (p == null) return L.F("The profile {0} was not found. Press F5 and try again.", id);
        try
        {
            var (exe, _) = _s.ShortcutTarget();
            var install = _s.Platform.DetectClaude();
            var icon = new ProfileIcons(_s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(install.PackageInstallDir))
                .Make(p.Id, p.DisplayName, p.Registered?.Color ?? ProfileColors.Default(p.Id));
            if (shortcuts) Shortcuts.Create(p, exe, icon, desktop: true, startMenu: true, _s.Roots, _s.Platform, _s.Guard(d, exe));
            return (string?)null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return L.F("The icon or the shortcuts of {0} could not be made: {1}", p.DisplayName, e.Message);
        }
    });

    public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string id) => Task.Run(() =>
    {
        var d = After();
        var detector = Run(d);
        return (IReadOnlyList<(string, string)>)d.Profiles
            .Where(p => p.Id != id && detector.GetState(p) == RunState.Running)
            .Select(p => (p.Id, p.DisplayName)).ToList();
    });

    public Task<bool> CloseAsync(string id)
    {
        var d = After();
        var p = d.Profiles.FirstOrDefault(x => x.Id == id);
        if (p == null || _dialogs == null) return Task.FromResult(p == null);
        var closer = new ClaudeCloser(Run(d), _s.Platform);
        var vm = new CloseClaudeViewModel(p.DisplayName,
            flag => closer.WaitUntilClosedAsync(p, TimeSpan.FromMinutes(10), flag),
            () => closer.ForceClose(p));
        return _dialogs.ShowCloseClaudeAsync(vm);
    }

    public string? Open(string id)
    {
        string? error = null;
        LaunchCommand.Run(id, _s.Roots, _s.Platform, message => error = message);
        return error;
    }

    public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c)
    {
        var d = After();
        var p = d.Profiles.FirstOrDefault(x => x.Id == id);
        return p == null
            ? Task.FromResult<(SignInOutcome, AccountInfo?)>((SignInOutcome.Cancelled, null))
            : new SignInWatcher().WaitAsync(p, d.Profiles.Where(x => x.Id != id).ToList(), SignInWatcher.DefaultTimeout, c);
    }
}
