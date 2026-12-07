// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;

namespace Cpm.App.Services;

/// <summary>The Clean up tab's link to the real code: one CleanupEngine for the latest discovery (Measure keeps what
/// Clean then checks again), run in the JobRunner, one task at a time.</summary>
public sealed class CleanupBackend : ICleanupBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _d;
    private readonly IDialogs? _dialogs;
    private readonly CleanupEngine _engine;
    private readonly Func<(long Desktop, long Code)?> _sizes;

    public CleanupBackend(AppServices s, DiscoveryResult d, IDialogs? dialogs, Func<(long Desktop, long Code)?>? sizes = null)
    {
        _s = s;
        _d = d;
        _dialogs = dialogs;
        _sizes = sizes ?? (() => null);
        var (exe, _) = s.ShortcutTarget();
        var guard = s.Guard(d, exe);
        var run = Run();
        var backups = new BackupBackend(s, d, dialogs).BackupFolder;
        _engine = new CleanupEngine(s.Roots, guard, new Quarantine(s.Paths, guard, clock: s.UtcNow), run,
            new BackupPlanner(s.Roots, run, new SessionIndex(s.Roots, s.UtcNow), s.Drives),
            new ArchiveWriter(s.Registry, s.Platform, run, s.Paths) { MemorySource = s.Memory },
            new ActivityLog(s.Paths.ActivityLogFile, s.Roots), backups)
        { Clock = s.UtcNow, App = s.Paths, Platform = s.Platform };
    }

    private RunningDetector Run() => new(_s.Platform, _d.Layout.MainDesktopData);

    public IReadOnlyList<(string Id, string Name)> Profiles => _d.Profiles.Select(p => (p.Id, p.DisplayName)).ToList();

    public Task<JobResult> MeasureAsync(IReadOnlyList<CleanupItem> items, IReadOnlyDictionary<string, int> days, IProgressSink sink) =>
        _s.Jobs.Run("measure", (c, p) =>
        {
            p.Report(new JobProgress(Cpm.Core.Localization.L.T("Measuring sizes"), 0, 0, null));
            return new JobResult(JobOutcome.Done, null, _engine.Measure(items, _d, days, c));
        }, sink);

    public Task<JobResult> CleanAsync(IReadOnlyList<ItemMeasure> selected, string? archivePassword, IProgressSink sink) =>
        _s.Jobs.Run("clean", (c, p) => new JobResult(JobOutcome.Done, null, _engine.Clean(selected, archivePassword, c, p)), sink);

    public void Cancel() => _s.Jobs.Cancel();

    public IReadOnlyList<string> PathsOf(ItemMeasure m)
    {
        try { return _engine.PathsOf(m); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    public string? OpenClaude(string profileId)
    {
        string? error = null;
        Cli.LaunchCommand.Run(profileId, _s.Roots, _s.Platform, message => error = message);
        return error;
    }

    public void OpenLocation(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) _s.Platform.OpenFolder(path);
    }

    public Task<bool> CloseAsync(string profileId)
    {
        var p = _d.Profiles.FirstOrDefault(x => x.Id == profileId);
        if (p == null || _dialogs == null) return Task.FromResult(p == null);
        var closer = new ClaudeCloser(Run(), _s.Platform);
        var vm = new CloseClaudeViewModel(p.DisplayName,
            flag => closer.WaitUntilClosedAsync(p, TimeSpan.FromMinutes(10), flag),
            () => closer.ForceClose(p));
        return _dialogs.ShowCloseClaudeAsync(vm);
    }

    public int? SavedDays(string itemId) =>
        int.TryParse(_s.Settings.Read("days." + itemId), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 3650
            ? n : null;

    public void SaveDays(string itemId, int days) =>
        _s.Settings.Write("days." + itemId, days.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public bool PasswordByDefault => _s.Settings.Read("passwordByDefault") != "0";

    public (long Desktop, long Code)? ProfileBytes => _sizes();
}
