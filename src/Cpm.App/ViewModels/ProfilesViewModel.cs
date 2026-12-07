// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;

namespace Cpm.App.ViewModels;

/// <summary>
/// The Profiles tab: one card per profile, the "+ Add profile" tile, the leftovers bar and the empty state.
/// Finding profiles and measuring them only read files, so they run on background threads, not in the JobRunner,
/// which stays free for jobs that change files.
/// </summary>
public sealed partial class ProfilesViewModel : ObservableObject
{
    private readonly AppServices? _s;
    private CancelFlag? _measuring;
    private volatile bool _purged;

    public ProfilesViewModel(AppServices? services, MainViewModel owner)
    {
        _s = services;
        Owner = owner;
        AddProfileCommand = new RelayCommand(() => _ = Owner.OpenAddProfileAsync(), () => Owner.CanWrite);
        ReviewLeftoversCommand = new RelayCommand(() => Owner.SelectTab(Tab.Cleanup));
        Actions = new ProfileActions(
            Open: Open,
            BackUp: c => _ = Owner.Backup.QuickBackUpAsync(new[] { c.Id }, null, c.Name),
            Rename: c => _ = RenameAsync(c),
            ChangeColor: c => _ = ChangeColorAsync(c),
            Shortcuts: c => _ = RemakeShortcutsAsync(c),
            OpenFolder: OpenFolder,
            Delete: c => _ = DeleteAsync(c),
            Measure: c => _ = MeasureAsync(new[] { c }, new CancelFlag()),
            Notes: c => _ = NotesAsync(c),
            OpenTerminal: c => _ = OpenTerminalAsync(c));
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.CanWrite)) return;
            AddProfileCommand.NotifyCanExecuteChanged();
            foreach (var c in Cards) c.RefreshCommands();
        };
        if (_s != null) ShowSkeletons();
    }

    public MainViewModel Owner { get; }
    public ProfileActions Actions { get; }

    /// <summary>The profile cards, main first.</summary>
    public ObservableCollection<ProfileCardViewModel> Cards { get; } = new();

    /// <summary>What the grid shows: skeletons while loading, then the cards and the "+ Add profile" tile.</summary>
    public ObservableCollection<object> Items { get; } = new();

    public IRelayCommand AddProfileCommand { get; }
    public IRelayCommand ReviewLeftoversCommand { get; }

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsEmptyState { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLeftovers))]
    public partial int LeftoverCount { get; private set; }

    [ObservableProperty] public partial string LeftoverText { get; private set; } = "";
    public bool HasLeftovers => LeftoverCount > 0;

    /// <summary>The last discovery (null before the first one and in demo mode).</summary>
    public DiscoveryResult? Last { get; private set; }

    /// <summary>The size measuring that LoadAsync started; completes when every card has its size.</summary>
    public Task SizesTask { get; private set; } = Task.CompletedTask;

    /// <summary>The once-per-run clean-up of expired restores and automatic backups (a job of its own).</summary>
    public Task PurgeTask { get; private set; } = Task.CompletedTask;

    /// <summary>Tests: tasks wait for this as they wait for the start-up clean-up.</summary>
    public void HoldTasksForTest(Task t) => PurgeTask = t;

    /// <summary>Finds the profiles and their state, fills the cards, then starts measuring sizes.</summary>
    public async Task LoadAsync()
    {
        if (_s == null) return;
        _measuring?.Set();
        try { await SizesTask; } catch (OperationCanceledException) { }
        if (Cards.Count == 0) ShowSkeletons();
        IsLoading = true;

        var s = _s;
        var found = await Task.Run(() =>
        {
            var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
            var detector = new RunningDetector(s.Platform, d.Layout.MainDesktopData);
            var rows = d.Profiles.Select(p => (Profile: p, Account: AccountReader.Read(p), State: detector.GetState(p), Mismatch: AccountReader.Mismatch(p))).ToList();
            var inside = s.Platform.IsInsideClaudePackageView();
            if (!d.Layout.SafeMode && !inside) ApplyFirstRunKeepLonger(s, d, detector);
            return (Discovery: d, Inside: inside, Rows: rows);
        });

        Last = found.Discovery;
        Owner.SetWriteState(found.Discovery.Layout, found.Inside);
        var now = s.UtcNow();
        Cards.Clear();
        foreach (var (p, account, state, mismatch) in found.Rows)
        {
            var color = p.Registered?.Color ?? ProfileColors.Default(p.Id);
            var (email, org) = AccountText(account);
            var card = new ProfileCardViewModel(p.Id, p.DisplayName, p.Kind == ProfileKind.Main, color, p, () => Owner.CanWrite, Actions)
            {
                AccountLine = email,
                OrgLine = org,
                Status = StatusOf(p, state),
                HasAccountWarning = mismatch,
            };
            card.SetLastBackup(p.Registered?.LastBackupUtc, now);
            Cards.Add(card);
        }
        if (!_purged && !found.Discovery.Layout.SafeMode && !found.Inside && PurgeTask.IsCompleted) PurgeTask = PurgeOnceAsync(s, found.Discovery);
        LeftoverCount = found.Discovery.Leftovers.Count;
        LeftoverText = L.P(LeftoverCount, "{0} folder is left over from a deleted profile.", "{0} folders are left over from deleted profiles.");
        ShowCards();
        IsLoading = false;

        var flag = new CancelFlag();
        _measuring = flag;
        SizesTask = MeasureAsync(Cards.ToList(), flag);
    }

    // First run's "keep longer" choices (Task 11) are written once each profile is closed: every load checks again.
    private static void ApplyFirstRunKeepLonger(AppServices s, DiscoveryResult d, RunningDetector detector)
    {
        try
        {
            var index = new SessionIndex(s.Roots);
            PendingKeepLonger.Apply(s.Settings, d.Profiles,
                p => PendingKeepLonger.OldestAgeDays(index.Build(p, AccountReader.Read(p), new CancelFlag()), s.UtcNow()),
                detector, s.Guard(d, s.ShortcutTarget().Exe), s.Paths.JournalDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { /* tried again at the next load */ }
    }

    // Once per run of the app, as a job of its own (so it never runs beside a backup that stages files): finished
    // restores and automatic backups older than 7 days go (Task 18's PurgeExpired), and half-written backups left in the
    // backup folder when the app was stopped. Refused while another job runs: tried again at the next load.
    private async Task PurgeOnceAsync(AppServices s, DiscoveryResult d)
    {
        var r = await s.Jobs.Run("purge", (_, _) =>
        {
            // Four sweeps, each on its own: one that fails does not keep the others from running.
            var errors = new List<string>();
            void Try(Action sweep)
            {
                try { sweep(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or GuardRefusedException) { errors.Add(e.Message); }
            }
            Try(() => Services.BackupBackend.PurgeExpired(s, d));
            Try(() => ArchiveWriter.RemoveStaleStaging(s.Paths));   // a backup's copies left by a stopped app (not one being written)
            Try(() =>
            {
                // Deleted profiles, sessions and cleaned items are kept 7 days for undo (SPEC D9), then freed.
                var removed = new Quarantine(s.Paths, s.Guard(d, s.ShortcutTarget().Exe), clock: s.UtcNow).PurgeOlderThan(TimeSpan.FromDays(7));
                if (removed > 0) s.Activity.Add("purge quarantine", removed + " item(s) older than 7 days deleted for good");
            });
            Try(() =>
            {
                var folders = Services.BackupBackend.RecentFolders(s).ToList();
                if (s.Settings.Read("backupFolder") is { Length: > 0 } saved && Path.IsPathFullyQualified(saved.Trim())) folders.Add(saved.Trim());
                // Local drives only: an offline network folder could hold up every task waiting for this clean-up.
                foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(BackupCatalog.IsLocalFolder))
                    BackupCatalog.RemoveStalePartials(folder, s.UtcNow());
            });
            return errors.Count == 0 ? new JobResult(JobOutcome.Done, null) : new JobResult(JobOutcome.Failed, string.Join(" ", errors));
        }, new NoProgress());
        // Refused only because another task ran: tried at the next load. Done or failed: that was this run's clean-up.
        if (r.Outcome == JobOutcome.Failed && r.Message == JobRunner.BusyMessage) return;
        _purged = true;
        if (r.Outcome == JobOutcome.Failed) Owner.AddLog(L.F("The start-up clean-up could not finish: {0}", r.Message ?? ""));
    }

    private sealed class NoProgress : IProgressSink
    {
        public void Report(JobProgress p) { }
    }

    /// <summary>Demo mode: made-up cards, nothing read from this PC.</summary>
    public void ShowDemo(IEnumerable<ProfileCardViewModel> cards, int leftovers)
    {
        Cards.Clear();
        foreach (var c in cards) Cards.Add(c);
        LeftoverCount = leftovers;
        LeftoverText = L.P(leftovers, "{0} folder is left over from a deleted profile.", "{0} folders are left over from deleted profiles.");
        ShowCards();
        UpdateTiles(DateTime.UtcNow);
    }

    private async Task MeasureAsync(IReadOnlyList<ProfileCardViewModel> cards, CancelFlag flag)
    {
        foreach (var card in cards)
        {
            if (flag.IsSet || card.Profile == null) continue;
            card.IsMeasuring = true;
            try
            {
                var profile = card.Profile;
                var size = await Task.Run(() => ProfileSizes.Measure(profile, flag));
                if (!flag.IsSet) card.Size = size;
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally { card.IsMeasuring = false; }
        }
        if (!flag.IsSet) UpdateTiles(_s?.UtcNow() ?? DateTime.UtcNow);
    }

    private void ShowSkeletons()
    {
        IsLoading = true;
        Items.Clear();
        for (var i = 0; i < 3; i++) Items.Add(new SkeletonCardViewModel());
    }

    private void ShowCards()
    {
        Items.Clear();
        foreach (var c in Cards) Items.Add(c);
        Items.Add(new AddProfileTileViewModel(AddProfileCommand));
        IsEmptyState = Cards.Count <= 1;
        UpdateTiles(_s?.UtcNow() ?? DateTime.UtcNow);
    }

    /// <summary>The header: profile count and how many run, what Claude uses on disk, the newest backup.</summary>
    private void UpdateTiles(DateTime nowUtc)
    {
        var running = Cards.Count(c => c.Status == StatusKind.Running);
        Owner.ProfilesTile = Owner.ProfilesTile with
        {
            Value = Cards.Count.ToString(CultureInfo.InvariantCulture),
            Sub = running == 0 ? L.T("none running") : L.F("{0} running", running),
        };
        Owner.UsageTile = Cards.Count > 0 && Cards.All(c => c.Size != null)
            ? Owner.UsageTile with { Value = L.Ltr(Fmt.Size(Cards.Sum(c => c.Size!.DesktopBytes + c.Size.CodeBytes))), Sub = L.T("on this PC") }
            : Owner.UsageTile with { Value = "-", Sub = L.T("measuring…") };
        var newest = Cards.Where(c => c.LastBackupUtc != null).MaxBy(c => c.LastBackupUtc);
        Owner.BackupTile = newest != null
            ? Owner.BackupTile with { Value = RelativeTime.Ago(newest.LastBackupUtc!.Value, nowUtc), Sub = newest.Name }
            : Owner.BackupTile with { Value = L.T("Never"), Sub = L.T("no backup yet") };
    }

    /// <summary>The card's account lines: the e-mail, and the organisation unless it is Claude's default name for a
    /// personal account ("&lt;e-mail&gt;'s Organization"), which would only repeat the e-mail.</summary>
    internal static (string Email, string? Org) AccountText(AccountInfo a)
    {
        if (a.Email == null) return (L.T("Not signed in"), null);
        var org = string.IsNullOrWhiteSpace(a.OrgName) || a.OrgName.Equals(a.Email + "'s Organization", StringComparison.OrdinalIgnoreCase)
            ? null : a.OrgName;
        return (L.Ltr(a.Email), org);
    }

    private static StatusKind StatusOf(Profile p, RunState state)
    {
        if (state == RunState.Running) return StatusKind.Running;
        if (state == RunState.CodeRunning) return StatusKind.CodeRunning;
        if (state == RunState.Unknown) return StatusKind.Unknown;
        return p.Launchers.Any(l => l.Broken) ? StatusKind.NeedsAttention : StatusKind.Closed;
    }
}
