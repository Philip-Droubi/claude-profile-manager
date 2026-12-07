// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.App.ViewModels;

/// <summary>What the Clean up tab needs from the rest of the app. The app's own is CleanupBackend; tests and demo mode
/// use stand-ins.</summary>
public interface ICleanupBackend
{
    /// <summary>Profile id → name, for the filter and the rows.</summary>
    IReadOnlyList<(string Id, string Name)> Profiles { get; }

    /// <summary>Measures as a job; the result's Value is the IReadOnlyList&lt;ItemMeasure&gt;.</summary>
    Task<JobResult> MeasureAsync(IReadOnlyList<CleanupItem> items, IReadOnlyDictionary<string, int> days, IProgressSink sink);

    /// <summary>Cleans as a job; the result's Value is the OpCounter.</summary>
    Task<JobResult> CleanAsync(IReadOnlyList<ItemMeasure> selected, string? archivePassword, IProgressSink sink);

    void Cancel();
    IReadOnlyList<string> PathsOf(ItemMeasure m);

    /// <summary>Opens Claude as the profile; an error text, or null.</summary>
    string? OpenClaude(string profileId);
    void OpenLocation(string path);

    /// <summary>Shows the Close-Claude dialog for a profile; true once it has closed.</summary>
    Task<bool> CloseAsync(string profileId);

    int? SavedDays(string itemId);
    void SaveDays(string itemId, int days);
    bool PasswordByDefault { get; }

    /// <summary>Desktop data and Claude Code folder sizes of every profile, for the usage bar (null when not known).</summary>
    (long Desktop, long Code)? ProfileBytes { get; }
}

/// <summary>
/// The Clean up tab (SPEC §6, §7), laid out as in Disk Cleanup Helper: Measure sizes, Clean selected, Stop; the usage
/// bar; the Safe, Your call and Only shown cards with their rows; the details of the chosen row. Safe rows are ticked
/// after a measure; Your call rows only by the user. Cleaning asks first, with the total and where things go.
/// </summary>
public sealed partial class CleanupViewModel : ObservableObject
{
    private readonly Func<ICleanupBackend?> _backend;
    private List<ItemMeasure> _measures = new();
    private ICleanupBackend? _measuredBy;   // the rows are this backend's measures: Clean and the details use it
    private readonly HashSet<string> _pendingDays = new();
    private CancellationTokenSource? _daysWait;

    public CleanupViewModel(MainViewModel owner, Func<ICleanupBackend?> backend)
    {
        Owner = owner;
        _backend = backend;
        foreach (var g in new[] { CleanupGroup.Safe, CleanupGroup.YourCall, CleanupGroup.OnlyShown }) Groups.Add(new CleanupGroupViewModel(g));
        MeasureCommand = new AsyncRelayCommand(MeasureAsync, () => !Owner.IsBusyWithTask);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !Owner.IsBusyWithTask && Owner.CanWrite && Selected().Count > 0);
        StopCommand = new RelayCommand(() => Owner.StopTask(), () => Owner.IsBusyWithTask);
        OpenLocationCommand = new RelayCommand(OpenLocation, () => Details?.Paths.Count > 0);
        BackUpFirstCommand = new AsyncRelayCommand(() => Owner.OpenBackupWizardAsync(Details?.ProfileId is { } id ? new[] { id } : null),
            () => Details?.IsCoworkVm == true);
        OpenClaudeCommand = new RelayCommand(OpenClaude, () => Details?.IsCoworkVm == true && Details.ProfileId != null);
        ProfileChoices.Add(new CopyChoice(null, L.T("All profiles")));
        ProfileFilter = ProfileChoices[0];
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(MainViewModel.IsJobRunning) or nameof(MainViewModel.IsBusyWithTask) or nameof(MainViewModel.CanWrite))) return;
            MeasureCommand.NotifyCanExecuteChanged();
            CleanCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
        };
    }

    public MainViewModel Owner { get; }
    public ObservableCollection<CleanupGroupViewModel> Groups { get; } = new();
    public ObservableCollection<CopyChoice> ProfileChoices { get; } = new();
    public ObservableCollection<UsagePartViewModel> Usage { get; } = new();
    public IAsyncRelayCommand MeasureCommand { get; }
    public IAsyncRelayCommand CleanCommand { get; }
    public IRelayCommand StopCommand { get; }
    public IRelayCommand OpenLocationCommand { get; }
    /// <summary>The Cowork VM row's [Back up first] and [Open Claude] (SPEC §6: Claude frees that space itself).</summary>
    public IAsyncRelayCommand BackUpFirstCommand { get; }
    public IRelayCommand OpenClaudeCommand { get; }

    /// <summary>How long the days box waits for more typing before the row is measured again.</summary>
    public TimeSpan DaysDelay { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>Completes when the chosen row's paths are found (off the UI thread).</summary>
    public Task DetailsTask { get; private set; } = Task.CompletedTask;
    public JobPanelViewModel Job => Owner.Job;

    [ObservableProperty] public partial CopyChoice? ProfileFilter { get; set; }
    [ObservableProperty] public partial CleanupItemViewModel? SelectedRow { get; set; }
    [ObservableProperty] public partial CleanupDetailsViewModel? Details { get; private set; }
    [ObservableProperty] public partial string TotalText { get; private set; } = "";
    [ObservableProperty] public partial string StatusText { get; private set; } = "";
    [ObservableProperty] public partial bool IsMeasured { get; private set; }

    public bool IsEmpty => !IsMeasured;
    public bool HasUsage => Usage.Count > 0;
    public string CleanText => TotalText.Length > 0 ? L.F("Clean selected ({0})", TotalText) : L.T("Clean selected");

    /// <summary>Completes when the last measure (and the re-measure after a clean) has ended.</summary>
    public Task Measuring { get; private set; } = Task.CompletedTask;

    partial void OnIsMeasuredChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));
    partial void OnProfileFilterChanged(CopyChoice? value) => Show();
    partial void OnSelectedRowChanged(CleanupItemViewModel? value)
    {
        Details = value == null ? null : new CleanupDetailsViewModel(value, Array.Empty<string>()) { IsFinding = true };
        Notify();
        DetailsTask = value == null ? Task.CompletedTask : LoadDetailsAsync(value);
    }

    // Finding a row's paths reads the disk (old sessions build the session index): never on the UI thread.
    private async Task LoadDetailsAsync(CleanupItemViewModel row)
    {
        var b = _measuredBy ?? _backend();
        IReadOnlyList<string> paths = Array.Empty<string>();
        if (b != null)
            paths = await Task.Run(() =>
            {
                try { return b.PathsOf(row.Measure); }
                catch (Exception e) when (e is not OutOfMemoryException) { return Array.Empty<string>(); }
            });
        if (!ReferenceEquals(SelectedRow, row)) return;   // another row was chosen meanwhile
        Details = new CleanupDetailsViewModel(row, paths);
        Notify();
    }

    private void Notify()
    {
        OpenLocationCommand.NotifyCanExecuteChanged();
        BackUpFirstCommand.NotifyCanExecuteChanged();
        OpenClaudeCommand.NotifyCanExecuteChanged();
    }

    private void OpenClaude()
    {
        var b = _measuredBy ?? _backend();
        if (b != null && Details?.ProfileId is { } id && b.OpenClaude(id) is { } error) Owner.AddLog(error);
    }

    private Dictionary<string, int> Days(ICleanupBackend b) =>
        CleanupCatalog.Items.Where(i => i.DefaultDays > 0 && b.SavedDays(i.Id) is > 0)
            .ToDictionary(i => i.Id, i => b.SavedDays(i.Id)!.Value);

    /// <summary>Measures every item (or only these) as a job, then shows the rows; Safe ones ticked.</summary>
    public Task MeasureAsync() => Measuring = MeasureCoreAsync(null);

    private async Task MeasureCoreAsync(IReadOnlyList<CleanupItem>? only)
    {
        var b = _backend();
        if (b == null && Owner.Services != null)
        {
            await Owner.Profiles.LoadAsync();   // the profiles are found first
            b = _backend();
        }
        if (b == null)
        {
            StatusText = L.T("The profiles could not be found. Press F5 and try again.");
            return;
        }
        // A one-item measure of another discovery would mix two: everything is measured again then.
        if (only != null && !ReferenceEquals(b, _measuredBy)) only = null;
        var items = only ?? CleanupCatalog.Items;
        StatusText = L.T("Measuring…");
        var r = await Owner.RunJobAsync(L.T("Measuring sizes"), sink => b.MeasureAsync(items, Days(b), sink), b.Cancel);
        if (r.Outcome != JobOutcome.Done || r.Value is not IReadOnlyList<ItemMeasure> found)
        {
            StatusText = r.Outcome == JobOutcome.Cancelled ? L.T("Measuring was stopped.") : r.Message ?? L.T("The sizes could not be measured.");
            return;
        }
        var ticked = Rows().Where(x => x.IsChecked).Select(Key).ToHashSet();
        var ids = items.Select(i => i.Id).ToHashSet();
        _measures = only == null ? found.ToList() : _measures.Where(m => !ids.Contains(m.Item.Id)).Concat(found).ToList();
        _measuredBy = b;
        Build(b, only == null ? null : ticked);
        IsMeasured = true;
        // What can be freed now: not the rows that wait for Claude; "up to" when two items cover the same files.
        var free = _measures.Where(m => m.Item.Group != CleanupGroup.OnlyShown && m.GatedReason == null).ToList();
        var size = CleanupItemViewModel.Size(free.Sum(m => m.Bytes));
        var overlap = Overlapping.Any(o => free.Any(a => a.Item.Id == o.A && free.Any(x => x.Item.Id == o.B && x.ProfileId == a.ProfileId)));
        StatusText = L.F("Measured. {0} can be freed.", overlap ? L.F("up to {0}", size) : size);
    }

    private static string Key(CleanupItemViewModel r) => r.Item.Id + "|" + r.ProfileId;

    private void Build(ICleanupBackend b, HashSet<string>? keepTicked)
    {
        var names = b.Profiles.ToDictionary(p => p.Id, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var many = names.Count > 1;
        // The filter lists the profiles that have rows.
        var current = ProfileFilter?.Id;
        while (ProfileChoices.Count > 1) ProfileChoices.RemoveAt(1);
        foreach (var (id, name) in b.Profiles) ProfileChoices.Add(new CopyChoice(id, name));
        foreach (var g in Groups) g.Rows.Clear();
        _all.Clear();
        var order = CleanupCatalog.Items.Select((item, n) => (item.Id, n)).ToDictionary(x => x.Id, x => x.n);
        foreach (var m in _measures.OrderBy(m => order.TryGetValue(m.Item.Id, out var n) ? n : int.MaxValue).ThenBy(m => m.ProfileId))
        {
            var name = m.ProfileId != null && names.TryGetValue(m.ProfileId, out var n) ? n : m.ProfileId;
            var row = new CleanupItemViewModel(m, name, many, Changed, CloseAsync, DaysChanged, b.SavedDays(m.Item.Id));
            var key = Key(row);
            row.IsChecked = keepTicked != null ? keepTicked.Contains(key) : m.Item.Group == CleanupGroup.Safe;
            _all.Add(row);
        }
        ProfileFilter = ProfileChoices.FirstOrDefault(c => c.Id == current) ?? ProfileChoices[0];
        Show();
        BuildUsage(b);
    }

    private readonly List<CleanupItemViewModel> _all = new();

    private IEnumerable<CleanupItemViewModel> Rows() => _all;

    // The filter shows one profile's rows and the PC's own (Global) rows.
    private void Show()
    {
        var id = ProfileFilter?.Id;
        foreach (var g in Groups)
        {
            g.Rows.Clear();
            foreach (var r in _all.Where(r => r.Item.Group == g.Group && (id == null || r.ProfileId == null || r.ProfileId == id))) g.Rows.Add(r);
            g.Refresh();
        }
        if (SelectedRow != null && !Groups.Any(g => g.Rows.Contains(SelectedRow))) SelectedRow = null;
        Totals();
    }

    private void Changed(CleanupItemViewModel row)
    {
        foreach (var g in Groups.Where(g => g.Rows.Contains(row))) g.Refresh();
        Totals();
    }

    /// <summary>The ticked rows that are on screen (the filter hides the others).</summary>
    public IReadOnlyList<CleanupItemViewModel> Selected() => Groups.SelectMany(g => g.Rows).Where(r => r.IsChecked && r.IsSelectable).ToList();

    private void Totals()
    {
        var sel = Selected();
        var bytes = sel.Sum(r => r.Measure.Bytes);
        // Two items can cover the same files (a download inside an old version folder, undo history of an old
        // session): then the sum is at most what is freed.
        var overlap = Overlaps(sel);
        TotalText = sel.Count == 0 ? "" : overlap ? L.F("up to {0}", CleanupItemViewModel.Size(bytes)) : CleanupItemViewModel.Size(bytes);
        OnPropertyChanged(nameof(CleanText));
        CleanCommand.NotifyCanExecuteChanged();
    }

    private static readonly (string A, string B)[] Overlapping = { ("partial-downloads", "old-claude-code"), ("old-file-history", "old-sessions") };

    private static bool Overlaps(IReadOnlyList<CleanupItemViewModel> sel) =>
        Overlapping.Any(o => sel.Any(a => a.Item.Id == o.A && sel.Any(b => b.Item.Id == o.B && SameOwner(a, b))));

    // The same profile, or the same Claude Code folder (old sessions are per profile, undo history per folder).
    private static bool SameOwner(CleanupItemViewModel a, CleanupItemViewModel b) => a.ProfileId == b.ProfileId;

    private void BuildUsage(ICleanupBackend b)
    {
        long Sum(params string[] ids) => _measures.Where(m => ids.Contains(m.Item.Id)).Sum(m => m.Bytes);
        var vm = Sum("cowork-vm");
        var programs = Sum("claude-code-current", "old-claude-code");
        var caches = Sum("desktop-caches", "code-temp", "temp-claude", "cli-nodejs-cache", "old-logs", "partial-downloads", "state-copies");
        Usage.Clear();
        long sessions = 0, other = 0;
        if (b.ProfileBytes is { } total)
        {
            // The Claude Code folders hold mostly sessions; what is left of the profiles is "other".
            sessions = Math.Max(0, total.Code - Sum("code-temp", "state-copies"));
            other = Math.Max(0, total.Desktop + total.Code - vm - programs - caches - sessions);
        }
        else sessions = Sum("largest-sessions");
        Usage.Add(new UsagePartViewModel(L.T("Cowork VM"), vm, "T_7C3AED"));
        Usage.Add(new UsagePartViewModel(L.T("Programs"), programs, "T_2563EB"));
        Usage.Add(new UsagePartViewModel(L.T("Caches"), caches, "T_D97706"));
        Usage.Add(new UsagePartViewModel(L.T("Sessions"), sessions, "T_16A34A"));
        Usage.Add(new UsagePartViewModel(L.T("Other"), other, "T_94A3B8"));
        OnPropertyChanged(nameof(HasUsage));
    }

    private async Task CloseAsync(CleanupItemViewModel row)
    {
        var b = _backend();
        if (b == null || row.ProfileId == null) return;
        if (await b.CloseAsync(row.ProfileId)) await (Measuring = MeasureCoreAsync(CleanupCatalog.Items));
    }

    private void DaysChanged(CleanupItemViewModel row, int days)
    {
        var b = _measuredBy ?? _backend();
        if (b == null) return;
        b.SaveDays(row.Item.Id, days);
        // Measured again for every profile (the setting is the item's) once the typing stops, and after a task that
        // runs: never dropped. Until then the row cannot be ticked (its size is for the old number).
        _pendingDays.Add(row.Item.Id);
        _daysWait?.Cancel();
        var wait = new CancellationTokenSource();
        _daysWait = wait;
        Measuring = MeasurePendingAsync(wait.Token);
    }

    private async Task MeasurePendingAsync(CancellationToken token)
    {
        try
        {
            if (DaysDelay > TimeSpan.Zero) await Task.Delay(DaysDelay, token);
            while (Owner.IsBusyWithTask) await Task.Delay(250, token);
        }
        catch (OperationCanceledException) { return; }   // more typing: the next wait measures
        if (token.IsCancellationRequested || _pendingDays.Count == 0) return;
        var items = CleanupCatalog.Items.Where(i => _pendingDays.Contains(i.Id)).ToList();
        _pendingDays.Clear();
        await MeasureCoreAsync(items);
    }

    private void OpenLocation()
    {
        var path = Details?.Paths.FirstOrDefault();
        var b = _backend();
        if (path != null && b != null) _ = Task.Run(() => b.OpenLocation(path));
    }

    // ================================================================== clean

    /// <summary>Asks first (the total, where Your call items go; a password for the old sessions' backup; the number
    /// of items to empty the quarantine for good), cleans as a job, then measures again.</summary>
    public async Task CleanAsync()
    {
        var b = _backend();
        var dialogs = Owner.Dialogs;
        var sel = Selected();
        if (b == null || dialogs == null || sel.Count == 0) return;
        // The profiles were found again since the measure (F5, a backup, a profile added): the rows are out of date.
        if (!ReferenceEquals(b, _measuredBy))
        {
            await (Measuring = MeasureCoreAsync(null));
            StatusText = L.T("The profiles changed since the sizes were measured. They were measured again: check the selection, then clean.");
            return;
        }
        if (!Owner.CanWrite)
        {
            Owner.AddLog(MainViewModel.WritesOffText);
            return;
        }
        var lines = new List<string> { L.F("Clean {0} items: {1}.", sel.Count, TotalText) };
        foreach (var r in sel.Where(r => r.Item.Group == CleanupGroup.YourCall).DistinctBy(r => r.Item.Id))
            lines.Add(L.F("{0}: {1}.", r.Name, CleanupItemViewModel.Where(r.Item)));
        if (sel.Any(r => r.Item.Mode is CleanupMode.Quarantine or CleanupMode.ArchiveThenQuarantine))
            lines.Add(L.T("Items that go to quarantine free their space after 7 days, or now with 'Deleted items kept for undo'."));
        var sessions = sel.Any(r => r.Item.Mode == CleanupMode.ArchiveThenQuarantine);
        var password = sessions ? new PasswordFieldsViewModel(showHint: false) { NoPassword = !b.PasswordByDefault } : null;
        var ask = sessions ? PromptViewModel.ConfirmBackup(L.T("Clean up"), string.Join("\n", lines), L.T("Clean"), password)
            : PromptViewModel.Confirm(L.T("Clean up"), string.Join("\n", lines), L.T("Clean"));
        if (!await dialogs.ShowPromptAsync(ask))
        {
            password?.Clear();
            return;
        }
        // Emptying the quarantine deletes for good: the user types how many items.
        if (sel.FirstOrDefault(r => r.Item.Id == "quarantine") is { } q)
        {
            var n = b.PathsOf(q.Measure).Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
            var typed = PromptViewModel.AskText(L.T("Delete for good"),
                L.F("{0} deleted items are kept for undo. They will be deleted for good and cannot be brought back. Type {0} to go on.", n), "",
                t => t.Trim() == n ? null : L.F("Type {0} to delete them for good.", n), okText: L.T("Delete for good"));
            if (!await dialogs.ShowPromptAsync(typed))
            {
                password?.Clear();
                return;
            }
        }
        var pw = password?.Value;
        password?.Clear();
        StatusText = L.T("Cleaning…");
        var measures = sel.Select(r => r.Measure).ToList();
        var r2 = await Owner.RunJobAsync(L.T("Cleaning up"), sink => b.CleanAsync(measures, pw, sink), b.Cancel, measures.Sum(m => m.Bytes));
        string result;
        var cleaned = r2.Value is OpCounter done && (r2.Outcome == JobOutcome.Done || done.Ok > 0);
        if (r2.Outcome == JobOutcome.Done && r2.Value is OpCounter d1)
        {
            // Quarantined items free their space after 7 days: the line says both.
            result = L.F("Freed or kept for undo: {0}.", CleanupItemViewModel.Size(d1.Bytes)) + (d1.Failed > 0 ? " " + L.F("{0} skipped.", d1.Failed) : "");
            foreach (var e in d1.Errors.Distinct().Take(10)) Owner.AddLog(e);
        }
        else result = r2.Outcome == JobOutcome.Cancelled ? r2.Message ?? L.T("The clean was stopped.") : r2.Message ?? L.T("The clean could not be done.");
        Owner.AddLog(L.F("Clean up: {0}", result));
        // What is left now, when something changed; the result stays said (a task that did not start asks nothing again).
        if (cleaned) await (Measuring = MeasureCoreAsync(null));
        StatusText = result;
    }
}

/// <summary>The details card: what the row is, what you keep and lose, where it is.</summary>
public sealed class CleanupDetailsViewModel
{
    public CleanupDetailsViewModel(CleanupItemViewModel row, IReadOnlyList<string> paths)
    {
        ProfileId = row.ProfileId;
        IsCoworkVm = row.Item.Id == "cowork-vm";
        Title = row.Name;
        Sub = row.ProfileName != null ? L.F("{0} · {1}", row.ProfileName, row.SizeText) : row.SizeText;
        Keeps = row.Item.Keeps;
        Loses = row.Item.Loses;
        Note = row.Item.Note ?? "";
        Where = CleanupItemViewModel.Where(row.Item);
        Paths = paths;
        PathLines = paths.Take(20).Select(L.LtrPath).ToList();
        More = paths.Count > 20 ? L.F("And {0} more.", paths.Count - 20) : "";
    }

    public string Title { get; }
    public string Sub { get; }
    public string Keeps { get; }
    public string Loses { get; }
    public string Note { get; }
    public string Where { get; }
    public IReadOnlyList<string> Paths { get; }
    public IReadOnlyList<string> PathLines { get; }
    public string More { get; }
    public bool HasKeeps => Keeps.Length > 0;
    public string? ProfileId { get; }

    /// <summary>The paths are still being found.</summary>
    public bool IsFinding { get; init; }
    public bool IsCoworkVm { get; }
    public bool HasNote => Note.Length > 0;
    public bool HasMore => More.Length > 0;
}
