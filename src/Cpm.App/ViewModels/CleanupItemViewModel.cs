// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Cleanup;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>
/// One row of the Clean up tab: an item for one profile (or for the PC). A row that has to wait for Claude to close
/// shows why, with a Close button, and cannot be ticked. Only-shown rows have no tick box.
/// </summary>
public sealed partial class CleanupItemViewModel : ObservableObject
{
    private readonly Action<CleanupItemViewModel> _changed;
    private readonly Func<CleanupItemViewModel, Task>? _close;
    private readonly Action<CleanupItemViewModel, int>? _daysChanged;

    public CleanupItemViewModel(ItemMeasure m, string? profileName, bool showProfile, Action<CleanupItemViewModel> changed,
        Func<CleanupItemViewModel, Task>? close = null, Action<CleanupItemViewModel, int>? daysChanged = null, int? days = null)
    {
        Measure = m;
        _changed = changed;
        _close = close;
        _daysChanged = daysChanged;
        ProfileName = profileName;
        Name = m.Item.Title;
        Note = showProfile && profileName != null ? profileName : Where(m.Item);
        SizeText = Size(m.Bytes);
        _selectable = m.Item.Group != CleanupGroup.OnlyShown && m.GatedReason == null;
        _closeText = profileName != null ? L.F("Close Claude ({0}) first", profileName) : null;
        CheckName = profileName != null ? L.F("Clean {0} of {1}", Name, profileName) : L.F("Clean {0}", Name);
        CloseName = profileName != null ? L.F("Close Claude ({0})", profileName) : L.T("Close Claude");
        DaysName = L.F("Older than how many days, for {0}", Name);
        CloseCommand = new AsyncRelayCommand(() => _close?.Invoke(this) ?? Task.CompletedTask, () => ShowClose);
        _days = days ?? m.Item.DefaultDays;
        // The age this row's size was measured with: another number shown means the size is not for it.
        _measuredDays = m.OlderThanDays > 0 ? m.OlderThanDays : _days;
        DaysText = _days.ToString(CultureInfo.CurrentCulture);
    }

    private readonly bool _selectable;
    private readonly int _measuredDays;
    private readonly string? _closeText;

    public override string ToString() => Name + ", " + Note + ", " + SizeText;   // what a screen reader says for the row

    public ItemMeasure Measure { get; }
    public CleanupItem Item => Measure.Item;
    public string? ProfileId => Measure.ProfileId;
    public string? ProfileName { get; }
    public string Name { get; }
    public string Note { get; }
    public string SizeText { get; }
    public string CheckName { get; }
    public string CloseName { get; }
    public string DaysName { get; }
    /// <summary>Can be ticked: not only shown, not waiting for Claude, and measured with the age it shows.</summary>
    public bool IsSelectable => _selectable && !IsStale;

    /// <summary>Its age limit was changed: it is measured again before it can be cleaned.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectable))]
    public partial bool IsStale { get; private set; }
    public bool HasCheckBox => Item.Group != CleanupGroup.OnlyShown;
    public string? GatedReason => Measure.GatedReason;
    public bool IsGated => GatedReason != null;

    /// <summary>A Close button when the row waits for one profile's Claude window (not for its Claude Code sessions,
    /// or for every Claude: closing the window would not end that wait).</summary>
    public bool ShowClose => IsGated && ProfileId != null && _close != null && GatedReason == _closeText;
    public IAsyncRelayCommand CloseCommand { get; }

    /// <summary>"Older than [N] days" for items with an age limit (saved as days.&lt;id&gt;).</summary>
    public bool HasDays => Item.DefaultDays > 0;
    private int _days;
    public int Days => _days;

    [ObservableProperty] public partial string DaysText { get; set; }
    [ObservableProperty] public partial string? DaysError { get; private set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value)
    {
        if (value && !IsSelectable)
        {
            IsChecked = false;   // a row that waits for Claude, or one that is only shown, is never ticked
            return;
        }
        _changed(this);
    }

    partial void OnDaysTextChanged(string value)
    {
        if (!HasDays) return;   // a row without an age limit has no number to check
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) || n is < 1 or > 3650)
        {
            DaysError = L.T("Type a number of days from 1 to 3650.");
            return;
        }
        DaysError = null;
        IsStale = n != _measuredDays;
        if (IsStale) IsChecked = false;
        if (n == _days) return;
        _days = n;
        _daysChanged?.Invoke(this, n);
    }

    // Where an item's things go when it is cleaned: said on the row and in the confirm dialog.
    public static string Where(CleanupItem item) => item.Mode switch
    {
        CleanupMode.DeleteFiles when item.Id == "quarantine" => L.T("Deleted for good now"),
        CleanupMode.DeleteFiles => L.T("Deleted"),
        CleanupMode.Quarantine => L.T("Kept 7 days for undo"),
        CleanupMode.ArchiveThenQuarantine => L.T("Backed up first, then kept 7 days for undo"),
        _ => L.T("Only shown"),
    };

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => L.F("{0} GB", (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture)),
        >= 1L << 20 => L.F("{0} MB", (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture)),
        > 0 => L.F("{0} KB", Math.Max(1, bytes >> 10).ToString(CultureInfo.CurrentCulture)),
        _ => L.T("0 KB"),
    };
}

/// <summary>A group card: Safe, Your call or Only shown, with its rows, how many are ticked and its total.</summary>
public sealed partial class CleanupGroupViewModel : ObservableObject
{
    public CleanupGroupViewModel(CleanupGroup group)
    {
        Group = group;
        (Pill, Title, Description) = group switch
        {
            CleanupGroup.Safe => (L.T("SAFE"), L.T("Safe to clean"), L.T("Nothing of value: Claude makes these again or no longer needs them.")),
            CleanupGroup.YourCall => (L.T("YOUR CALL"), L.T("Your call"), L.T("You decide: each says what you keep and what you lose.")),
            _ => (L.T("ONLY SHOWN"), L.T("Only shown"), L.T("Not cleaned here: shown so you know where the space goes.")),
        };
        ToggleCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        ToggleName = L.F("Show or hide {0}", Title);
    }

    public CleanupGroup Group { get; }
    public string Pill { get; }
    public string Title { get; }
    public string Description { get; }
    public string ToggleName { get; }
    public bool IsSafe => Group == CleanupGroup.Safe;
    public bool IsYourCall => Group == CleanupGroup.YourCall;
    public bool IsOnlyShown => Group == CleanupGroup.OnlyShown;
    public ObservableCollection<CleanupItemViewModel> Rows { get; } = new();
    public IRelayCommand ToggleCommand { get; }
    public bool HasRows => Rows.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron))]
    public partial bool IsExpanded { get; set; } = true;

    public string Chevron => IsExpanded ? "▾" : "▸";
    [ObservableProperty] public partial string SelectedText { get; private set; } = "";
    [ObservableProperty] public partial bool HasSelected { get; private set; }
    [ObservableProperty] public partial string TotalText { get; private set; } = "";

    public void Refresh()
    {
        var n = Rows.Count(r => r.IsChecked);
        HasSelected = n > 0;
        SelectedText = L.F("✓ {0} selected", n);
        TotalText = CleanupItemViewModel.Size(Rows.Sum(r => r.Measure.Bytes));
        OnPropertyChanged(nameof(HasRows));
    }
}

/// <summary>One part of the usage bar: what kind of thing, how big, its colour (a theme key).</summary>
public sealed record UsagePartViewModel(string Label, long Bytes, string ColorKey)
{
    public string SizeText => CleanupItemViewModel.Size(Bytes);
    public string Text => L.F("{0}: {1}", Label, SizeText);
}
