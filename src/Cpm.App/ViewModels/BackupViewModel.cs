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

/// <summary>One backup in the list: profile, date, size, a lock when it has a password, and whether it was checked.</summary>
public sealed partial class BackupEntryViewModel : ObservableObject
{
    private readonly Func<FinishedRestore, Task> _undo;
    private readonly Func<bool> _canWrite;

    public BackupEntryViewModel(BackupEntry e, FinishedRestore? restore, DateTime nowUtc, BackupViewModel owner, string? profileName = null)
    {
        Entry = e;
        Restore = restore;
        _undo = owner.UndoAsync;
        _canWrite = () => owner.Owner.CanWrite;
        // An automatic backup is a folder named "<time>-<profile id>": it is shown by the profile's name.
        Name = e.Automatic && profileName != null ? L.F("Automatic backup of {0}", profileName) : Path.GetFileName(e.Path.TrimEnd('\\', '/'));
        ProfileText = (e.Automatic ? profileName : null) ?? e.ProfileLabel ?? (e.Encrypted ? L.T("Protected with a password") : L.T("Unknown profiles"));
        DateText = RelativeTime.Ago(e.CreatedUtc, nowUtc);
        SizeText = L.Ltr(Fmt.Size(e.Bytes));
        StatusText = StatusFor(e.Status);
        Status = e.Status;
        RestoreCommand = new RelayCommand(() => owner.Restore(this),
            () => !IsAutomatic && Status is BackupCatalog.Ok or BackupCatalog.Locked or BackupCatalog.Checked);
        CheckCommand = new AsyncRelayCommand(() => owner.CheckAsync(this), () => !IsAutomatic && e.Status != BackupCatalog.Newer);
        DeleteCommand = new AsyncRelayCommand(async () =>
        {
            await owner.Owner.DeleteItemAsync(Name, (backend, cancel) => backend.DeleteBackup(Entry, cancel));
            await owner.LoadAsync();
        }, () => !IsAutomatic && _canWrite() && owner.Owner.Services != null);
        ShowInFolderCommand = new RelayCommand(() => owner.ShowInFolder(this));
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => CanUndo && _canWrite());
        RestoreName = L.F("Restore {0}", Name);
        CheckName = L.F("Check {0}", Name);
        ShowName = L.F("Show in folder: {0}", Name);
        UndoName = L.F("Undo the restore that made {0}", Name);
    }

    public BackupEntry Entry { get; }
    public FinishedRestore? Restore { get; }
    public string Name { get; }
    public string ProfileText { get; }
    public string DateText { get; }
    public string SizeText { get; }
    public string SubLine => L.F("{0} · {1} · {2}", ProfileText, DateText, SizeText);
    public bool IsLocked => Entry.Encrypted;
    public string LockText => L.T("Password");
    public bool IsAutomatic => Entry.Automatic;
    public bool NotAutomatic => !Entry.Automatic;
    public bool IsDamaged => StatusText == L.T("Damaged") || StatusText == L.T("Cannot be read now");

    /// <summary>An automatic backup can be undone while the Replace restore that made it still can.</summary>
    public bool CanUndo => IsAutomatic && Restore != null;

    public string? UndoTip => IsAutomatic && Restore == null
        ? L.T("The restore that made this backup can no longer be undone. It is deleted after 7 days.") : null;

    public IRelayCommand RestoreCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }
    public IAsyncRelayCommand CheckCommand { get; }
    public IRelayCommand ShowInFolderCommand { get; }
    public IAsyncRelayCommand UndoCommand { get; }
    public string RestoreName { get; }
    public string CheckName { get; }
    public string ShowName { get; }
    public string UndoName { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDamaged))]
    public partial string StatusText { get; set; }

    /// <summary>The status as it is now: the list's, then what a Check found. Restore follows it.</summary>
    public string Status { get; private set; }

    /// <summary>Sets the status a Check found (Checked, Damaged, Unreadable), so chip and buttons agree.</summary>
    public void SetStatus(string status)
    {
        Status = status;
        StatusText = StatusFor(status);
        RestoreCommand.NotifyCanExecuteChanged();
    }

    public Task UndoAsync() => Restore != null && _canWrite() ? _undo(Restore) : Task.CompletedTask;

    public static string StatusFor(string status) => status switch
    {
        BackupCatalog.Ok => L.T("Not checked yet"),
        BackupCatalog.Locked => L.T("Not checked yet"),
        BackupCatalog.Checked => L.T("Checked"),
        BackupCatalog.Damaged => L.T("Damaged"),
        BackupCatalog.Unreadable => L.T("Cannot be read now"),
        BackupCatalog.Newer => L.T("Made by a newer version"),
        BackupCatalog.AutomaticStatus => L.T("Automatic"),
        _ => status,
    };
}

/// <summary>What a backup from the card, a session or the delete dialog came to: made (with its file), cancelled
/// (neither made nor an error), or an error.</summary>
public sealed record BackupOutcome(bool Made, string? Error, string? ArchivePath)
{
    public static readonly BackupOutcome Cancelled = new(false, null, null);
    public static BackupOutcome Failed(string error) => new(false, error, null);
}

/// <summary>A finished restore that can still be undone.</summary>
public sealed class UndoableRestoreViewModel
{
    private readonly Func<FinishedRestore, Task> _undo;

    public UndoableRestoreViewModel(FinishedRestore f, string profileName, DateTime nowUtc, Func<FinishedRestore, Task> undo, Func<bool> canWrite)
    {
        Restore = f;
        _undo = undo;
        var how = f.Target switch
        {
            RestoreTarget.NewProfile => L.F("Restored as the new profile {0}", profileName),
            RestoreTarget.AddTo => L.F("Restored into {0}", profileName),
            _ => L.F("Replaced {0} with a backup", profileName),
        };
        Text = L.F("{0} · {1}", how, RelativeTime.Ago(f.FinishedUtc, nowUtc));
        if (f.ArchiveName != null) Text += " · " + f.ArchiveName + " · " + f.SourceLabel;
        if (f.RemainingFiles is { } left)
            Text += "\n" + (f.Target switch
            {
                RestoreTarget.NewProfile => L.T("Undo removes the new profile and keeps its folders in quarantine for 7 days."),
                RestoreTarget.Replace => L.T("Undo moves the current profile folders to quarantine and puts the automatic backup back."),
                _ => L.F("Undo moves {0} remaining restored files to quarantine, puts back {1} replaced files, and reverses applicable settings changes.", left, f.PutBack),
            });
        ChangedText = f.ChangedSince.Count == 0 ? ""
            : L.P(f.ChangedSince.Count, "{0} file changed since then. Undo moves it to the quarantine with the rest.",
                "{0} files changed since then. Undo moves them to the quarantine with the rest.");
        UndoName = L.F("Undo: {0}", how);
        UndoCommand = new AsyncRelayCommand(UndoAsync, canWrite);
    }

    public FinishedRestore Restore { get; }
    public string Text { get; }
    public string ChangedText { get; }
    public bool HasChanged => ChangedText.Length > 0;
    public string UndoName { get; }
    public IAsyncRelayCommand UndoCommand { get; }
    public Task UndoAsync() => _undo(Restore);
}

/// <summary>
/// The Backup &amp; move tab: the backup folder with its free space, the backups in it and the automatic ones a Replace
/// keeps, the restores that can still be undone, and the actions. The card's Back up, a session's Back up and the delete
/// dialog's "Make a backup first" write backups through here too; with "passwordByDefault" on they ask for the password
/// in their own confirm dialog. Passwords are never stored. Jobs started here show in the window's task bar, with Cancel.
/// </summary>
public sealed partial class BackupViewModel : ObservableObject
{
    private readonly Func<IBackupBackend?> _backend;

    public BackupViewModel(MainViewModel owner, Func<IBackupBackend?> backend)
    {
        Owner = owner;
        _backend = backend;
        BackUpNowCommand = new AsyncRelayCommand(() => Owner.OpenBackupWizardAsync(), () => Owner.CanWrite && !Owner.IsBusyWithTask);
        RestoreFromFileCommand = new AsyncRelayCommand(() => Owner.RestoreFromFileAsync(), () => Owner.CanWrite);
        MoveCommand = new AsyncRelayCommand(() => Owner.OpenMoveAsync());
        ChangeFolderCommand = new AsyncRelayCommand(ChangeFolderAsync, () => Owner.CanWrite);
        // The folder is made by the first backup: until then there is nothing to open.
        OpenFolderCommand = new RelayCommand(() => ShowInBackground(Folder), () => FolderExists);
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.IsJobRunning) or nameof(MainViewModel.IsBusyWithTask)) BackUpNowCommand.NotifyCanExecuteChanged();
            if (e.PropertyName != nameof(MainViewModel.CanWrite)) return;
            BackUpNowCommand.NotifyCanExecuteChanged();
            RestoreFromFileCommand.NotifyCanExecuteChanged();
            ChangeFolderCommand.NotifyCanExecuteChanged();
            foreach (var u in Undoable) u.UndoCommand.NotifyCanExecuteChanged();
            foreach (var x in Entries)
            {
                x.UndoCommand.NotifyCanExecuteChanged();
                x.DeleteCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public MainViewModel Owner { get; }
    public ObservableCollection<BackupEntryViewModel> Entries { get; } = new();
    public ObservableCollection<UndoableRestoreViewModel> Undoable { get; } = new();
    public IAsyncRelayCommand BackUpNowCommand { get; }
    public IAsyncRelayCommand RestoreFromFileCommand { get; }
    public IAsyncRelayCommand MoveCommand { get; }
    public IAsyncRelayCommand ChangeFolderCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    public partial string Folder { get; private set; } = "";
    public string FolderText => L.LtrPath(Folder);   // a path reads left to right in any language
    [ObservableProperty] public partial string FreeText { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; private set; }

    /// <summary>The backup folder exists (read in the background: a network folder can take long to answer).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    public partial bool FolderExists { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEntries), nameof(IsEmpty), nameof(HasUndoable))]
    public partial int Version { get; private set; }

    public bool IsLoaded { get; private set; }

    /// <summary>The list was rebuilt under the keyboard (after an undo): the view moves focus to "Back up now".</summary>
    public event EventHandler? FocusRequested;

    /// <summary>Completes when the folder's free space and existence are read (in the background).</summary>
    public Task FolderTask { get; private set; } = Task.CompletedTask;
    public bool HasEntries => Entries.Count > 0;
    /// <summary>Said only once a load has found nothing (not before the first load, not while loading).</summary>
    public bool IsEmpty => IsLoaded && Entries.Count == 0 && !IsLoading;
    public bool HasUndoable => Undoable.Count > 0;

    /// <summary>The "passwordByDefault" setting (on when unknown).</summary>
    public bool PasswordByDefault => Backend()?.PasswordByDefault ?? true;

    /// <summary>The backend for the latest discovery (null until the profiles are found).</summary>
    public IBackupBackend? Backend() => _backend();

    private DateTime Now() => Owner.Services?.UtcNow() ?? DateTime.UtcNow;

    private static JobPanelViewModel NoPanel() => new(() => { }, post: _ => { });

    /// <summary>Reads the backup folder, the automatic backups and the restores that can be undone.</summary>
    public async Task LoadAsync()
    {
        var b = Backend();
        if (b == null) return;
        IsLoading = true;
        try
        {
            Folder = b.BackupFolder;
            FolderTask = RefreshFolderAsync(b, Folder);
            var entries = await b.ListAsync();
            var undoable = await b.UndoableAsync();
            var now = Now();
            Entries.Clear();
            foreach (var e in entries)
                Entries.Add(new BackupEntryViewModel(e, e.Automatic ? b.RestoreOf(e, undoable) : null, now, this,
                    e.Automatic && e.ProfileLabel != null ? ProfileName(e.ProfileLabel) : null));
            OnPropertyChanged(nameof(HasEntries));
            Undoable.Clear();
            foreach (var f in undoable)
                Undoable.Add(new UndoableRestoreViewModel(f, ProfileName(f.ProfileId), now, UndoAsync, () => Owner.CanWrite));
            IsLoaded = true;
        }
        finally
        {
            IsLoading = false;
            Version++;
        }
    }

    // The drive is read in the background: a sleeping network drive can take long to answer.
    private async Task RefreshFolderAsync(IBackupBackend b, string folder)
    {
        var drives = b.Drives;
        try
        {
            var (exists, fact) = await Task.Run(() => (b.FolderExists(folder), drives.For(folder)));
            if (folder != Folder) return;
            FolderExists = exists;
            // Unknown: a network share (-1), or a drive that could not be read (0 with no format).
            FreeText = fact.FreeBytes < 0 || (fact.FreeBytes == 0 && fact.Format.Length == 0)
                ? L.F("Free space on {0}: unknown", L.Ltr(fact.Root))
                : L.F("{0} free on {1}", L.Ltr(Fmt.Size(fact.FreeBytes)), L.Ltr(fact.Root));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FolderExists = false;
            FreeText = "";
        }
    }

    private string ProfileName(string id) =>
        Owner.Profiles.Cards.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;

    // ------------------------------------------------------------------ list actions

    public void Restore(BackupEntryViewModel e) => _ = Owner.OpenRestoreWizardAsync(e.Entry.Path);

    public void ShowInFolder(BackupEntryViewModel e) => ShowInBackground(e.Entry.Path);

    // Opening Explorer first asks the drive whether the path is there: never on the UI thread.
    private void ShowInBackground(string path)
    {
        var b = Backend();
        if (b != null) _ = Task.Run(() => b.ShowInFolder(path));
    }

    /// <summary>Re-reads every file of a backup (asks for the password of a protected one, with its hint).</summary>
    public async Task CheckAsync(BackupEntryViewModel e)
    {
        var b = Backend();
        if (b == null) return;
        string? password = null;
        if (e.Entry.Encrypted)
        {
            if (Owner.Dialogs == null) return;
            var message = L.F("Enter the password of {0}.", e.Name);
            var path = e.Entry.Path;
            if (await Task.Run(() => b.HintOf(path)) is { } hint) message += " " + L.F("Hint: {0}", hint);   // the file may be on a slow drive
            var ask = PromptViewModel.AskPassword(L.T("Check backup"), message);
            if (!await Owner.Dialogs.ShowPromptAsync(ask)) return;
            password = ask.Text;
            ask.Text = "";
        }
        e.StatusText = L.T("Checking…");
        var r = await Owner.RunJobAsync(L.F("Checking {0}", e.Name), sink => b.CheckAsync(e.Entry.Path, password, sink), b.Cancel);
        if (r.Outcome == JobOutcome.Done && r.Value is VerifyResult v)
        {
            e.SetStatus(v.Ok ? BackupCatalog.Checked : BackupCatalog.Damaged);
            Owner.AddLog(v.Ok ? L.F("Checked {0}: every file is as it was written.", e.Name)
                : L.F("{0} is damaged: {1}", e.Name, string.Join(", ", v.Damaged.Take(5))));
        }
        else
        {
            // A read failure (the drive or the network) says "cannot be read now"; anything else keeps what was known.
            e.SetStatus(r.Value as string ?? e.Status);
            Owner.AddLog(r.Outcome == JobOutcome.Cancelled ? r.Message ?? L.T("The check was stopped.") : r.Message ?? L.T("The check could not be done."));
        }
    }

    /// <summary>Undoes a finished restore after a confirmation that names the files changed since.</summary>
    public async Task UndoAsync(FinishedRestore f)
    {
        var b = Backend();
        if (b == null) return;
        if (!Owner.CanWrite)
        {
            Owner.AddLog(MainViewModel.WritesOffText);
            return;
        }
        var name = ProfileName(f.ProfileId);
        if (Owner.Dialogs != null)
        {
            var message = L.F("The restore into {0} is undone: what it brought goes to the quarantine (kept 7 days) and what it replaced comes back.", name);
            if (f.ArchiveName != null) message = f.ArchiveName + " · " + f.SourceLabel + "\n" + message;
            if (f.ChangedSince.Count > 0)
                message += " " + L.P(f.ChangedSince.Count, "{0} file changed since the restore goes to the quarantine too.", "{0} files changed since the restore go to the quarantine too.");
            if (!await Owner.Dialogs.ShowPromptAsync(PromptViewModel.Confirm(L.T("Undo restore"), message, L.T("Undo"))))
                return;
        }
        string? error = null;
        var r = await Owner.RunJobAsync(L.F("Undoing the restore into {0}", name), async sink =>
        {
            sink.Report(new JobProgress(L.T("Undoing"), 0, 0, null));
            error = await b.UndoAsync(f);
            return new JobResult(error == null ? JobOutcome.Done : JobOutcome.Failed, error);
        }, b.Cancel);
        if (r.Outcome != JobOutcome.Done) error ??= r.Message ?? L.T("The undo was not started.");
        Owner.AddLog(error ?? L.F("Undid the restore into {0}.", name));
        await LoadAsync();
        FocusRequested?.Invoke(this, EventArgs.Empty);
        if (error == null) await Owner.Profiles.LoadAsync();
    }

    private async Task ChangeFolderAsync()
    {
        var b = Backend();
        if (b == null || Owner.Dialogs == null) return;
        var folder = await Owner.Dialogs.PickFolderAsync(L.T("Choose the backup folder"));
        if (folder == null) return;
        b.SaveFolder(folder);
        await LoadAsync();
    }

    // ------------------------------------------------------------------ backups from other places

    /// <summary>The card's Back up and a session's Back up: a confirm dialog (with the password fields when
    /// "passwordByDefault" is on), then the "Sessions and settings" backup into the backup folder.</summary>
    /// <param name="needsAppData">The backup is of something kept in the app data (a Code-tab or Cowork session): an open
    /// profile is refused instead of having its app data left out.</param>
    public async Task<BackupOutcome> QuickBackUpAsync(IReadOnlyList<string> profileIds, IReadOnlyList<string>? sessionIds, string what,
        bool needsAppData = false)
    {
        var b = Backend();
        if (!Owner.CanWrite)
        {
            Owner.AddLog(MainViewModel.WritesOffText);
            return BackupOutcome.Cancelled;
        }
        if (b == null || Owner.Dialogs == null) return BackupOutcome.Cancelled;
        var fields = b.PasswordByDefault ? new PasswordFieldsViewModel() : null;
        var prompt = PromptViewModel.ConfirmBackup(L.T("Back up"), L.F("Back up {0} into {1}?", what, L.Ltr(b.BackupFolder)), L.T("Back up"), fields);
        try
        {
            if (!await Owner.Dialogs.ShowPromptAsync(prompt)) return BackupOutcome.Cancelled;
            return await BackUpAsync(profileIds, sessionIds, fields?.Value, what, needsAppData: needsAppData);
        }
        finally
        {
            fields?.Clear();
        }
    }

    /// <summary>Writes a "Sessions and settings" backup into the backup folder, as a job shown in the window's task bar.
    /// An open profile's app data is left out (SPEC R4) unless <paramref name="needsAppData"/> or
    /// <paramref name="complete"/> asks for it, which refuses instead. With <paramref name="complete"/> (the backup made
    /// before a delete) a backup with unreadable files, or whose app data was left out meanwhile, is an error.</summary>
    public async Task<BackupOutcome> BackUpAsync(IReadOnlyList<string> profileIds, IReadOnlyList<string>? sessionIds, string? password, string what,
        bool complete = false, bool needsAppData = false)
    {
        var b = Backend();
        if (b == null) return BackupOutcome.Failed(L.T("The profiles have not been found yet. Try again in a moment."));
        using var preparing = Owner.Preparing();   // the window waits for this backup (closing, a language switch)
        var running = await b.RunningAsync(profileIds);
        if (running.Count > 0 && (complete || needsAppData))
        {
            // A profile whose state could not be read is not told to close (it may well be closed).
            var open = running.Where(p => !p.StateUnknown).ToList();
            var names = string.Join(", ", (open.Count > 0 ? open : running).Select(p => p.Name));
            var refused = open.Count == 0 ? L.F("Could not check whether Claude ({0}) is closed. Try again in a moment.", names)
                : complete ? L.F("Close Claude ({0}) first, so the backup holds all of it.", names)
                : L.F("Close Claude ({0}) first: this session's record is in its app data.", names);
            Owner.AddLog(refused);
            return BackupOutcome.Failed(refused);
        }
        var o = new BackupOptions(profileIds, BackupPreset.SessionsAndSettings, sessionIds, b.BackupFolder, password, null,
            IncludeFileHistory: false, IncludeCoworkFiles: false, SkipDesktopFor: running.Count > 0 ? running.Select(p => p.Id).ToList() : null);
        Owner.AddLog(L.F("Backing up {0}…", what));
        var r = await Owner.RunJobAsync(L.F("Backing up {0}", what), sink => b.WriteAsync(o, sink), b.Cancel);
        if (r.Outcome != JobOutcome.Done || r.Value is not BackupResult result)
        {
            var error = r.Outcome == JobOutcome.Cancelled ? r.Message ?? L.T("The backup was stopped. Nothing was kept.") : r.Message ?? L.T("The backup could not be made.");
            Owner.AddLog(error);
            return BackupOutcome.Failed(error);
        }
        foreach (var w in result.Warnings) Owner.AddLog(w);
        foreach (var s in result.Skipped) Owner.AddLog(L.F("Skipped {0}", s));
        Owner.AddLog(L.F("Backed up {0}: {1}", what, L.LtrPath(result.ArchivePath)));
        await Owner.Profiles.LoadAsync();
        if (IsLoaded) await LoadAsync();
        // A session backup holds only that session's files: one that could not be read means the session is not all there.
        if (sessionIds != null && result.Skipped.Count > 0)
        {
            var unread = L.T("Some of this session's files could not be read, so they are not in the backup. Try again in a moment.");
            Owner.AddLog(unread);
            return new BackupOutcome(false, unread, result.ArchivePath);
        }
        if (needsAppData && result.DesktopDropped)
        {
            var dropped = L.T("Claude was opened during the backup, so this session's record is not in it. Close Claude and back up again.");
            Owner.AddLog(dropped);
            return new BackupOutcome(false, dropped, result.ArchivePath);
        }
        if (complete && (result.DesktopDropped || result.Skipped.Count > 0))
        {
            var incomplete = L.T("The backup made first is not complete: some files could not be read, or Claude was opened meanwhile. Nothing was deleted; the backup was kept.");
            Owner.AddLog(incomplete);
            return new BackupOutcome(false, incomplete, result.ArchivePath);
        }
        return new BackupOutcome(true, null, result.ArchivePath);
    }
}
