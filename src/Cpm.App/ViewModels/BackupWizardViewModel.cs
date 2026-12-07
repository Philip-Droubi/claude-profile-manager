// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Archive;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Restore;

namespace Cpm.App.ViewModels;

/// <summary>A profile the backup wizard offers.</summary>
/// <param name="StateUnknown">Listed as open because its state could not be read (not known to be closed).</param>
public sealed record BackupProfileChoice(string Id, string Name, bool StateUnknown = false);

/// <summary>What the wizard (or a quick backup) asks for; the backend turns it into a BackupRequest.</summary>
public sealed record BackupOptions(IReadOnlyList<string> ProfileIds, BackupPreset Preset, IReadOnlyList<string>? OnlySessionIds,
    string Folder, string? Password, string? Hint, bool IncludeFileHistory, bool IncludeCoworkFiles, IReadOnlyList<string>? SkipDesktopFor);

/// <summary>What the Backup &amp; move tab and the back-up wizard need from the rest of the app. The app's own is
/// BackupBackend; demo mode and tests use stand-ins.</summary>
public interface IBackupBackend
{
    IReadOnlyList<BackupProfileChoice> Profiles { get; }

    /// <summary>The backup folder from the settings, or the suggested one.</summary>
    string BackupFolder { get; }

    /// <summary>The "passwordByDefault" setting (on unless turned off).</summary>
    bool PasswordByDefault { get; }

    IDriveFacts Drives { get; }

    /// <summary>The root of the drive Claude keeps its data on.</summary>
    string ClaudeDriveRoot { get; }

    IReadOnlyList<string> FolderSuggestions { get; }
    void SaveFolder(string folder);
    /// <summary>Plans in the background; stops (OperationCanceledException) once <paramref name="c"/> is set.</summary>
    Task<BackupPlan> PlanAsync(BackupOptions o, CancelFlag? c = null);

    /// <summary>The profiles among these whose Claude is open (their app data needs it closed).</summary>
    Task<IReadOnlyList<BackupProfileChoice>> RunningAsync(IReadOnlyList<string> ids);

    /// <summary>Shows the Close-Claude dialog; true once it has closed.</summary>
    Task<bool> CloseAsync(string id);

    /// <summary>Plans again and writes the backup as a job; the result's Value is the BackupResult.</summary>
    Task<JobResult> WriteAsync(BackupOptions o, IProgressSink sink);

    void Cancel();

    /// <summary>Re-reads every file of a backup as a job; the result's Value is the VerifyResult.</summary>
    Task<JobResult> CheckAsync(string path, string? password, IProgressSink sink);

    void ShowInFolder(string path);
    Task<IReadOnlyList<BackupEntry>> ListAsync();
    Task<IReadOnlyList<FinishedRestore>> UndoableAsync();

    /// <summary>The finished Replace restore that keeps this automatic backup, while it can still be undone.</summary>
    FinishedRestore? RestoreOf(BackupEntry automatic, IReadOnlyList<FinishedRestore> undoable);

    /// <summary>Undoes a finished restore as a job; an error text, or null.</summary>
    Task<string?> UndoAsync(FinishedRestore f);

    /// <summary>The hint typed when this backup was protected, or null.</summary>
    string? HintOf(string path);

    /// <summary>The free memory in MB when it is low (SPEC R10: the app asks before starting), else null.</summary>
    long? LowMemoryFreeMb();

    /// <summary>True when the folder exists (may wait for a slow or offline drive: never on the UI thread).</summary>
    bool FolderExists(string path);
}

/// <summary>A profile row in the wizard's first step.</summary>
public sealed partial class BackupProfileRowViewModel : ObservableObject
{
    public BackupProfileRowViewModel(string id, string name, bool isChecked)
    {
        Id = id;
        Name = name;
        IsChecked = isChecked;
        CheckName = name;   // the name is the box's visible text
    }

    public string Id { get; }
    public string Name { get; }
    public string CheckName { get; }
    [ObservableProperty] public partial bool IsChecked { get; set; }
}

/// <summary>A line of the Customize view: a part and its size (Level 1 lines are indented under the one above).</summary>
public sealed record SizeRowViewModel(string Name, string SizeText, int Level)
{
    public Avalonia.Thickness Indent => new(Level * 18, 0, 0, 0);
}


/// <summary>A suggested backup folder (a button that fills in the folder box).</summary>
public sealed class FolderChoiceViewModel
{
    public FolderChoiceViewModel(string path, Action<string> use)
    {
        Path = path;
        UseName = path + ": " + L.T("use this folder");   // starts with the text on the button
        UseCommand = new RelayCommand(() => use(path));
    }

    public string Path { get; }
    public string UseName { get; }
    public IRelayCommand UseCommand { get; }
}

/// <summary>An open profile in the Check step, with its Close button (off while a check runs).</summary>
public sealed class OpenProfileRowViewModel
{
    private readonly Func<Task> _close;

    public OpenProfileRowViewModel(string id, string name, bool stateUnknown, Func<Task> close, Func<bool> canClose)
    {
        Id = id;
        Name = name;
        _close = close;
        ShowClose = !stateUnknown;
        // A profile whose state could not be read is not called open (Close Claude would wait for a state it cannot read).
        Text = stateUnknown
            ? L.F("Could not check whether {0} is closed. Check again, or back up without its app data.", name)
            : L.F("{0} is open. Close it to include its Cowork sessions and settings.", name);
        CloseText = L.F("Close {0}…", name);
        CloseCommand = new AsyncRelayCommand(CloseAsync, canClose);
    }

    public string Id { get; }
    public string Name { get; }
    public string Text { get; }
    public string CloseText { get; }
    public bool ShowClose { get; }
    public IAsyncRelayCommand CloseCommand { get; }
    public Task CloseAsync() => _close();
}

/// <summary>
/// The back-up wizard (SPEC §7): 1 what → 2 where → 3 protect → 4 check → 5 progress → 6 done. The plan is made again
/// inside the job, so a profile opened after the Check step is still caught (SPEC R4). "Back up without them" leaves out
/// the app data of the profiles that were open, and only theirs; going back forgets that choice. The password stays in
/// memory only while the wizard is open. Closing while the backup or a check runs stops it first, then closes.
/// </summary>
public sealed partial class BackupWizardViewModel : ObservableObject
{
    private readonly IBackupBackend _b;
    private readonly IReadOnlyList<string>? _onlySessions;
    private readonly List<BackupProfileChoice> _skipped = new();
    private BackupPlan? _plan;
    private int _checkTicket;
    private int _notesTicket;
    private Task? _sizesRun;
    private bool _sizesAgain;
    private bool _closeWhenStopped;
    private bool _forgotten;   // the window closed: no new plan starts
    private bool _errorFromCheck;
    private bool _writeMemoryAsked;
    private CancelFlag _sizesFlag = new();
    private CancelFlag _checkFlag = new();
    private bool _checkMemoryAsked;

    public BackupWizardViewModel(IBackupBackend backend, IReadOnlyList<string>? profileIds = null, IReadOnlyList<string>? onlySessionIds = null)
    {
        _b = backend;
        _onlySessions = onlySessionIds;
        FileHistoryText = L.T("Undo history (Claude Code's file history)");
        CoworkText = L.T("Cowork files");
        foreach (var p in backend.Profiles)
        {
            var row = new BackupProfileRowViewModel(p.Id, p.Name, profileIds == null || profileIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase));
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(BackupProfileRowViewModel.IsChecked)) return;
                NextCommand?.NotifyCanExecuteChanged();
                Ready = RefreshSizes();
            };
            Profiles.Add(row);
        }
        foreach (var f in backend.FolderSuggestions) FolderSuggestions.Add(new FolderChoiceViewModel(f, x => Folder = x));
        Protect = new PasswordFieldsViewModel(showHint: true);
        Protect.NoPassword = !backend.PasswordByDefault;
        Protect.Changed += (_, _) => NextCommand?.NotifyCanExecuteChanged();
        Job = new JobPanelViewModel(backend.Cancel);
        NextCommand = new AsyncRelayCommand(NextAsync, CanNext);
        BackCommand = new RelayCommand(() => Step = Math.Max(0, Step - 1), () => Step is >= 1 and <= 3 && !IsChecking);
        BackUpWithoutThemCommand = new AsyncRelayCommand(BackUpWithoutThemAsync, () => RunningProfiles.Count > 0 && !IsChecking);
        ShowInFolderCommand = new RelayCommand(() =>
        {
            var path = ArchivePath;
            if (path != null) _ = Task.Run(() => _b.ShowInFolder(path));   // never on the UI thread: it asks the drive
        });
        CheckAgainCommand = new AsyncRelayCommand(CheckAgainAsync, () => ArchivePath != null && !IsCheckingAgain);
        RecheckCommand = new AsyncRelayCommand(() => RefreshCheckAsync(), () => Step == 3 && !IsChecking);
        Folder = backend.BackupFolder;
        Ready = RefreshSizes();
    }

    public ObservableCollection<BackupProfileRowViewModel> Profiles { get; } = new();
    public ObservableCollection<SizeRowViewModel> CustomizeRows { get; } = new();
    public ObservableCollection<FolderChoiceViewModel> FolderSuggestions { get; } = new();
    public ObservableCollection<string> FolderNotes { get; } = new();
    public ObservableCollection<string> Blockers { get; } = new();
    public ObservableCollection<string> Warnings { get; } = new();
    public ObservableCollection<OpenProfileRowViewModel> RunningProfiles { get; } = new();
    public ObservableCollection<string> Skipped { get; } = new();
    public ObservableCollection<string> DoneWarnings { get; } = new();

    public PasswordFieldsViewModel Protect { get; }
    public JobPanelViewModel Job { get; }
    public IAsyncRelayCommand NextCommand { get; }
    public IRelayCommand BackCommand { get; }
    public IAsyncRelayCommand BackUpWithoutThemCommand { get; }
    public IRelayCommand ShowInFolderCommand { get; }
    public IAsyncRelayCommand CheckAgainCommand { get; }
    /// <summary>The Check step's "Check again" (a blocker may name a state that has changed since).</summary>
    public IAsyncRelayCommand RecheckCommand { get; }

    /// <summary>Completes when the sizes of the first step are known (for the latest choice).</summary>
    public Task Ready { get; private set; }

    /// <summary>Completes when the notes of the folder typed last are shown (the drive is read in the background).</summary>
    public Task FolderNotesTask { get; private set; } = Task.CompletedTask;

    /// <summary>True once a backup was made (the list and the cards are refreshed then).</summary>
    public bool Made => ArchivePath != null;

    /// <summary>Raised when the wizard should close.</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep0), nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(IsStep4), nameof(IsStep5),
        nameof(StepTitle), nameof(NextText), nameof(ShowNext), nameof(ShowCancel), nameof(ShowBack))]
    public partial int Step { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSessionsPreset), nameof(IsMovePreset), nameof(IsFullPreset))]
    public partial BackupPreset Preset { get; set; }

    [ObservableProperty] public partial bool IncludeFileHistory { get; set; }
    [ObservableProperty] public partial bool IncludeCoworkFiles { get; set; }
    [ObservableProperty] public partial bool ShowCustomize { get; set; }
    [ObservableProperty] public partial string FileHistoryText { get; private set; }
    [ObservableProperty] public partial string CoworkText { get; private set; }
    [ObservableProperty] public partial string TotalText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial string Folder { get; set; } = "";

    [ObservableProperty] public partial string FolderFreeText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackUpWithoutThemCommand), nameof(BackCommand), nameof(RecheckCommand))]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty] public partial string EstimateText { get; private set; } = "";
    [ObservableProperty] public partial string FreeText { get; private set; } = "";
    [ObservableProperty] public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Made), nameof(ArchivePathText))]
    [NotifyCanExecuteChangedFor(nameof(CheckAgainCommand))]
    public partial string? ArchivePath { get; private set; }

    [ObservableProperty] public partial string DoneText { get; private set; } = "";
    public string? ArchivePathText => ArchivePath == null ? null : L.LtrPath(ArchivePath);
    [ObservableProperty] public partial string CheckText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckAgainCommand), nameof(NextCommand))]
    public partial bool IsCheckingAgain { get; private set; }

    public bool IsStep0 => Step == 0;
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool IsStep4 => Step == 4;
    public bool IsStep5 => Step == 5;
    public bool ShowNext => Step != 4;
    public bool ShowCancel => Step < 4;
    public bool ShowBack => Step is >= 1 and <= 3;
    public bool HasRunning => RunningProfiles.Count > 0;
    public bool HasBlockers => Blockers.Count > 0;
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasSkipped => Skipped.Count > 0;
    public bool HasFolderNotes => FolderNotes.Count > 0;
    public bool HasSuggestions => FolderSuggestions.Count > 0;

    /// <summary>True when the app data of some profiles is left out ("Back up without them").</summary>
    public bool SkipDesktopParts => _skipped.Count > 0;
    public IReadOnlyList<string> SkippedProfiles => _skipped.Select(p => p.Id).ToList();
    public bool HasSkipNote => _skipped.Count > 0;

    /// <summary>The note shows on the Check step unless the plan's warnings already name every left-out profile.</summary>
    public bool ShowSkipNote => HasSkipNote && !_skipped.All(p => Warnings.Any(w => w.Contains(p.Name, StringComparison.Ordinal)));

    public string SkipNote => _skipped.Count switch
    {
        0 => "",
        1 => L.F("The app data of {0} (Code tab and Cowork sessions, desktop settings) is left out, because its Claude is open. Its Claude Code sessions and settings are in the backup.",
            _skipped[0].Name),
        _ => L.F("The app data of {0} (Code tab and Cowork sessions, desktop settings) is left out, because their Claude is open. Their Claude Code sessions and settings are in the backup.",
            string.Join(", ", _skipped.Select(p => p.Name))),
    };

    public bool IsSessionsPreset { get => Preset == BackupPreset.SessionsAndSettings; set { if (value) Preset = BackupPreset.SessionsAndSettings; } }
    public bool IsMovePreset { get => Preset == BackupPreset.Move; set { if (value) Preset = BackupPreset.Move; } }
    public bool IsFullPreset { get => Preset == BackupPreset.FullCopyThisPc; set { if (value) Preset = BackupPreset.FullCopyThisPc; } }

    public string StepTitle => Step switch
    {
        0 => L.T("Step 1 of 6: What to back up"),
        1 => L.T("Step 2 of 6: Where to keep it"),
        2 => L.T("Step 3 of 6: Protect it"),
        3 => L.T("Step 4 of 6: Check"),
        4 => L.T("Step 5 of 6: Backing up"),
        _ => L.T("Step 6 of 6: Done"),
    };

    public string NextText => Step switch { 3 => L.T("Back up"), 5 => L.T("Done"), _ => L.T("Next") };

    partial void OnStepChanged(int value)
    {
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
        RecheckCommand.NotifyCanExecuteChanged();
        // Back on step 1 after a change that was still waiting for its sizes: they are planned now.
        if (value == 0 && _sizesAgain) Ready = RefreshSizes();
        // Going back before the Check step forgets "Back up without them": the next check asks again.
        if (value < 3 && _skipped.Count > 0)
        {
            _skipped.Clear();
            NotifySkipped();
        }
    }

    partial void OnIsCheckingChanged(bool value)
    {
        foreach (var r in RunningProfiles) r.CloseCommand.NotifyCanExecuteChanged();
    }

    private void NotifySkipped()
    {
        OnPropertyChanged(nameof(SkipDesktopParts));
        OnPropertyChanged(nameof(SkippedProfiles));
        OnPropertyChanged(nameof(HasSkipNote));
        OnPropertyChanged(nameof(ShowSkipNote));
        OnPropertyChanged(nameof(SkipNote));
    }

    // The presets copy the same allow-list; their defaults differ. A full copy holds the sign-in and needs a password.
    partial void OnPresetChanged(BackupPreset value)
    {
        IncludeFileHistory = value != BackupPreset.SessionsAndSettings;
        IncludeCoworkFiles = value != BackupPreset.SessionsAndSettings;
        Protect.NoneAllowed = value != BackupPreset.FullCopyThisPc;
        Ready = RefreshSizes();
    }

    partial void OnFolderChanged(string value)
    {
        if (Step == 1) RefreshFolderNotes();
    }

    private IReadOnlyList<string> CheckedIds() => Profiles.Where(p => p.IsChecked).Select(p => p.Id).ToList();

    private BackupOptions Options() => new(CheckedIds(), Preset, _onlySessions, Folder.Trim(), Protect.Value, Protect.HintValue,
        IncludeFileHistory, IncludeCoworkFiles, _skipped.Count > 0 ? _skipped.Select(p => p.Id).ToList() : null);

    /// <summary>A folder on a drive letter (D:\…, \\?\D:\…) or a network share (\\server\share\…). Other device and
    /// volume paths are refused: their free space and format cannot be checked.</summary>
    public static bool IsSupportedFolder(string folder)
    {
        folder = folder.Trim().Replace('/', '\\');   // "//?/..." is a device path too
        if (folder.Length == 0 || !Path.IsPathFullyQualified(folder)) return false;
        if (folder.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
        if (folder.StartsWith(@"\\?\", StringComparison.Ordinal) || folder.StartsWith(@"\\.\", StringComparison.Ordinal))
            return folder.Length >= 6 && char.IsAsciiLetter(folder[4]) && folder[5] == ':';
        return true;
    }

    private bool CanNext() => Step switch
    {
        0 => Profiles.Any(p => p.IsChecked),
        1 => IsSupportedFolder(Folder),
        2 => Protect.IsValid,
        3 => !IsChecking && _plan != null && _plan.Blockers.Count == 0,
        5 => !IsCheckingAgain,
        _ => false,
    };

    public async Task NextAsync()
    {
        if (!CanNext()) return;
        switch (Step)
        {
            case 0:
                Step = 1;
                RefreshFolderNotes();
                break;
            case 1:
                Step = 2;
                break;
            case 2:
                Step = 3;
                Error = null;
                await RefreshCheckAsync();
                break;
            case 3:
                await WriteAsync();
                break;
            case 5:
                Close();
                break;
        }
    }

    // ------------------------------------------------------------------ step 1: what, with sizes

    // One sizes plan at a time (each walks every file of the ticked profiles): a change while one runs plans again once
    // it ends, for the choice as it is then.
    private Task RefreshSizes()
    {
        if (_sizesRun is { IsCompleted: false })
        {
            _sizesAgain = true;
            return _sizesRun;
        }
        _sizesRun = SizesLoopAsync();
        return _sizesRun;
    }

    private async Task SizesLoopAsync()
    {
        do
        {
            _sizesAgain = false;
            await RefreshSizesOnceAsync();
        } while (_sizesAgain && Step == 0 && !_forgotten);   // the sizes only matter on step 1
    }

    private async Task RefreshSizesOnceAsync()
    {
        if (_forgotten) return;
        var ids = CheckedIds();
        if (ids.Count == 0)
        {
            CustomizeRows.Clear();
            FileHistoryText = L.T("Undo history (Claude Code's file history)");
            CoworkText = L.T("Cowork files");
            TotalText = "";
            return;
        }
        BackupPlan plan;
        try
        {
            _sizesFlag = new CancelFlag();
            plan = await _b.PlanAsync(new BackupOptions(ids, Preset, _onlySessions, Folder.Trim().Length > 0 ? Folder.Trim() : _b.BackupFolder,
                null, null, IncludeFileHistory: true, IncludeCoworkFiles: true, SkipDesktopFor: null), _sizesFlag);
        }
        catch (OperationCanceledException)
        {
            return;   // the wizard closed
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // The old sizes no longer hold for this choice.
            CustomizeRows.Clear();
            FileHistoryText = L.T("Undo history (Claude Code's file history)");
            CoworkText = L.T("Cowork files");
            TotalText = "";
            return;
        }
        if (_sizesAgain) return;   // the choice changed meanwhile: the next round shows it
        static bool History(PlannedFile f) => f.Root == "codeConfig" && f.Rel.StartsWith("file-history/", StringComparison.Ordinal);
        var history = plan.Files.Where(History).Sum(f => f.Size);
        var cowork = plan.Files.Where(f => f.Root == "coworkFiles").Sum(f => f.Size);
        FileHistoryText = L.F("Undo history (Claude Code's file history) · {0}", L.Ltr(Fmt.Size(history)));
        CoworkText = L.F("Cowork files · {0}", L.Ltr(Fmt.Size(cowork)));

        CustomizeRows.Clear();
        foreach (var row in Profiles.Where(p => p.IsChecked))
        {
            var mine = plan.Files.Where(f => f.ProfileId == row.Id).ToList();
            CustomizeRows.Add(new SizeRowViewModel(row.Name, L.Ltr(Fmt.Size(mine.Sum(f => f.Size))), 0));
            CustomizeRows.Add(new SizeRowViewModel(L.T("Claude app data (Code tab, Cowork, settings)"), L.Ltr(Fmt.Size(mine.Where(f => f.Root == "desktopData").Sum(f => f.Size))), 1));
            CustomizeRows.Add(new SizeRowViewModel(L.T("Claude Code sessions and settings"), L.Ltr(Fmt.Size(mine.Where(f => f.Root != "desktopData" && !History(f)).Sum(f => f.Size))), 1));
            CustomizeRows.Add(new SizeRowViewModel(L.T("Undo history"), L.Ltr(Fmt.Size(mine.Where(History).Sum(f => f.Size))), 1));
        }
        CustomizeRows.Add(new SizeRowViewModel(L.T("Cowork files (shared by all profiles)"), L.Ltr(Fmt.Size(cowork)), 0));
        if (plan.Excluded.Count > 0)
        {
            CustomizeRows.Add(new SizeRowViewModel(L.T("Left out (caches, logs, programs, sign-in)"), L.Ltr(Fmt.Size(plan.Excluded.Sum(x => x.Bytes))), 0));
            // The rule names are English keys; the language files translate them.
            foreach (var x in plan.Excluded.OrderByDescending(x => x.Bytes))
                CustomizeRows.Add(new SizeRowViewModel(L.F("{0}: {1}", L.T(x.Rule), L.P(x.Count, "{0} file", "{0} files")), L.Ltr(Fmt.Size(x.Bytes)), 1));
        }
        TotalText = L.F("About {0} with everything ticked.", L.Ltr(Fmt.Size(plan.Bytes)));
    }

    // ------------------------------------------------------------------ step 2: where

    // The drive is read in the background (a sleeping network drive can take long to answer); only the latest folder shows.
    private void RefreshFolderNotes() => FolderNotesTask = RefreshFolderNotesAsync();

    private async Task RefreshFolderNotesAsync()
    {
        var ticket = ++_notesTicket;
        var folder = Folder.Trim();
        if (folder.Length == 0 || !Path.IsPathFullyQualified(folder))
        {
            FolderNotes.Clear();
            FolderFreeText = "";
            if (folder.Length > 0) FolderNotes.Add(L.T("Type a full folder path, for example D:\\Claude Backups."));
            OnPropertyChanged(nameof(HasFolderNotes));
            return;
        }
        if (!IsSupportedFolder(folder))
        {
            FolderNotes.Clear();
            FolderFreeText = "";
            FolderNotes.Add(L.T("Choose a folder on a drive letter (for example D:\\Claude Backups) or on a network share (\\\\server\\share)."));
            OnPropertyChanged(nameof(HasFolderNotes));
            return;
        }
        var drives = _b.Drives;
        DriveFactsRead facts;
        try { facts = await Task.Run(() => new DriveFactsRead(drives.For(folder), drives.IsInSyncFolder(folder))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return; }
        if (ticket != _notesTicket) return;
        var fact = facts.Fact;
        FolderNotes.Clear();
        // A drive that is not connected (or could not be read) reports 0 bytes and no format: its space is unknown.
        var unreadable = fact.FreeBytes == 0 && fact.Format.Length == 0;
        FolderFreeText = fact.FreeBytes < 0 || unreadable ? L.F("Free space on {0}: unknown", L.Ltr(fact.Root))
            : L.F("{0} free on {1}", L.Ltr(Fmt.Size(fact.FreeBytes)), L.Ltr(fact.Root));
        if (unreadable) FolderNotes.Add(L.F("{0} cannot be read. Is the drive connected?", L.Ltr(fact.Root)));
        if (facts.Synced)
            FolderNotes.Add(L.T("This folder is synced to the cloud (OneDrive, Dropbox or Google Drive). The backup will be uploaded there too; use a password if that matters."));
        if (fact.Format.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) && !fact.Format.Equals("exFAT", StringComparison.OrdinalIgnoreCase))
            FolderNotes.Add(L.T("This drive uses FAT32, which cannot hold a file over 4 GB."));
        if (string.Equals(Path.GetPathRoot(folder)?.TrimEnd('\\', '/'), _b.ClaudeDriveRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            FolderNotes.Add(L.T("This folder is on the same drive as Claude's data. If that drive fails, the backup is lost with it."));
        if (!unreadable && fact.FreeBytes >= 0 && fact.FreeBytes < 10L << 30)
            FolderNotes.Add(L.T("This drive has little free space left."));
        OnPropertyChanged(nameof(HasFolderNotes));
    }

    private sealed record DriveFactsRead(Cpm.Core.Backup.DriveFact Fact, bool Synced);

    // ------------------------------------------------------------------ step 4: check

    /// <summary>Checks again (after a profile was closed, or "Back up without them"). Only the latest check is shown.</summary>
    public Task RecheckAsync() => RefreshCheckAsync();

    /// <param name="clearError">A check the user asked for clears an earlier failure's message once it passes; the
    /// check right after a failed write keeps it, so the user sees why.</param>
    private async Task RefreshCheckAsync(bool clearError = true)
    {
        var ticket = ++_checkTicket;
        IsChecking = true;
        try
        {
            // A sizes plan still running from step 1 ends first: two plans of every file at once is too much memory.
            if (_sizesRun is { IsCompleted: false } sizes)
                try { await sizes; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
            if (_forgotten) return;   // closed while waiting for the sizes
            var o = Options();
            _checkFlag.Set();   // an older check's walk stops: only the latest is shown anyway
            var flag = _checkFlag = new CancelFlag();
            var plan = await _b.PlanAsync(o, flag);
            var running = (await _b.RunningAsync(o.ProfileIds)).Where(r => !_skipped.Any(s => s.Id == r.Id)).ToList();
            var drives = _b.Drives;
            var fact = await Task.Run(() => drives.For(o.Folder));
            if (ticket != _checkTicket) return;   // a newer check is under way
            _plan = plan;
            Blockers.Clear();
            foreach (var x in plan.Blockers) Blockers.Add(x);
            Warnings.Clear();
            foreach (var x in plan.Warnings) Warnings.Add(x);
            if (_b.LowMemoryFreeMb() is { } free) Warnings.Add(MainViewModel.LowMemoryNote(free));   // SPEC R10
            RunningProfiles.Clear();
            foreach (var r in running)
                RunningProfiles.Add(new OpenProfileRowViewModel(r.Id, r.Name, r.StateUnknown, async () =>
                {
                    if (await _b.CloseAsync(r.Id)) await RefreshCheckAsync();
                }, () => !IsChecking));
            EstimateText = L.F("About {0} in {1}.", L.Ltr(Fmt.Size(plan.Bytes)), L.P(plan.Files.Count, "{0} file", "{0} files"));
            FreeText = fact.FreeBytes < 0 || (fact.FreeBytes == 0 && fact.Format.Length == 0) ? L.F("Free space on {0}: unknown", L.Ltr(fact.Root))
                : L.F("{0} free on {1}", L.Ltr(Fmt.Size(fact.FreeBytes)), L.Ltr(fact.Root));
            if (_errorFromCheck || clearError)
            {
                Error = null;
                _errorFromCheck = false;
            }
        }
        catch (OperationCanceledException) when (ticket != _checkTicket || _checkFlag.IsSet)
        {
            // replaced by a newer check, or the wizard closed
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (ticket != _checkTicket) return;
            // Nothing of the previous check holds now: only the error shows.
            _plan = null;
            Blockers.Clear();
            Warnings.Clear();
            RunningProfiles.Clear();
            EstimateText = "";
            FreeText = "";
            Error = e.Message;
            _errorFromCheck = true;
        }
        finally
        {
            if (ticket == _checkTicket)
            {
                IsChecking = false;
                OnPropertyChanged(nameof(HasRunning));
                OnPropertyChanged(nameof(HasBlockers));
                OnPropertyChanged(nameof(HasWarnings));
                OnPropertyChanged(nameof(ShowSkipNote));
                NextCommand.NotifyCanExecuteChanged();
                BackUpWithoutThemCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>"Back up without them": leaves out the app data of the profiles that are open now (only theirs), so
    /// they need not close. Said on the Check and Done steps.</summary>
    public async Task BackUpWithoutThemAsync()
    {
        foreach (var r in RunningProfiles)
            if (!_skipped.Any(s => s.Id == r.Id)) _skipped.Add(new BackupProfileChoice(r.Id, r.Name));
        NotifySkipped();
        await RefreshCheckAsync();
    }

    // ------------------------------------------------------------------ steps 5 and 6

    private async Task WriteAsync()
    {
        // SPEC R10: with little memory free, the user is asked first; pressing Back up again is the answer.
        if (!_writeMemoryAsked && _b.LowMemoryFreeMb() is { } free)
        {
            _writeMemoryAsked = true;
            Error = L.F("Only {0} MB of memory is free. The backup may be slow, and other programs may slow down too. Press Back up again to start anyway.", free);
            return;
        }
        Error = null;
        Step = 4;
        Job.Start(_plan?.Bytes ?? 0);
        var r = await _b.WriteAsync(Options(), Job);
        var made = r.Outcome == JobOutcome.Done && r.Value is BackupResult;
        if (r.Value is BackupResult result && made)
        {
            ArchivePath = result.ArchivePath;
            Skipped.Clear();
            foreach (var s in result.Skipped) Skipped.Add(s);
            DoneWarnings.Clear();
            foreach (var w in result.Warnings) DoneWarnings.Add(w);
            // The left-out app data is said on Done too (the planner's warning names them; a stand-in may not).
            if (HasSkipNote && !_skipped.All(p => result.Warnings.Any(w => w.Contains(p.Name, StringComparison.Ordinal)))) DoneWarnings.Add(SkipNote);
            OnPropertyChanged(nameof(HasSkipped));
            DoneText = L.T("Backup made and checked.");
            _b.SaveFolder(Folder.Trim());
        }
        if (_closeWhenStopped)
        {
            Forget();
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (made)
        {
            Step = 5;
            return;
        }
        Error = r.Outcome == JobOutcome.Cancelled ? L.T("The backup was stopped. Nothing was kept.") : r.Message ?? L.T("The backup could not be made.");
        Step = 3;
        await RefreshCheckAsync(clearError: false);
    }

    public async Task CheckAgainAsync()
    {
        if (ArchivePath == null) return;
        if (!_checkMemoryAsked && _b.LowMemoryFreeMb() is { } free)
        {
            _checkMemoryAsked = true;
            CheckText = L.F("Only {0} MB of memory is free. The check may be slow. Press Check again once more to start anyway.", free);
            return;
        }
        IsCheckingAgain = true;
        CheckText = L.T("Checking…");
        try
        {
            var r = await _b.CheckAsync(ArchivePath, Protect.Value, new JobPanelViewModel(() => { }, post: _ => { }));
            CheckText = r.Outcome == JobOutcome.Done && r.Value is VerifyResult v
                ? v.Ok ? L.T("Checked again: every file is as it was written.") : L.F("Damaged files: {0}", string.Join(", ", v.Damaged.Take(5)))
                : r.Outcome == JobOutcome.Cancelled ? L.T("The check was stopped.") : r.Message ?? L.T("The check could not be done.");
        }
        finally
        {
            IsCheckingAgain = false;
            if (_closeWhenStopped)
            {
                Forget();
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Snapshot tests: the progress step with a sample report, without starting anything.</summary>
    public void ShowProgressForSnapshot()
    {
        Step = 4;
        Job.ShowSampleForSnapshot();
    }

    /// <summary>Done or Cancel: forgets the password and closes.</summary>
    public void Close()
    {
        if (Step == 4 || IsCheckingAgain) return;
        Forget();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The window is being closed: true when it may close now (the password is forgotten). While the backup or
    /// a check runs, that is stopped first and false is returned; CloseRequested follows once it has stopped.</summary>
    public bool RequestClose()
    {
        if (Step == 4 || IsCheckingAgain)
        {
            _closeWhenStopped = true;
            if (Step == 4) Job.CancelCommand.Execute(null);
            else _b.Cancel();
            return false;
        }
        Forget();
        return true;
    }

    /// <summary>Forgets the password and stops the plans still walking the files (the window is closing).</summary>
    public void Forget()
    {
        _forgotten = true;
        Protect.Clear();
        _sizesFlag.Set();
        _checkFlag.Set();
    }
}
