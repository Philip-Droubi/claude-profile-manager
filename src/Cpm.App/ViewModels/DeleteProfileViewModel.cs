// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.App.ViewModels;

/// <summary>One part of a profile in the delete dialog, ticked by default.</summary>
public sealed partial class DeletePartViewModel : ObservableObject
{
    public DeletePartViewModel(ProfilePart part, string name, long bytes)
    {
        Part = part;
        Name = name;
        SizeText = bytes > 0 ? L.Ltr(Fmt.Size(bytes)) : "";
    }

    public ProfilePart Part { get; }
    public string Name { get; }
    public string SizeText { get; }
    [ObservableProperty] public partial bool IsChecked { get; set; } = true;
}

public enum DeleteMode { Quarantine, ForGood }

/// <summary>
/// Deleting a profile. Quarantine mode moves the ticked parts to the quarantine (Undo for 7 days), so it needs no typing.
/// For-good mode (from the quarantine in Help &amp; About) needs the profile name typed, compared after NFC
/// normalisation; Enter never deletes before the text matches, and Delete is never the default button.
/// "Make a backup first" (ticked) backs the profile up before anything moves; with "passwordByDefault" on, the dialog
/// asks for that backup's password itself. A failed backup stops the delete.
/// </summary>
public sealed partial class DeleteProfileViewModel : ObservableObject
{
    private readonly Func<ISet<ProfilePart>, Task<string?>>? _delete;
    private readonly Func<Task>? _forever;
    private readonly Func<string?, Task<string?>>? _backUpFirst;
    private readonly Action? _stopBackUp;
    private bool _stopRequested;
    private readonly bool _passwordByDefault;

    /// <param name="backUpFirst">Makes the backup (with the password, or null); returns an error text, or null.</param>
    /// <param name="stopBackUp">Stops that backup (the dialog's Stop button); the stopped backup's error stops the delete.</param>
    public DeleteProfileViewModel(string profileName, IReadOnlyList<DeletePartViewModel> parts, IReadOnlyList<string> blockers,
        Func<ISet<ProfilePart>, Task<string?>> delete, Func<string?, Task<string?>>? backUpFirst = null, bool passwordByDefault = false,
        Action? stopBackUp = null)
    {
        Mode = DeleteMode.Quarantine;
        ProfileName = profileName;
        Parts = parts;
        Blockers = blockers;
        _delete = delete;
        _backUpFirst = backUpFirst;
        _stopBackUp = stopBackUp;
        _passwordByDefault = passwordByDefault;
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, CanDelete);
        StopCommand = new RelayCommand(() =>
        {
            _stopRequested = true;   // whatever the backup does now, nothing is deleted
            _stopBackUp?.Invoke();
        }, () => CanStop);
        foreach (var p in parts) p.PropertyChanged += (_, _) => DeleteCommand.NotifyCanExecuteChanged();
        Password.Changed += (_, _) => DeleteCommand.NotifyCanExecuteChanged();
    }

    private DeleteProfileViewModel(string profileName, Func<Task> forever)
    {
        Mode = DeleteMode.ForGood;
        ProfileName = profileName;
        Parts = Array.Empty<DeletePartViewModel>();
        Blockers = Array.Empty<string>();
        _forever = forever;
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, CanDelete);
        StopCommand = new RelayCommand(() => { }, () => false);
    }

    public static DeleteProfileViewModel ForGood(string profileName, Func<Task> deleteForever) => new(profileName, deleteForever);

    public DeleteMode Mode { get; }
    public string ProfileName { get; }
    public IReadOnlyList<DeletePartViewModel> Parts { get; }
    public IReadOnlyList<string> Blockers { get; }
    public bool HasBlockers => Blockers.Count > 0;
    public bool HasParts => Parts.Count > 0;
    public bool NeedsTypedName => Mode == DeleteMode.ForGood;
    public bool BackUpFirstEnabled => _backUpFirst != null;
    public bool ShowBackUpFirst => Mode == DeleteMode.Quarantine && !IsDone;

    /// <summary>The password of the backup made first (shown when it is ticked and "passwordByDefault" is on).</summary>
    public PasswordFieldsViewModel Password { get; } = new();

    public bool AsksPassword => BackUpFirst && BackUpFirstEnabled && _passwordByDefault && Mode == DeleteMode.Quarantine;
    public bool ShowPassword => AsksPassword && !IsDone;
    public IAsyncRelayCommand DeleteCommand { get; }

    public string Title => Mode == DeleteMode.ForGood ? L.T("Delete for good") : L.F("Delete {0}", ProfileName);

    public string Intro => Mode == DeleteMode.ForGood
        ? L.F("This deletes {0} for good. It cannot be undone.", ProfileName)
        : L.T("The ticked parts move to the quarantine. You can undo this for 7 days in About.");

    public string TypePrompt => L.F("Type {0} to confirm:", ProfileName);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial string TypedName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksPassword), nameof(ShowPassword))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool BackUpFirst { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotDone), nameof(ShowBackUpFirst), nameof(ShowPassword))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool IsDone { get; private set; }

    [ObservableProperty] public partial string DoneText { get; private set; } = "";
    [ObservableProperty] public partial string? Error { get; private set; }
    public bool NotDone => !IsDone;

    /// <summary>The backup made first and the delete are under way: the dialog stays open until they are over.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty] public partial string BusyText { get; private set; } = "";
    public bool NotBusy => !IsBusy;

    /// <summary>The backup made first is running and can be stopped from here (its task bar is behind this dialog).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool CanStop { get; private set; }

    public IRelayCommand StopCommand { get; }

    private bool CanDelete() => !IsDone && !IsBusy && (Mode == DeleteMode.ForGood
        ? NameMatches()
        : !HasBlockers && Parts.Any(p => p.IsChecked) && (!AsksPassword || Password.IsValid));

    private bool NameMatches() =>
        string.Equals(TypedName.Trim().Normalize(NormalizationForm.FormC), ProfileName.Normalize(NormalizationForm.FormC), StringComparison.Ordinal);

    /// <summary>Enter in the name box: deletes only once the name matches.</summary>
    public void EnterPressed()
    {
        if (Mode == DeleteMode.ForGood && DeleteCommand.CanExecute(null)) DeleteCommand.Execute(null);
    }

    public async Task DeleteAsync()
    {
        if (!CanDelete()) return;
        Error = null;
        IsBusy = true;
        DeleteCommand.NotifyCanExecuteChanged();
        try { await DeleteNowAsync(); }
        finally
        {
            IsBusy = false;
            BusyText = "";
            DeleteCommand.NotifyCanExecuteChanged();
        }
    }

    private async Task DeleteNowAsync()
    {
        _stopRequested = false;   // a Stop is for the try it was pressed in
        if (Mode == DeleteMode.ForGood)
        {
            await _forever!();
            DoneText = L.F("{0} was deleted.", ProfileName);
            IsDone = true;
            return;
        }
        if (BackUpFirst && _backUpFirst != null)
        {
            BusyText = L.T("Making the backup first… This can take a few minutes.");
            CanStop = _stopBackUp != null;
            string? failed;
            try { failed = await _backUpFirst(AsksPassword ? Password.Value : null); }
            finally
            {
                CanStop = false;
                Password.Clear();
            }
            if (failed != null)
            {
                Error = failed;
                return;
            }
            if (_stopRequested)
            {
                Error = L.T("Stopped. Nothing was deleted.");
                return;
            }
        }
        var parts = Parts.Where(p => p.IsChecked).Select(p => p.Part).ToHashSet();
        if (parts.Count == 0)
        {
            Error = L.T("Tick at least one part to delete.");
            return;
        }
        BusyText = L.T("Moving to the quarantine…");
        var error = await _delete!(parts);
        if (error != null)
        {
            Error = error;
            return;
        }
        DoneText = L.F("{0} was moved to the quarantine. You can undo this for 7 days in About.", ProfileName);
        IsDone = true;
    }
}
