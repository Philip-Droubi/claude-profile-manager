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
using Cpm.Core.Restore;

namespace Cpm.App.ViewModels;

/// <summary>Why a backup did not open.</summary>
public enum OpenProblem { None, NeedsPassword, WrongPassword, Damaged, Newer, Unreadable }

/// <param name="Detail">For Damaged: where (the file, or the damaged entry); for Unreadable: the system's message.</param>
/// <param name="Reason">For Damaged: what the reader found, said after it.</param>
public sealed record OpenResult(Manifest? Manifest, OpenProblem Problem, string? Detail, string? Reason = null);

/// <summary>A profile on this PC a backup's profile can go into.</summary>
public sealed record RestoreProfileTarget(string Id, string Name, bool IsMain);

/// <summary>Everything the wizard has chosen so far: the backend turns it into a RestoreRequest.</summary>
public sealed class RestoreDraft
{
    public required string ArchivePath { get; init; }
    public string? Password { get; init; }
    public required Manifest Manifest { get; init; }

    /// <summary>Backup profile id → where it goes (only the profiles being restored).</summary>
    public required IReadOnlyDictionary<string, RestoreChoice> Choices { get; init; }

    /// <summary>A project's folder on the old PC → the folder chosen on this one.</summary>
    public required IReadOnlyDictionary<string, string> FolderChoices { get; init; }

    /// <summary>The settings that run programs the user ticked to keep.</summary>
    public required IReadOnlyList<string> Allowed { get; init; }
    public RetentionFix Retention { get; init; }
    public ConflictPolicy Conflicts { get; init; }
}

/// <summary>What the restore wizard needs from the rest of the app. The app's own is RestoreBackend; tests and demo
/// mode use stand-ins.</summary>
public interface IRestoreBackend : ISignInBackend
{
    IReadOnlyList<RestoreProfileTarget> Profiles { get; }
    Task<IReadOnlyList<BackupEntry>> ListAsync();
    bool IsEncrypted(string path);
    string? HintOf(string path);
    Task<OpenResult> OpenAsync(string path, string? password);

    /// <summary>Where a project folder of the backup is on this PC (the folder choices, the home and the profiles' roots).</summary>
    string MapFolder(RestoreDraft d, string cwd);
    bool FolderExists(string path);
    Task<RestorePreview> PreviewAsync(RestoreDraft d);
    Task<JobResult> ApplyAsync(RestoreDraft d, IProgressSink sink);
    void Cancel();

    /// <summary>After a restore as a new profile: its icon, and the shortcuts when asked. An error text, or null.</summary>
    Task<string?> FinishNewProfileAsync(string id, bool shortcuts);
}

/// <summary>A backup in the first step's list.</summary>
public sealed record RestoreFileViewModel(string Path, string Name, string Details);

/// <summary>One profile of the backup, with where it goes.</summary>
public sealed partial class RestoreTargetRowViewModel : ObservableObject
{
    private readonly Func<string, string, bool> _taken;

    public RestoreTargetRowViewModel(ManifestProfile source, IReadOnlyList<RestoreProfileTarget> existing, Func<string, string, bool> taken)
    {
        Source = source;
        _taken = taken;
        Existing = existing;
        Replaceable = existing.Where(p => !p.IsMain).ToList();
        AccountText = source.Account?.Email is { Length: > 0 } email ? L.F("Signed in as {0}", email) : "";
        IncludeName = L.F("Restore {0}", source.DisplayName);
        NewNameLabel = L.F("Name of the new profile for {0}", source.DisplayName);
        ExistingLabel = L.F("Profile to restore {0} into", source.DisplayName);
        SelectedExisting = existing.FirstOrDefault(p => !p.IsMain) ?? existing.FirstOrDefault();
        NewName = FreeName(DefaultName(source.DisplayName));
    }

    // "<name> restored", kept to what a profile name may hold (letters, digits, spaces, - and _; at most 40).
    private static string DefaultName(string backupName)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in backupName)
            sb.Append(char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : ' ');
        var clean = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimStart('-', '_', ' ');
        // Not L.F: in a right-to-left language it isolates the name with direction marks, which a profile name may not hold.
        var pattern = L.T("{0} restored");
        var room = 40 - (pattern.Length - 3);
        if (clean.Length > room) clean = clean[..Math.Max(0, room)].TrimEnd();
        return clean.Length == 0 ? L.T("Restored profile") : pattern.Replace("{0}", clean, StringComparison.Ordinal);
    }

    public ManifestProfile Source { get; }
    public string BackupName => Source.DisplayName;
    public string AccountText { get; }
    public bool HasAccount => AccountText.Length > 0;
    public string IncludeName { get; }
    public string NewNameLabel { get; }
    public string ExistingLabel { get; }
    public IReadOnlyList<RestoreProfileTarget> Existing { get; }
    public IReadOnlyList<RestoreProfileTarget> Replaceable { get; }
    public bool CanAddTo => Existing.Count > 0;
    public bool CanReplace => Replaceable.Count > 0;

    /// <summary>Raised when the choice changes (the wizard checks Next).</summary>
    public event EventHandler? Changed;

    [ObservableProperty] public partial bool IsIncluded { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExisting))]
    public partial bool IsNew { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExisting), nameof(ExistingChoices))]
    public partial bool IsAddTo { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExisting), nameof(ExistingChoices))]
    public partial bool IsReplace { get; set; }

    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial string NewId { get; private set; } = "";
    [ObservableProperty] public partial string? NameError { get; private set; }
    [ObservableProperty] public partial bool MakeShortcuts { get; set; } = true;
    [ObservableProperty] public partial RestoreProfileTarget? SelectedExisting { get; set; }

    public bool ShowExisting => IsAddTo || IsReplace;
    public IReadOnlyList<RestoreProfileTarget> ExistingChoices => IsReplace ? Replaceable : Existing;

    public bool IsValid => !IsIncluded || (IsNew ? NameError == null && NewId.Length > 0 : SelectedExisting != null
        && (!IsReplace || !SelectedExisting.IsMain));

    /// <summary>The profile on this PC it goes into: its id and name.</summary>
    public (string Id, string Name) TargetProfile => IsNew ? (NewId, NewName.Trim()) : (SelectedExisting?.Id ?? "", SelectedExisting?.Name ?? "");

    public RestoreChoice? Choice() => !IsIncluded || !IsValid ? null
        : IsNew ? new RestoreChoice(RestoreTarget.NewProfile, NewId, NewName.Trim())
        : new RestoreChoice(IsReplace ? RestoreTarget.Replace : RestoreTarget.AddTo, SelectedExisting!.Id, null);

    private string FreeName(string name)
    {
        var candidate = name;
        for (var i = 2; _taken(candidate, SlugRules.ToSlug(candidate)) && i < 100; i++)
            candidate = name + " " + i.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    partial void OnNewNameChanged(string value)
    {
        NewId = SlugRules.ToSlug((value ?? "").Trim());
        Revalidate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Checks the new name again: another row's name or tick may have changed.</summary>
    public void Revalidate()
    {
        var name = (NewName ?? "").Trim();
        NameError = name.Length == 0 ? L.T("Type a name for the new profile.")
            : SlugRules.ValidateName(name) ?? (_taken(name, NewId) ? L.T("A profile with this name already exists.") : null);
    }

    partial void OnIsIncludedChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnIsNewChanged(bool value)
    {
        if (value) { IsAddTo = false; IsReplace = false; }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsAddToChanged(bool value)
    {
        if (value) { IsNew = false; IsReplace = false; }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsReplaceChanged(bool value)
    {
        if (value) { IsNew = false; IsAddTo = false; }
        if (value && SelectedExisting is { IsMain: true }) SelectedExisting = Replaceable.FirstOrDefault();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedExistingChanged(RestoreProfileTarget? value) => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>A project folder of the backup: where it was, where it is on this PC, and whether it is there.</summary>
public sealed partial class RestoreFolderRowViewModel : ObservableObject
{
    private readonly Func<RestoreFolderRowViewModel, Task> _choose;

    public RestoreFolderRowViewModel(string original, Func<RestoreFolderRowViewModel, Task> choose)
    {
        Original = original;
        _choose = choose;
        ChooseCommand = new AsyncRelayCommand(ChooseAsync);
        ChooseName = L.F("Choose the folder for {0}", original);
    }

    public string Original { get; }
    public string OriginalText => L.LtrPath(Original);
    public string ChooseName { get; }
    public IAsyncRelayCommand ChooseCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnThisPcText))]
    public partial string OnThisPc { get; set; } = "";
    public string OnThisPcText => L.LtrPath(OnThisPc);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool Found { get; set; }
    public string StatusText => Found ? L.T("Found") : L.T("Not found");

    public Task ChooseAsync() => _choose(this);
}

/// <summary>A setting from a foreign backup that runs a program: kept only when ticked.</summary>
public sealed partial class RunningSettingRowViewModel : ObservableObject
{
    /// <param name="profileName">The backup profile it belongs to, when the backup holds more than one.</param>
    public RunningSettingRowViewModel(RunningSetting s, string? profileName = null)
    {
        Setting = s;
        Title = profileName != null ? L.F("{0}: {1}", profileName, L.T(s.Kind)) : L.T(s.Kind);
        CommandText = L.Ltr(s.Command);   // a command reads left to right, also in Arabic
        Name = L.F("Keep {0}: {1}", Title, s.Command);
    }

    public RunningSetting Setting { get; }
    public string Title { get; }
    public string CommandText { get; }
    public string Name { get; }
    [ObservableProperty] public partial bool IsChecked { get; set; }
}

/// <summary>A restored profile on the Done step: what to do, and the sign-in step for it.</summary>
public sealed record RestoredProfileViewModel(string Text, SignInStepViewModel SignIn);

/// <summary>
/// The restore wizard (SPEC §7): file → password → what's inside → restore as → folders on this PC → settings that
/// run programs → sessions that already exist → review → progress → done. The password, settings and conflicts steps
/// show only when they apply. Nothing changes before the progress step; Cancel there puts everything back.
/// </summary>
public sealed partial class RestoreWizardViewModel : ObservableObject
{
    public const int Pick = 0, Password = 1, Inside = 2, RestoreAs = 3, Folders = 4, Settings = 5, Conflicts = 6, Review = 7, Progress = 8, Done = 9;

    private readonly IRestoreBackend _b;
    private readonly Dictionary<string, string> _folderChoices = new(StringComparer.OrdinalIgnoreCase);
    private Manifest? _manifest;
    private RestorePreview? _preview;
    private string? _password;
    private bool _closeWhenStopped;

    public RestoreWizardViewModel(IRestoreBackend backend, string? archivePath = null)
    {
        _b = backend;
        Job = new JobPanelViewModel(backend.Cancel) { CancelName = L.T("Cancel the restore") };
        NextCommand = new AsyncRelayCommand(NextAsync, CanNext);
        BackCommand = new RelayCommand(Back, () => ShowBack && !IsBusy);
        ChooseFileCommand = new AsyncRelayCommand(ChooseFileAsync, () => !IsBusy);
        ArchivePath = archivePath;
        Ready = LoadAsync(archivePath);
    }

    public ObservableCollection<RestoreFileViewModel> Files { get; } = new();
    public ObservableCollection<string> InsideRows { get; } = new();
    public ObservableCollection<RestoreTargetRowViewModel> Targets { get; } = new();
    public ObservableCollection<RestoreFolderRowViewModel> FolderRows { get; } = new();
    public ObservableCollection<RunningSettingRowViewModel> RunningSettings { get; } = new();
    public ObservableCollection<string> ConflictFiles { get; } = new();
    public ObservableCollection<string> ReviewRows { get; } = new();
    public ObservableCollection<string> Blockers { get; } = new();
    public ObservableCollection<RestoredProfileViewModel> DoneProfiles { get; } = new();
    public ObservableCollection<string> DoneWarnings { get; } = new();

    public JobPanelViewModel Job { get; }
    public IAsyncRelayCommand NextCommand { get; }
    public IRelayCommand BackCommand { get; }
    public IAsyncRelayCommand ChooseFileCommand { get; }

    /// <summary>Completes when the list of backups is read.</summary>
    public Task Ready { get; }

    /// <summary>The system's open-file and folder pickers (set by the owner): the chosen path, or null.</summary>
    public Func<string, Task<string?>>? PickFile { get; set; }
    public Func<string, Task<string?>>? PickFolder { get; set; }

    /// <summary>True once a restore finished (the lists are refreshed then).</summary>
    public bool Restored { get; private set; }

    /// <summary>Raised when the wizard should close.</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPickStep), nameof(IsPasswordStep), nameof(IsInsideStep), nameof(IsRestoreAsStep), nameof(IsFoldersStep),
        nameof(IsSettingsStep), nameof(IsConflictsStep), nameof(IsReviewStep), nameof(IsProgressStep), nameof(IsDoneStep),
        nameof(StepTitle), nameof(NextText), nameof(ShowNext), nameof(ShowBack), nameof(ShowCancel))]
    public partial int Step { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchivePathText), nameof(HasArchivePath))]
    public partial string? ArchivePath { get; set; }

    [ObservableProperty] public partial RestoreFileViewModel? SelectedFile { get; set; }
    [ObservableProperty] public partial string PasswordText { get; set; } = "";
    [ObservableProperty] public partial string? HintText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    [ObservableProperty] public partial string SourceText { get; private set; } = "";
    [ObservableProperty] public partial bool KeepBoth { get; set; } = true;
    [ObservableProperty] public partial bool KeepThisPc { get; set; }
    [ObservableProperty] public partial bool UseBackup { get; set; }
    [ObservableProperty] public partial bool ShowRetention { get; private set; }
    [ObservableProperty] public partial string RetentionText { get; private set; } = "";
    [ObservableProperty] public partial bool KeepLonger { get; set; } = true;
    [ObservableProperty] public partial bool MarkAsNew { get; set; }
    [ObservableProperty] public partial bool LeaveAsIs { get; set; }
    [ObservableProperty] public partial string DoneText { get; private set; } = "";
    [ObservableProperty] public partial bool IsLoadingFiles { get; private set; }

    public string ArchivePathText => ArchivePath == null ? "" : L.LtrPath(ArchivePath);
    public bool HasArchivePath => !string.IsNullOrEmpty(ArchivePath);
    public bool HasError => Error != null;

    /// <summary>A step is working (opening, checking, previewing, restoring): Back and the file choice wait.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand), nameof(ChooseFileCommand))]
    public partial bool IsBusy { get; private set; }
    public bool HasHint => !string.IsNullOrEmpty(HintText);
    public bool HasFiles => Files.Count > 0;
    public bool HasBlockers => Blockers.Count > 0;
    public bool HasDoneWarnings => DoneWarnings.Count > 0;
    public bool HasMoreConflicts => (_preview?.Conflicts.Count ?? 0) > ConflictFiles.Count;
    public string MoreConflictsText => L.F("And {0} more.", (_preview?.Conflicts.Count ?? 0) - ConflictFiles.Count);
    public string ConflictsText => L.F("{0} sessions or files exist on this PC and in the backup, with different content.", _preview?.Conflicts.Count ?? 0);

    public bool IsPickStep => Step == Pick;
    public bool IsPasswordStep => Step == Password;
    public bool IsInsideStep => Step == Inside;
    public bool IsRestoreAsStep => Step == RestoreAs;
    public bool IsFoldersStep => Step == Folders;
    public bool IsSettingsStep => Step == Settings;
    public bool IsConflictsStep => Step == Conflicts;
    public bool IsReviewStep => Step == Review;
    public bool IsProgressStep => Step == Progress;
    public bool IsDoneStep => Step == Done;
    public bool ShowNext => Step != Progress;
    public bool ShowBack => Step is > Pick and < Progress;

    /// <summary>Once the restore runs, Cancel is in the task panel (it undoes); on Done there is only Done.</summary>
    public bool ShowCancel => Step < Progress;

    public string StepTitle => Step switch
    {
        Pick => L.T("Choose a backup"),
        Password => L.T("Password"),
        Inside => L.T("What's inside"),
        RestoreAs => L.T("Restore as"),
        Folders => L.T("Folders on this PC"),
        Settings => L.T("Settings that run programs"),
        Conflicts => L.T("Sessions that already exist"),
        Review => L.T("Review"),
        Progress => L.T("Restoring"),
        _ => L.T("Done"),
    };

    public string NextText => Step switch
    {
        Review => Blockers.Count > 0 ? L.T("Check again") : L.T("Restore"),
        Done => L.T("Done"),
        _ => L.T("Next"),
    };

    partial void OnStepChanged(int value)
    {
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
    }

    partial void OnArchivePathChanged(string? value)
    {
        _manifest = null;
        _password = null;
        PasswordText = "";   // a password typed for another backup is not carried over
        Error = null;
        NextCommand?.NotifyCanExecuteChanged();
    }

    partial void OnSelectedFileChanged(RestoreFileViewModel? value)
    {
        if (value != null) ArchivePath = value.Path;
    }

    partial void OnKeepBothChanged(bool value) { if (value) { KeepThisPc = false; UseBackup = false; } }
    partial void OnKeepThisPcChanged(bool value) { if (value) { KeepBoth = false; UseBackup = false; } }
    partial void OnUseBackupChanged(bool value) { if (value) { KeepBoth = false; KeepThisPc = false; } }
    partial void OnKeepLongerChanged(bool value) { if (value) { MarkAsNew = false; LeaveAsIs = false; } }
    partial void OnMarkAsNewChanged(bool value) { if (value) { KeepLonger = false; LeaveAsIs = false; } }
    partial void OnLeaveAsIsChanged(bool value) { if (value) { KeepLonger = false; MarkAsNew = false; } }

    private async Task LoadAsync(string? path)
    {
        IsLoadingFiles = true;
        try
        {
            foreach (var e in await _b.ListAsync())
            {
                if (e.Automatic || e.Status is BackupCatalog.Damaged or BackupCatalog.Newer or BackupCatalog.Unreadable) continue;
                var date = e.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                var details = string.Join(" · ", new[] { e.ProfileLabel, date, Size(e.Bytes), e.Encrypted ? L.T("Password") : null }.OfType<string>());
                Files.Add(new RestoreFileViewModel(e.Path, Path.GetFileName(e.Path), details));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            IsLoadingFiles = false;
        }
        OnPropertyChanged(nameof(HasFiles));
        if (path != null) SelectedFile = Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        if (path != null) ArchivePath = path;
    }

    private static string Size(long bytes) => bytes >= 1L << 30 ? L.F("{0} GB", (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture))
        : L.F("{0} MB", Math.Max(1, bytes >> 20));

    private async Task ChooseFileAsync()
    {
        if (PickFile == null) return;
        var path = await PickFile(L.T("Choose a backup"));
        if (path == null) return;
        SelectedFile = Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        ArchivePath = path;
    }

    private bool CanNext() => !IsBusy && Step switch
    {
        Pick => HasArchivePath,
        Password => PasswordText.Length > 0,
        RestoreAs => Targets.Any(t => t.IsIncluded) && Targets.All(t => t.IsValid),
        Folders => FolderRows.All(f => f.Found),
        Progress => false,
        _ => true,
    };

    partial void OnPasswordTextChanged(string value) => NextCommand?.NotifyCanExecuteChanged();

    public async Task NextAsync()
    {
        if (!CanNext()) return;
        IsBusy = true;
        try
        {
            switch (Step)
            {
                case Pick: await FromPickAsync(); break;
                case Password: await OpenAsync(PasswordText); break;
                case Inside: Step = RestoreAs; break;
                case RestoreAs: await ToFoldersAsync(); break;
                case Folders: await PreviewAsync(); break;
                case Settings: Step = _preview!.Conflicts.Count > 0 ? Conflicts : Review; break;
                case Conflicts: Step = Review; break;
                case Review when Blockers.Count > 0: await PreviewAsync(); break;   // "Check again"
                case Review: await RestoreAsync(); break;
                case Done: Close(); break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Back()
    {
        Error = null;
        Step = Step switch
        {
            Password => Pick,
            Inside => _password != null ? Password : Pick,
            Review when _preview?.Conflicts.Count > 0 => Conflicts,
            Review or Conflicts when _preview is { Foreign: true, RunningSettings.Count: > 0 } => Settings,
            Review or Conflicts or Settings => Folders,
            _ => Math.Max(Pick, Step - 1),
        };
    }

    private async Task FromPickAsync()
    {
        var path = ArchivePath!;
        Error = null;
        bool encrypted;
        try { encrypted = await Task.Run(() => _b.IsEncrypted(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = L.F("The backup cannot be read: {0}", e.Message);
            return;
        }
        if (encrypted)
        {
            HintText = await Task.Run(() => _b.HintOf(path));
            OnPropertyChanged(nameof(HasHint));
            Step = Password;
            return;
        }
        _password = null;
        await OpenAsync(null);
    }

    private async Task OpenAsync(string? password)
    {
        Error = null;
        var r = await _b.OpenAsync(ArchivePath!, password);
        switch (r.Problem)
        {
            case OpenProblem.None when r.Manifest != null:
                _password = password;
                Opened(r.Manifest);
                Step = Inside;
                return;
            case OpenProblem.WrongPassword:
                Error = L.T("This password doesn't open the backup.");
                return;
            case OpenProblem.NeedsPassword:
                Step = Password;
                return;
            case OpenProblem.Damaged:
                Error = L.F("The backup is damaged at {0}.", r.Detail ?? Path.GetFileName(ArchivePath!)) + (r.Reason is { Length: > 0 } why ? " " + why : "");
                break;
            case OpenProblem.Newer:
                Error = L.T("This backup was made by a newer version of the app. Update the app to open this backup.");
                break;
            default:
                Error = L.F("The backup cannot be read: {0}", r.Detail ?? "");
                break;
        }
        Step = Pick;   // another file is chosen there
    }

    private void Opened(Manifest m)
    {
        _manifest = m;
        _preview = null;
        _folderChoices.Clear();
        var made = m.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        SourceText = L.F("Made on {0} on {1}.", m.Source?.Machine ?? "?", made);
        InsideRows.Clear();
        foreach (var p in m.Profiles)
        {
            var sessions = m.Sessions.Count(s => Same(s.Profile, p.Id));
            var projects = m.Projects.Count(x => Same(x.Profile, p.Id));
            InsideRows.Add(L.F("{0}: {1} sessions in {2} projects", p.DisplayName, sessions, projects));
        }
        Targets.Clear();
        foreach (var p in m.Profiles)
        {
            var row = new RestoreTargetRowViewModel(p, _b.Profiles, (name, id) => Taken(name, id, p.Id));
            row.Changed += (_, _) =>
            {
                foreach (var t in Targets) t.Revalidate();   // a clash between two rows comes and goes with either of them
                NextCommand.NotifyCanExecuteChanged();
            };
            Targets.Add(row);
        }
    }

    // A name or id another profile on this PC has, or another row of this restore is giving a new profile.
    private bool Taken(string name, string id, string rowSource) =>
        _b.Profiles.Any(p => Same(p.Id, id) || Same(p.Name, name))
        || Targets.Any(t => !Same(t.Source.Id, rowSource) && t.IsIncluded && t.IsNew && (Same(t.NewId, id) || Same(t.NewName.Trim(), name)));

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The choices so far.</summary>
    public RestoreDraft Draft() => new()
    {
        ArchivePath = ArchivePath ?? "",
        Password = _password,
        Manifest = _manifest ?? new Manifest(),
        Choices = Targets.Select(t => (t.Source.Id, Choice: t.Choice())).Where(x => x.Choice != null)
            .ToDictionary(x => x.Item1, x => x.Choice!, StringComparer.OrdinalIgnoreCase),
        FolderChoices = new Dictionary<string, string>(_folderChoices, StringComparer.OrdinalIgnoreCase),
        Allowed = RunningSettings.Where(s => s.IsChecked).Select(s => s.Setting.Tick).ToList(),
        Retention = !ShowRetention || LeaveAsIs ? RetentionFix.None : MarkAsNew ? RetentionFix.MarkAsNew : RetentionFix.KeepLonger,
        Conflicts = UseBackup ? ConflictPolicy.UseBackup : KeepThisPc ? ConflictPolicy.KeepThisPc : ConflictPolicy.KeepBoth,
    };

    private async Task ToFoldersAsync()
    {
        var m = _manifest!;
        var included = Targets.Where(t => t.IsIncluded).Select(t => t.Source.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cwds = m.Projects.Where(p => included.Contains(p.Profile)).Select(p => p.Cwd)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        FolderRows.Clear();
        foreach (var cwd in cwds) FolderRows.Add(new RestoreFolderRowViewModel(cwd, ChooseFolderAsync));
        await RefreshFoldersAsync();
        Step = Folders;
    }

    private async Task RefreshFoldersAsync()
    {
        var d = Draft();
        foreach (var row in FolderRows)
        {
            row.OnThisPc = _b.MapFolder(d, row.Original);
            var path = row.OnThisPc;
            row.Found = await Task.Run(() => _b.FolderExists(path));
        }
        NextCommand.NotifyCanExecuteChanged();
    }

    private async Task ChooseFolderAsync(RestoreFolderRowViewModel row)
    {
        if (PickFolder == null) return;
        var chosen = await PickFolder(L.F("Where is {0} on this PC?", row.Original));
        if (string.IsNullOrWhiteSpace(chosen)) return;
        _folderChoices[row.Original] = chosen;
        await RefreshFoldersAsync();
        if (!SamePath(row.OnThisPc, chosen))
        {
            // The paths in the sessions cannot be changed to this folder (a network share, for example).
            _folderChoices.Remove(row.Original);
            await RefreshFoldersAsync();
            Error = L.F("{0} cannot be used as a project folder. Choose a folder on a drive of this PC.", L.LtrPath(chosen));
            return;
        }
        Error = null;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private async Task PreviewAsync()
    {
        var again = Step == Review;
        var first = _preview == null;
        Error = null;
        RestorePreview p;
        try { p = await _b.PreviewAsync(Draft()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or DamagedArchiveException or WrongPasswordException)
        {
            Error = e.Message;
            return;
        }
        _preview = p;
        // A tick names the exact value, so a tick kept from the last preview never keeps anything else; new items start unticked.
        var ticked = RunningSettings.Where(s => s.IsChecked).Select(s => s.Setting.Tick).ToHashSet(StringComparer.Ordinal);
        RunningSettings.Clear();
        if (p.Foreign)
            foreach (var s in p.RunningSettings)
                RunningSettings.Add(new RunningSettingRowViewModel(s, ProfileOf(s.Tick)) { IsChecked = ticked.Contains(s.Tick) });
        ConflictFiles.Clear();
        foreach (var c in p.Conflicts.Take(20)) ConflictFiles.Add(L.LtrPath(c));
        OnPropertyChanged(nameof(HasMoreConflicts));
        OnPropertyChanged(nameof(MoreConflictsText));
        OnPropertyChanged(nameof(ConflictsText));
        if (first)
        {
            KeepBoth = true;
            KeepLonger = true;
        }
        ShowRetention = p.OldSessions > 0;
        RetentionText = L.F("{0} sessions are older than Claude keeps sessions, so Claude would delete them soon after the restore.", p.OldSessions);
        FillReview(p);
        Step = again ? Review : RunningSettings.Count > 0 ? Settings : p.Conflicts.Count > 0 ? Conflicts : Review;
    }

    // "<profile id>/<item>": the backup profile's name, when the backup holds more than one.
    private string? ProfileOf(string tick)
    {
        if (_manifest == null || _manifest.Profiles.Count < 2) return null;
        var slash = tick.IndexOf('/', StringComparison.Ordinal);
        return slash <= 0 ? null : _manifest.Profiles.FirstOrDefault(x => Same(x.Id, tick[..slash]))?.DisplayName;
    }

    private void FillReview(RestorePreview p)
    {
        ReviewRows.Clear();
        foreach (var t in Targets.Where(t => t.IsIncluded))
        {
            var (_, name) = t.TargetProfile;
            ReviewRows.Add(t.IsNew ? L.F("{0} → a new profile, {1}", t.BackupName, name)
                : t.IsReplace ? L.F("{0} → replaces {1} (an automatic backup of {1} is kept for 7 days)", t.BackupName, name)
                : L.F("{0} → added to {1}", t.BackupName, name));
        }
        ReviewRows.Add(L.F("Space needed: {0}", Size(p.BytesNeeded)));
        Blockers.Clear();
        foreach (var b in p.Blockers) Blockers.Add(b);
        OnPropertyChanged(nameof(HasBlockers));
        OnPropertyChanged(nameof(NextText));
        NextCommand.NotifyCanExecuteChanged();
    }

    private async Task RestoreAsync()
    {
        Error = null;
        var draft = Draft();
        Step = Progress;
        Job.Start(_preview?.BytesNeeded ?? 0);
        JobResult r;
        try { r = await _b.ApplyAsync(draft, Job); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            r = new JobResult(JobOutcome.Failed, e.Message);
        }
        if (r.Outcome != JobOutcome.Done)
        {
            // All or nothing (SPEC R7): the backend puts back the profiles that were finished. Those it could not put
            // back stay restored: they are said, get their icon and shortcuts, and the lists are found again.
            var kept = r.Value as IReadOnlyList<string> ?? Array.Empty<string>();
            Error = kept.Count == 0 && r.Outcome == JobOutcome.Cancelled ? L.T("The restore was stopped. Everything was put back as it was.")
                : r.Message ?? L.T("The restore could not be done. Everything was put back as it was.");
            if (kept.Count > 0)
            {
                Restored = true;
                foreach (var t in Targets.Where(t => t.IsIncluded && t.IsNew && kept.Contains(t.NewId, StringComparer.OrdinalIgnoreCase)))
                    if (await _b.FinishNewProfileAsync(t.NewId, t.MakeShortcuts) is { } problem) Error += " " + problem;
            }
            if (_closeWhenStopped)
            {
                Forget();
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            Step = Review;
            return;
        }
        Restored = true;
        DoneWarnings.Clear();
        DoneProfiles.Clear();
        foreach (var t in Targets.Where(t => t.IsIncluded))
        {
            var (id, name) = t.TargetProfile;
            if (t.IsNew && await _b.FinishNewProfileAsync(id, t.MakeShortcuts) is { } problem) DoneWarnings.Add(problem);
            var account = t.Source.Account;
            var who = account?.Email ?? account?.AccountId;
            // A new profile shows the sessions only to the backup's account. A profile that was signed in has them put
            // under its own account by the restore, so any account is right there.
            var text = t.IsNew
                ? who != null ? L.F("Open Claude {0} and sign in as {1} to see your sessions.", name, who) : L.F("Open Claude {0} and sign in to see your sessions.", name)
                : who != null ? L.F("Open Claude {0} to see the restored sessions. If it is not signed in yet, sign in as {1}.", name, who)
                    : L.F("Open Claude {0} to see the restored sessions.", name);
            var signIn = t.IsNew ? new SignInStepViewModel(_b, id, name, account?.AccountId, account?.Email) : new SignInStepViewModel(_b, id, name);
            DoneProfiles.Add(new RestoredProfileViewModel(text, signIn));
        }
        // Opening one profile's Claude makes it an open window the next sign-in could go to: the others list it.
        foreach (var d in DoneProfiles)
        {
            var self = d;
            d.SignIn.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SignInStepViewModel.SignInStatus)) return;
                foreach (var o in DoneProfiles.Where(o => !ReferenceEquals(o, self))) _ = o.SignIn.LoadRunningOthersAsync();
            };
        }
        OnPropertyChanged(nameof(HasDoneWarnings));
        DoneText = L.T("The backup was restored.");
        Forget();
        if (_closeWhenStopped)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        IsBusy = false;   // Done can be pressed (and has the focus) at once
        Step = Done;
        foreach (var d in DoneProfiles) await d.SignIn.LoadRunningOthersAsync();
    }

    /// <summary>Snapshot tests: the progress step with a sample report, without starting anything.</summary>
    public void ShowProgressForSnapshot()
    {
        Step = Progress;
        Job.ShowSampleForSnapshot();
    }

    /// <summary>Done or Cancel: forgets the password and closes.</summary>
    public void Close()
    {
        if (Step == Progress) return;
        Forget();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The window is being closed: true when it may close now. While the restore runs it is stopped (and
    /// undone) first and false is returned; CloseRequested follows once it has stopped.</summary>
    public bool RequestClose()
    {
        if (Step == Progress)
        {
            _closeWhenStopped = true;
            Job.CancelCommand.Execute(null);
            return false;
        }
        Forget();
        return true;
    }

    /// <summary>Forgets the password and stops waiting for sign-ins.</summary>
    public void Forget()
    {
        _password = null;
        PasswordText = "";
        foreach (var d in DoneProfiles) d.SignIn.Stop();
    }
}
