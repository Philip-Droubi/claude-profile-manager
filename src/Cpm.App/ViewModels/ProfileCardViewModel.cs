// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.App.ViewModels;

/// <summary>The status chip of a card. The chip always carries text, never colour alone.</summary>
public enum StatusKind { Closed, Running, CodeRunning, Unknown, NeedsAttention }

/// <summary>What a card's buttons do. ProfilesViewModel supplies them; later tasks fill them in.</summary>
public sealed record ProfileActions(
    Action<ProfileCardViewModel> Open, Action<ProfileCardViewModel> BackUp, Action<ProfileCardViewModel> Rename,
    Action<ProfileCardViewModel> ChangeColor, Action<ProfileCardViewModel> Shortcuts, Action<ProfileCardViewModel> OpenFolder,
    Action<ProfileCardViewModel> Delete, Action<ProfileCardViewModel> Measure,
    Action<ProfileCardViewModel> Notes, Action<ProfileCardViewModel> OpenTerminal);

/// <summary>One profile card: avatar, name, account, status chip, sessions and size, last backup, buttons.</summary>
public sealed partial class ProfileCardViewModel : ObservableObject
{
    private readonly Func<bool> _canWrite;

    public ProfileCardViewModel(string id, string name, bool isMain, string color, Profile? profile, Func<bool> canWrite, ProfileActions actions)
    {
        Id = id;
        Name = name;
        IsMain = isMain;
        Color = color;
        Profile = profile;
        _canWrite = canWrite;
        Initials = InitialsOf(name);
        AccountLine = L.T("Not signed in");
        LastBackupText = L.T("Last backup: never");

        OpenCommand = new RelayCommand(() => actions.Open(this));
        OpenFolderCommand = new RelayCommand(() => actions.OpenFolder(this));
        OpenTerminalCommand = new RelayCommand(() => actions.OpenTerminal(this));
        NotesCommand = new RelayCommand(() => actions.Notes(this), () => _canWrite());
        MeasureCommand = new RelayCommand(() => actions.Measure(this), () => !IsMeasuring);
        BackUpCommand = new RelayCommand(() => actions.BackUp(this), () => _canWrite());
        RenameCommand = new RelayCommand(() => actions.Rename(this), () => _canWrite());
        ChangeColorCommand = new RelayCommand(() => actions.ChangeColor(this), () => _canWrite());
        ShortcutsCommand = new RelayCommand(() => actions.Shortcuts(this), () => _canWrite());
        DeleteCommand = new RelayCommand(() => actions.Delete(this), () => _canWrite() && !IsMain);
    }

    public string Id { get; }
    public string Name { get; }
    public string Initials { get; }
    public bool IsMain { get; }
    public string Color { get; }

    /// <summary>The discovered profile (null for demo cards).</summary>
    public Profile? Profile { get; }

    public IRelayCommand OpenCommand { get; }
    public IRelayCommand BackUpCommand { get; }
    public IRelayCommand RenameCommand { get; }
    public IRelayCommand ChangeColorCommand { get; }
    public IRelayCommand ShortcutsCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand MeasureCommand { get; }
    public IRelayCommand OpenTerminalCommand { get; }
    public IRelayCommand NotesCommand { get; }

    public string OpenName => L.F("Open {0}", Name);
    public string BackUpName => L.F("Back up {0}", Name);
    public string MoreName => L.F("More actions for {0}", Name);
    public string MeasureName => L.F("Measure the size of {0}", Name);

    /// <summary>Why Delete is off on the main card.</summary>
    public string? DeleteTip => IsMain
        ? L.T("The main profile can't be deleted here. To start it over, use Claude's Help > Troubleshooting > Reset App Data.")
        : null;

    /// <summary>The account's e-mail (or "Not signed in").</summary>
    [ObservableProperty] public partial string AccountLine { get; set; }

    /// <summary>The account's organisation, when it says more than the e-mail.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOrg))] public partial string? OrgLine { get; set; }
    public bool HasOrg => !string.IsNullOrEmpty(OrgLine);
    [ObservableProperty] public partial string LastBackupText { get; set; }
    [ObservableProperty] public partial DateTime? LastBackupUtc { get; set; }

    /// <summary>Claude and Claude Code in this profile are signed in to different accounts.</summary>
    [ObservableProperty] public partial bool HasAccountWarning { get; set; }

    public string AccountWarning => L.T("Claude Code in a terminal is signed in to a different account than Claude in this profile.");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsRunning), nameof(IsCodeRunning), nameof(IsWarning), nameof(IsClosed))]
    public partial StatusKind Status { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionCount), nameof(SessionsText), nameof(SizeText), nameof(SummaryText), nameof(CanMeasure))]
    public partial ProfileSize? Size { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText), nameof(CanMeasure), nameof(SizeText))]
    [NotifyCanExecuteChangedFor(nameof(MeasureCommand))]
    public partial bool IsMeasuring { get; set; }

    public bool IsRunning => Status == StatusKind.Running;
    public bool IsCodeRunning => Status == StatusKind.CodeRunning;
    public bool IsWarning => Status is StatusKind.Unknown or StatusKind.NeedsAttention;
    public bool IsClosed => Status == StatusKind.Closed;

    public string StatusText => Status switch
    {
        StatusKind.Running => L.T("Running"),
        StatusKind.CodeRunning => L.T("Claude Code running"),
        StatusKind.Unknown => L.T("Status unknown"),
        StatusKind.NeedsAttention => L.T("Needs attention"),
        _ => L.T("Closed"),
    };

    public long SessionCount => Size?.SessionCount ?? 0;
    public string SessionsText => Size == null ? "" : L.P(Size.SessionCount, "{0} session", "{0} sessions");
    public string? SizeText => Size != null ? L.Ltr(Fmt.Size(Size.DesktopBytes + Size.CodeBytes)) : IsMeasuring ? L.T("Measuring…") : null;
    public bool CanMeasure => Size == null && !IsMeasuring;

    /// <summary>"41 sessions · 6.10 GB", "Measuring…", or empty (then the Measure button shows).</summary>
    public string SummaryText => Size != null ? L.F("{0} · {1}", SessionsText, Fmt.Size(Size.DesktopBytes + Size.CodeBytes))
        : IsMeasuring ? L.T("Measuring…") : "";

    public void SetLastBackup(DateTime? utc, DateTime nowUtc)
    {
        LastBackupUtc = utc;
        LastBackupText = utc is { } t ? L.F("Last backup: {0}", RelativeTime.Ago(t, nowUtc)) : L.T("Last backup: never");
    }

    /// <summary>Re-reads whether writes are allowed (safe mode, opened inside Claude).</summary>
    public void RefreshCommands()
    {
        BackUpCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        ChangeColorCommand.NotifyCanExecuteChanged();
        ShortcutsCommand.NotifyCanExecuteChanged();
        NotesCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>One initial per word for the first two words ("Work – Acme" → "WA"), "?" for an empty name.</summary>
    public static string InitialsOf(string name) => Cpm.Core.Claude.Initials.Of(name);
}

/// <summary>A grey placeholder card shown while profiles are being found.</summary>
public sealed record SkeletonCardViewModel;

/// <summary>The "+ Add profile" tile at the end of the grid.</summary>
public sealed record AddProfileTileViewModel(IRelayCommand AddCommand);
