// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>The tab numbers, in strip order (Ctrl+1 … Ctrl+7).</summary>
public static class Tab
{
    public const int Profiles = 0, Sessions = 1, Backup = 2, Cleanup = 3, Health = 4, Help = 5, About = 6;
    public const int Count = 7;
}

/// <summary>A header tile: an upper-case label, a big value and a small line under it.</summary>
public sealed record TileViewModel(string Label, string Value, string Sub);

/// <summary>A bar under the header, shown only when needed (update ready, safe mode, opened inside Claude …).</summary>
public record InfoBarViewModel(string Text);

/// <summary>An info bar with one button (for example "Install on this PC").</summary>
public sealed record ActionInfoBarViewModel(string Text, string ActionText, IRelayCommand Action) : InfoBarViewModel(Text);

/// <summary>One button of the tab strip.</summary>
public sealed partial class TabItemViewModel : ObservableObject
{
    public TabItemViewModel(int index, string title, Action<int> select)
    {
        Index = index;
        Title = title;
        SelectCommand = new RelayCommand(() => select(index));
    }

    public int Index { get; }
    public string Title { get; }
    public IRelayCommand SelectCommand { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }
}


/// <summary>The window: header tiles, info bars, the tab strip, the current tab's content and the log strip.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Demo and design-time: no services, nothing read or written.</summary>
    public MainViewModel() : this(null) { }

    public MainViewModel(AppServices? services)
    {
        Services = services;
        var titles = new[]
        {
            L.T("Profiles"), L.T("Sessions"), L.T("Backup & move"), L.T("Clean up"), L.T("Health"), L.T("Tips & FAQ"), L.T("About"),
        };
        for (var i = 0; i < titles.Length; i++) Tabs.Add(new TabItemViewModel(i, titles[i], SelectTab));
        ProfilesTile = new TileViewModel(L.T("PROFILES"), "-", "");
        UsageTile = new TileViewModel(L.T("CLAUDE USES"), "-", "");
        BackupTile = new TileViewModel(L.T("LAST BACKUP"), "-", "");
        // Until discovery says otherwise, nothing may change files. Demo mode writes nothing anyway.
        CanWrite = services == null;
        ReopenCommand = new RelayCommand(Reopen);
        Job = new JobPanelViewModel(() => _cancelJob?.Invoke());
        Profiles = new ProfilesViewModel(services, this);
        Sessions = new SessionsViewModel(services, this);
        Backup = new BackupViewModel(this, BackupBackend);
        Cleanup = new CleanupViewModel(this, CleanupBackend);
        Health = new HealthViewModel(this, HealthBackend);
        About = new HelpAboutViewModel(this, HelpBackend);
        SelectTab(Tab.Profiles);
    }

    public AppServices? Services { get; }

    /// <summary>Set by the window: opens dialogs over it.</summary>
    public Services.IDialogs? Dialogs { get; set; }
    public ProfilesViewModel Profiles { get; }
    public SessionsViewModel Sessions { get; }
    public BackupViewModel Backup { get; }
    public CleanupViewModel Cleanup { get; }
    public HealthViewModel Health { get; }
    public HelpAboutViewModel About { get; }
    public IRelayCommand ReopenCommand { get; }

    private (DiscoveryResult D, Services.IHelpBackend B)? _help;
    private Services.IHelpBackend? _demoHelp;

    private Services.IHelpBackend? HelpBackend()
    {
        if (Services == null) return _demoHelp ??= TestHooks.DemoData.HelpBackend();
        if (Profiles.Last == null) return null;
        if (_help is { } h && ReferenceEquals(h.D, Profiles.Last)) return h.B;
        var b = new Services.HelpBackend(Services, Profiles.Last);
        _help = (Profiles.Last, b);
        return b;
    }

    /// <summary>The "Version … is available" bar, kept when the other bars are set again.</summary>
    public ActionInfoBarViewModel? UpdateBar { get; private set; }

    // The quiet check at start (at most daily, never in demo mode or for a copy built here).
    private async Task CheckForUpdateQuietlyAsync()
    {
        if (Services == null) return;
        var r = await About.CheckAutomaticallyAsync();
        if (r == null || UpdateBar != null) return;
        UpdateBar = new ActionInfoBarViewModel(L.F("Version {0} is available.", r.Version.ToString(2)), L.T("Update now"),
            new AsyncRelayCommand(About.UpdateNowAsync));
        InfoBars.Add(UpdateBar);
    }

    /// <summary>Closes the app (after an update has started the new copy).</summary>
    public void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    // Demo mode backs up nothing; the app's own needs the profiles found first.
    private IBackupBackend? BackupBackend() =>
        Services == null ? TestHooks.DemoData.BackupBackend()
        : Profiles.Last != null ? new Services.BackupBackend(Services, Profiles.Last, Dialogs) : null;

    // The cleanup engine of the latest discovery (made again when the profiles are found again).
    private (DiscoveryResult D, Services.CleanupBackend B)? _cleanup;

    private ICleanupBackend? CleanupBackend()
    {
        if (Services == null) return _demoCleanup ??= TestHooks.DemoData.CleanupBackend();
        if (Profiles.Last == null) return null;
        if (_cleanup is { } c && ReferenceEquals(c.D, Profiles.Last)) return c.B;
        var b = new Services.CleanupBackend(Services, Profiles.Last, Dialogs, ProfileBytes);
        _cleanup = (Profiles.Last, b);
        return b;
    }

    private ICleanupBackend? _demoCleanup;

    private IHealthBackend? _demoHealth;

    private IHealthBackend? HealthBackend() =>
        Services == null ? _demoHealth ??= TestHooks.DemoData.HealthBackend()
        : Profiles.Last != null ? new Services.HealthBackend(Services, Profiles.Last) : null;

    // The sizes the Profiles tab measured, for the usage bar; null until every card has its size.
    private (long Desktop, long Code)? ProfileBytes()
    {
        var sizes = Profiles.Cards.Select(c => c.Size).ToList();
        if (sizes.Count == 0 || sizes.Any(s => s == null)) return null;
        return (sizes.Sum(s => s!.DesktopBytes), sizes.Sum(s => s!.CodeBytes));
    }

    private IRestoreBackend? RestoreBackend() =>
        Services == null ? TestHooks.DemoData.RestoreBackend()
        : Profiles.Last != null ? new Services.RestoreBackend(Services, Profiles.Last, Dialogs) : null;

    internal async Task DeleteItemAsync(string label, Action<Services.BackupBackend, CancelFlag> remove)
    {
        if (!CanWrite || Services == null || Profiles.Last == null || Dialogs == null) return;
        var title = L.F("Delete {0}", label);
        if (!await Dialogs.ShowPromptAsync(PromptViewModel.Confirm(title,
            L.T("The item goes to quarantine. You can undo this for 7 days in About."), L.T("Delete")))) return;
        if (!CanWrite || Profiles.Last == null) return;
        var backend = new Services.BackupBackend(Services, Profiles.Last, Dialogs);
        var result = await RunJobAsync(title, sink => Services.Jobs.Run("quarantine", (cancel, _) =>
        {
            remove(backend, cancel);
            return new JobResult(JobOutcome.Done, null);
        }, sink), Services.Jobs.Cancel);
        if (result.Message != null) AddLog(result.Message);
    }

    /// <summary>The back-up wizard (all profiles ticked, or only these, set up by the caller: the Move page's Pack);
    /// the list and the cards are refreshed after.</summary>
    public async Task OpenBackupWizardAsync(IReadOnlyList<string>? profileIds = null, Action<BackupWizardViewModel>? setup = null)
    {
        if (Dialogs == null) return;
        if (Services != null && Profiles.Last == null) await Profiles.LoadAsync();
        if (!CanWrite)
        {
            AddLog(WritesOffText);
            return;
        }
        await Profiles.PurgeTask;   // the start-up clean-up is short: the wizard waits for it
        // The wizard plans every file and writes as a job: not beside another task.
        if (IsBusyWithTask || Services?.Jobs.IsBusy == true)
        {
            AddLog(Cpm.Core.Jobs.JobRunner.BusyMessage);
            return;
        }
        var backend = BackupBackend();
        if (backend == null) return;
        var vm = new BackupWizardViewModel(backend, profileIds);
        setup?.Invoke(vm);
        await Dialogs.ShowBackupWizardAsync(vm);
        if (!vm.Made) return;
        AddLog(L.F("Backup made: {0}", L.LtrPath(vm.ArchivePath!)));
        await Profiles.LoadAsync();
        await Backup.LoadAsync();
    }

    /// <summary>The restore wizard, on a chosen backup or at its first step; the lists are refreshed after a restore.</summary>
    public async Task OpenRestoreWizardAsync(string? archivePath = null)
    {
        if (Dialogs == null) return;
        if (Services != null && Profiles.Last == null) await Profiles.LoadAsync();
        if (!CanWrite)
        {
            AddLog(WritesOffText);
            return;
        }
        await Profiles.PurgeTask;
        if (IsBusyWithTask || Services?.Jobs.IsBusy == true)
        {
            AddLog(Cpm.Core.Jobs.JobRunner.BusyMessage);
            return;
        }
        var backend = RestoreBackend();
        if (backend == null) return;
        var dialogs = Dialogs;
        var vm = new RestoreWizardViewModel(backend, archivePath)
        {
            PickFile = title => dialogs.PickOpenFileAsync(title, "cpm"),
            PickFolder = dialogs.PickFolderAsync,
        };
        await dialogs.ShowRestoreWizardAsync(vm);
        if (!vm.Restored) return;
        AddLog(vm.Error ?? L.F("Backup restored: {0}", L.LtrPath(vm.ArchivePath!)));   // a restore that kept only some profiles says so
        await Profiles.LoadAsync();
        await Backup.LoadAsync();
        if (Sessions.IsLoaded) await Sessions.LoadAsync();
    }

    /// <summary>"Restore from file": the system's open-file dialog, then the wizard on that file.</summary>
    public async Task RestoreFromFileAsync()
    {
        if (Dialogs == null) return;
        var path = await Dialogs.PickOpenFileAsync(L.T("Choose a backup"), "cpm");
        if (path != null) await OpenRestoreWizardAsync(path);
    }

    /// <summary>The Move to another PC page (Pack and Unpack).</summary>
    public Task OpenMoveAsync() => Dialogs?.ShowMoveAsync(new MoveViewModel(this)) ?? Task.CompletedTask;

    /// <summary>At start: finds the profiles, then offers to finish or undo a restore that did not finish.</summary>
    public async Task StartAsync()
    {
        await Profiles.LoadAsync();
        await OfferUnfinishedRestoreAsync();
        await CheckForUpdateQuietlyAsync();
    }

    private async Task OfferUnfinishedRestoreAsync()
    {
        if (Services == null || Dialogs == null || Profiles.Last == null) return;
        var journals = Services.Paths.JournalDir;
        var pending = await Task.Run(() => Cpm.Core.Restore.RestoreEngine.FindUnfinished(journals));
        if (pending == null) return;
        var path = pending.JournalPath;
        var journal = await Task.Run(() => Cpm.Core.Restore.RestoreJournal.Load(path));
        var name = journal?.DisplayName ?? pending.ProfileId;
        // In safe mode or inside Claude's view nothing may change: the question waits until it can be answered.
        if (!CanWrite)
        {
            AddLog(L.F("A restore into {0} did not finish. The app offers to finish or undo it once it can change files again; the bar at the top says why it cannot now.", name));
            return;
        }
        var undoing = journal != null && Cpm.Core.Restore.RestoreJournal.IsUndoing(journal);
        var choice = await Dialogs.ShowInterruptedRestoreAsync(new InterruptedRestoreViewModel(name, pending.LastStep, undoing));
        if (choice == InterruptedChoice.Later)
        {
            AddLog(L.F("The unfinished restore into {0} waits. The app asks again at the next start.", name));
            return;
        }
        // The engine undoes a restore that stopped before step 3, and completes an undo that was under way.
        var finish = choice == InterruptedChoice.Finish && pending.LastStep >= 3 && !undoing;
        var backend = new Services.RestoreBackend(Services, Profiles.Last, Dialogs);
        var r = await RunJobAsync(finish ? L.T("Finishing the restore") : L.T("Undoing the restore"),
            sink => backend.ResumeAsync(pending, finish, sink), backend.Cancel);
        if (r.Outcome == Cpm.Core.Jobs.JobOutcome.Done)
        {
            AddLog(finish ? L.F("The unfinished restore into {0} was finished.", name) : L.F("The unfinished restore into {0} was undone.", name));
            // A new profile gets its icon; whether shortcuts were wanted is not known here, so the card's menu makes them.
            if (finish && journal?.Target == Cpm.Core.Restore.RestoreTarget.NewProfile)
                AddLog(await backend.FinishNewProfileAsync(pending.ProfileId, shortcuts: false)
                       ?? L.F("To add the shortcuts of {0}, use Make the shortcuts again on its card.", name));
        }
        else
            AddLog((r.Message ?? L.F("The unfinished restore into {0} was not changed.", name)) + " " + L.T("The app asks again at the next start."));
        await RefreshAllAsync();
    }

    /// <summary>Said when a write is refused in safe mode or inside Claude's view.</summary>
    public static string WritesOffText => L.T("Backups and restores are turned off while the app is in safe mode or was opened inside Claude. The bar at the top says why.");

    private Action? _cancelJob;
    private bool _closeWhenJobEnds;

    /// <summary>The task bar above the log: a backup, check or undo started from a card, a session or the list.</summary>
    public JobPanelViewModel Job { get; }

    [ObservableProperty] public partial bool IsJobRunning { get; private set; }
    [ObservableProperty] public partial string JobTitle { get; private set; } = "";

    /// <summary>Raised when the window should close (a close that waited for the running task to stop).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Runs a job with the task bar shown (step, file n of N, Cancel). One at a time.</summary>
    public async Task<Cpm.Core.Jobs.JobResult> RunJobAsync(string title, Func<Cpm.Core.Jobs.IProgressSink, Task<Cpm.Core.Jobs.JobResult>> run,
        Action cancel, long totalBytes = 0)
    {
        if (IsJobRunning) return new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Failed, Cpm.Core.Jobs.JobRunner.BusyMessage);
        // The window is closing, or Stop was pressed while the task was being prepared: it does not start.
        if (_stopRequested || _stopPending)
        {
            _stopPending = false;
            return new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Cancelled, null);
        }
        if (!await EnoughMemoryAsync())
            return new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Cancelled, L.T("The task was not started: little memory is free."));
        JobTitle = title;
        Job.Start(totalBytes);
        IsJobRunning = true;   // before waiting for the start-up clean-up, so nothing else starts meanwhile
        try
        {
            await Profiles.PurgeTask;   // short; a task started meanwhile waits for it
            // Cancel pressed (or the window closed) while waiting: the task does not start.
            if (Job.IsCancelling || _stopRequested || _stopPending)
            {
                _stopPending = false;
                return new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Cancelled, null);
            }
            _cancelJob = cancel;
            return await run(Job);
        }
        finally
        {
            IsJobRunning = false;
            _cancelJob = null;
            CloseIfAsked();
        }
    }

    /// <summary>Stops the running task, or the one being prepared before it starts (the delete dialog's Stop).</summary>
    public void StopTask()
    {
        if (_cancelJob != null)
        {
            if (Job.CancelCommand.CanExecute(null)) Job.CancelCommand.Execute(null);
            else _cancelJob();
            return;
        }
        if (IsBusyWithTask) _stopPending = true;   // still preparing, or waiting for the start-up clean-up
    }

    private int _preparing;
    private bool _stopRequested;
    private bool _stopPending;

    partial void OnIsJobRunningChanged(bool value) => OnPropertyChanged(nameof(IsBusyWithTask));

    /// <summary>A task is running or being prepared (asking which profiles are open, and so on): the window does not
    /// close or change its language meanwhile.</summary>
    public bool IsBusyWithTask => IsJobRunning || _preparing > 0;

    /// <summary>Marks a task as being prepared until disposed (it becomes a job through RunJobAsync).</summary>
    public IDisposable Preparing()
    {
        _preparing++;
        OnPropertyChanged(nameof(IsBusyWithTask));
        return new Done(() =>
        {
            _preparing--;
            if (_preparing == 0 && !IsJobRunning) _stopPending = false;   // a stop belongs to the task it was pressed for
            OnPropertyChanged(nameof(IsBusyWithTask));
            CloseIfAsked();
        });
    }

    private void CloseIfAsked()
    {
        if (!_closeWhenJobEnds || IsJobRunning || _preparing > 0) return;
        _closeWhenJobEnds = false;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Done(Action done) : IDisposable
    {
        private Action? _done = done;

        public void Dispose()
        {
            _done?.Invoke();
            _done = null;
        }
    }

    /// <summary>SPEC R10: with less than 0.5 GB of memory free, the user is asked before a task starts.</summary>
    private async Task<bool> EnoughMemoryAsync()
    {
        if (Services == null) return true;   // demo mode runs nothing heavy
        var state = Services.Memory != null ? Cpm.Core.Jobs.MemoryGuard.Check(Services.Memory) : Cpm.Core.Jobs.MemoryGuard.Check();
        if (!state.IsLow || Dialogs == null) return true;
        return await Dialogs.ShowPromptAsync(PromptViewModel.Confirm(L.T("Little memory free"), LowMemoryText(state.FreeMb), L.T("Start anyway")));
    }

    /// <summary>The same as a note, for a step the user answers by pressing on (the wizard).</summary>
    public static string LowMemoryNote(long freeMb) =>
        L.F("Only {0} MB of memory is free. The task may be slow, and other programs may slow down too.", freeMb);

    public static string LowMemoryText(long freeMb) =>
        L.F("Only {0} MB of memory is free. The task may be slow, and other programs may slow down too. Start anyway?", freeMb);

    /// <summary>The window is being closed: true when it may close now. While a task runs it is stopped first (a half
    /// written backup is deleted then), false is returned and CloseRequested follows once it has stopped.</summary>
    public bool RequestClose()
    {
        if (!IsBusyWithTask) return true;
        _closeWhenJobEnds = true;
        _stopRequested = true;   // a task still being prepared does not start
        if (IsJobRunning && Job.CancelCommand.CanExecute(null)) Job.CancelCommand.Execute(null);
        return false;
    }

    /// <summary>What happens after first run (finding the profiles, and the wizard when "Back up all" was chosen).</summary>
    public Task AfterFirstRun { get; private set; } = Task.CompletedTask;

    /// <summary>False in safe mode (SPEC R11) and when the app was opened inside Claude's package view (R12).
    /// Every command that changes files checks it.</summary>
    [ObservableProperty] public partial bool CanWrite { get; private set; }

    /// <summary>Raised when the app should close (after reopening itself outside Claude).</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Sets CanWrite and the safe-mode and inside-Claude info bars from the latest discovery.</summary>
    public void SetWriteState(LayoutResult layout, bool insideClaudeView)
    {
        CanWrite = !layout.SafeMode && !insideClaudeView;
        InfoBars.Clear();
        if (layout.SafeMode)
        {
            var text = L.T("This Claude version stores data in a way this app doesn't know yet. Backups, restores and deleting are turned off to keep your data safe.");
            InfoBars.Add(new InfoBarViewModel(layout.Reason != null ? text + " " + layout.Reason : text));
        }
        if (insideClaudeView)
            InfoBars.Add(new ActionInfoBarViewModel(
                L.T("This app was opened from inside Claude, so Windows shows it a different view of your files."),
                L.T("Reopen correctly"), ReopenCommand));
        if (UpdateBar != null) InfoBars.Add(UpdateBar);
    }

    /// <summary>First run, shown over the window until it is finished (null otherwise).</summary>
    [ObservableProperty] public partial FirstRunViewModel? FirstRun { get; private set; }

    /// <summary>Shows first run; when it ends the profiles are found again.</summary>
    public void StartFirstRun(IFirstRunBackend backend)
    {
        var fr = new FirstRunViewModel(backend);
        fr.Finished += (_, _) =>
        {
            FirstRun = null;
            AfterFirstRun = AfterFirstRunAsync(fr.BackUpNowChosen);
        };
        FirstRun = fr;
    }

    private async Task AfterFirstRunAsync(bool backUp)
    {
        await Profiles.LoadAsync();
        if (backUp) await OpenBackupWizardAsync();
    }

    /// <summary>The add-profile wizard; the profiles are found again when it closes.</summary>
    public async Task OpenAddProfileAsync()
    {
        if (Dialogs == null || !CanWrite) return;
        IAddProfileBackend backend = Services != null && Profiles.Last != null
            ? new Services.AddProfileBackend(Services, Profiles.Last, Dialogs)
            : TestHooks.DemoData.AddProfileBackend();
        await Dialogs.ShowAddProfileAsync(new AddProfileViewModel(backend));
        await Profiles.LoadAsync();
    }

    private void Reopen()
    {
        if (Services == null || Environment.ProcessPath == null) return;
        if (Services.Platform.RelaunchOutsideClaude(Environment.ProcessPath, ""))
            ExitRequested?.Invoke(this, EventArgs.Empty);
        else
            AddLog(L.T("Could not reopen the app. Close it and start it from the Start menu or its shortcut."));
    }

    public ObservableCollection<TabItemViewModel> Tabs { get; } = new();
    public ObservableCollection<InfoBarViewModel> InfoBars { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    [ObservableProperty] public partial TileViewModel ProfilesTile { get; set; }
    [ObservableProperty] public partial TileViewModel UsageTile { get; set; }
    [ObservableProperty] public partial TileViewModel BackupTile { get; set; }
    [ObservableProperty] public partial int SelectedTab { get; private set; }
    [ObservableProperty] public partial object? CurrentPage { get; private set; }

    /// <summary>How many times Refresh ran (F5 or the app's own refreshes).</summary>
    public int RefreshCount { get; private set; }

    /// <summary>Raised by Refresh; the tabs that exist reload their data.</summary>
    public event EventHandler? Refreshed;

    [RelayCommand]
    public void SelectTab(int tab)
    {
        if (tab is < 0 or >= Tab.Count) return;
        SelectedTab = tab;
        if (tab == Tab.Sessions && !Sessions.IsLoaded) _ = Sessions.LoadAsync();
        if (tab == Tab.Backup) _ = LoadBackupAsync();
        if (tab == Tab.Health && !Health.IsLoaded) _ = Health.LoadAsync();
        if (tab is Tab.About or Tab.Help)
        {
            About.IsAbout = tab == Tab.About;
            if (About.IsAbout) About.Load();
        }
        foreach (var t in Tabs) t.IsSelected = t.Index == tab;
        CurrentPage = tab switch
        {
            Tab.Profiles => Profiles,
            Tab.Sessions => Sessions,
            Tab.Backup => Backup,
            Tab.Cleanup => Cleanup,
            Tab.Health => Health,
            _ => About,
        };
    }

    [RelayCommand]
    public void Refresh()
    {
        RefreshCount++;
        Refreshed?.Invoke(this, EventArgs.Empty);
        _ = RefreshAllAsync();
    }

    private async Task RefreshAllAsync()
    {
        await Profiles.LoadAsync();
        if (Sessions.IsLoaded) await Sessions.LoadAsync();
        if (Backup.IsLoaded) await Backup.LoadAsync();
        if (Health.IsLoaded) await Health.LoadAsync();
    }

    private async Task LoadBackupAsync()
    {
        if (Services != null && Profiles.Last == null) await Profiles.LoadAsync();
        await Backup.LoadAsync();
    }

    /// <summary>Adds a "HH:mm:ss  message" line to the log strip (the newest at the bottom, at most 500 lines).</summary>
    public void AddLog(string message)
    {
        Log.Add(DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " + message);
        while (Log.Count > 500) Log.RemoveAt(0);
    }

    /// <summary>A window filled with made-up data, for --demo and the snapshot tests. Reads nothing on this PC.</summary>
    public static MainViewModel CreateDemo()
    {
        var vm = new MainViewModel();
        TestHooks.DemoData.Fill(vm);
        return vm;
    }
}
