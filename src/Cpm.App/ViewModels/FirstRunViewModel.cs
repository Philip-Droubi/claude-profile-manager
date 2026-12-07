// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>One line of the "Looking for Claude" checklist.</summary>
public sealed record ChecklistItem(string Text, bool Found, string Detail)
{
    public string Mark => Found ? "✓" : "–";
    public string MarkName => Found ? L.T("Found") : L.T("Not found");
}

/// <summary>What first run found on this PC.</summary>
public sealed record FirstRunScan(IReadOnlyList<ChecklistItem> Checklist, IReadOnlyList<ImportRow> Rows,
    IReadOnlyDictionary<string, string> Accounts, IReadOnlyList<(string Id, string Name)> Profiles, bool Inside, string SuggestedFolder);

/// <summary>First run's link to the rest of the app (FirstRunBackend; a demo stand-in for --demo and tests).</summary>
public interface IFirstRunBackend
{
    Task<FirstRunScan> ScanAsync();
    Task ImportAsync(IReadOnlyList<ImportRow> rows);
    void Save(string key, string value);
    void Reopen();
}

/// <summary>A profile to bring in, with its chips.</summary>
public sealed partial class ImportRowViewModel : ObservableObject
{
    public ImportRowViewModel(ImportRow row, string? account)
    {
        Row = row;
        Name = row.Profile.DisplayName;
        AccountLine = account ?? L.T("Not signed in");
        DesktopChip = row.DesktopFound ? L.T("Claude data: found") : L.T("Claude data: missing");
        CodeChip = row.ConfigFound ? L.T("Claude Code data: found") : L.T("Claude Code data: missing");
        LauncherChip = row.OldLauncher != null ? L.T("Old launcher: found") : null;
        CanMakeShortcut = row.ShortcutMissing && row.DesktopFound;
        MakeShortcut = row.MakeShortcut;
        CheckName = L.F("Bring in {0}", Name);
        ShortcutName = L.F("Make a desktop and Start menu shortcut for {0}", Name);
    }

    public ImportRow Row { get; }
    public string Name { get; }
    public string AccountLine { get; }
    public string DesktopChip { get; }
    public string CodeChip { get; }
    public string? LauncherChip { get; }
    public bool HasLauncherChip => LauncherChip != null;
    public bool CanMakeShortcut { get; }
    public string CheckName { get; }
    public string ShortcutName { get; }
    [ObservableProperty] public partial bool IsChecked { get; set; } = true;
    [ObservableProperty] public partial bool MakeShortcut { get; set; }
}

/// <summary>"Keep Code sessions longer" for one profile (applied from Task 18 on).</summary>
public sealed partial class KeepLongerViewModel : ObservableObject
{
    public KeepLongerViewModel(string id, string name)
    {
        Id = id;
        Name = name;
        CheckName = L.F("Keep Code sessions of {0} longer", name);
    }

    public string Id { get; }
    public string Name { get; }
    public string CheckName { get; }
    public bool IsEnabled => false;
    [ObservableProperty] public partial bool IsChecked { get; set; }
}

/// <summary>
/// First run (research/6 §5.3): 1 welcome and language → 2 looking for Claude → 3 bring in the old-script profiles
/// → 4 keep your work safe → 5 done. Nothing changes before step 3's "Bring in".
/// </summary>
public sealed partial class FirstRunViewModel : ObservableObject
{
    private readonly IFirstRunBackend _b;

    public FirstRunViewModel(IFirstRunBackend backend)
    {
        _b = backend;
        foreach (var (code, name) in AppLanguages.Available()) Languages.Add(new CopyChoice(code, name));
        SelectedLanguage = Languages.FirstOrDefault(l => l.Id == L.Code) ?? Languages[0];
        NextCommand = new AsyncRelayCommand(NextAsync, CanNext);
        FinishCommand = new RelayCommand(Finish);
        BackUpNowCommand = new RelayCommand(BackUpNow);
        ReopenCommand = new RelayCommand(_b.Reopen);
    }

    public ObservableCollection<CopyChoice> Languages { get; } = new();
    public ObservableCollection<ChecklistItem> Checklist { get; } = new();
    public ObservableCollection<ImportRowViewModel> Rows { get; } = new();
    public ObservableCollection<KeepLongerViewModel> KeepLonger { get; } = new();

    public IAsyncRelayCommand NextCommand { get; }
    public IRelayCommand FinishCommand { get; }
    public IRelayCommand BackUpNowCommand { get; }
    public IRelayCommand ReopenCommand { get; }

    /// <summary>Raised when the user picks another language: the app rebuilds the window in it.</summary>
    public event EventHandler<string>? LanguageChosen;

    /// <summary>Raised when first run is over.</summary>
    public event EventHandler? Finished;

    /// <summary>"Back up all" ended first run: the back-up wizard opens next, with every profile ticked.</summary>
    public bool BackUpNowChosen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep0), nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(IsStep4), nameof(StepTitle), nameof(NextText), nameof(ShowNext))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial int Step { get; private set; }

    [ObservableProperty] public partial CopyChoice? SelectedLanguage { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool ShowReopen { get; private set; }

    [ObservableProperty] public partial string BackupFolder { get; set; } = "";
    [ObservableProperty] public partial bool UsePassword { get; set; } = true;
    [ObservableProperty] public partial bool ReplaceOldLaunchers { get; set; } = true;
    [ObservableProperty] public partial bool IsFinished { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public bool IsStep0 => Step == 0;
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool IsStep4 => Step == 4;
    public bool ShowNext => Step < 4;
    public bool HasRows => Rows.Count > 0;
    public bool NoRows => Rows.Count == 0;
    public bool HasKeepLonger => KeepLonger.Count > 0;

    public string StepTitle => Step switch
    {
        0 => L.T("Welcome"),
        1 => L.T("Looking for Claude"),
        2 => L.T("Bring in your profiles"),
        3 => L.T("Keep your work safe"),
        _ => L.T("All set"),
    };

    public string StepCount => L.F("Step {0} of {1}", Step + 1, 5);

    public string NextText => Step switch { 0 => L.T("Get started"), 2 => HasRows ? L.T("Bring in") : L.T("Next"), _ => L.T("Next") };

    partial void OnStepChanged(int value) => OnPropertyChanged(nameof(StepCount));

    partial void OnSelectedLanguageChanged(CopyChoice? value)
    {
        if (value?.Id != null && value.Id != L.Code) LanguageChosen?.Invoke(this, value.Id);
    }

    private bool CanNext() => !IsBusy && !(Step == 1 && ShowReopen);

    public async Task NextAsync()
    {
        if (!CanNext()) return;
        Error = null;
        IsBusy = true;
        try
        {
            switch (Step)
            {
                case 0:
                    var scan = await _b.ScanAsync();
                    Apply(scan);
                    Step = 1;
                    break;
                case 1:
                    Step = 2;
                    break;
                case 2:
                    var chosen = Rows.Where(r => r.IsChecked).Select(r => r.Row with { MakeShortcut = r.MakeShortcut && r.CanMakeShortcut }).ToList();
                    if (chosen.Count > 0) await _b.ImportAsync(chosen);
                    Step = 3;
                    break;
                case 3:
                    _b.Save("backupFolder", BackupFolder.Trim());
                    _b.Save("passwordByDefault", UsePassword ? "1" : "0");
                    _b.Save("replaceOldLaunchers", ReplaceOldLaunchers ? "1" : "0");
                    foreach (var k in KeepLonger.Where(k => k.IsChecked)) _b.Save("keepLonger." + k.Id, "1");
                    Step = 4;
                    break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Error = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(FirstRunScan scan)
    {
        Checklist.Clear();
        foreach (var c in scan.Checklist) Checklist.Add(c);
        Rows.Clear();
        foreach (var r in scan.Rows) Rows.Add(new ImportRowViewModel(r, scan.Accounts.TryGetValue(r.Profile.Id, out var a) ? a : null));
        KeepLonger.Clear();
        foreach (var (id, name) in scan.Profiles) KeepLonger.Add(new KeepLongerViewModel(id, name));
        BackupFolder = scan.SuggestedFolder;
        ShowReopen = scan.Inside;
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(NoRows));
        OnPropertyChanged(nameof(HasKeepLonger));
        OnPropertyChanged(nameof(NextText));
    }

    private void BackUpNow()
    {
        BackUpNowChosen = true;
        Finish();
    }

    private void Finish()
    {
        _b.Save("firstRunDone", "1");
        IsFinished = true;
        Finished?.Invoke(this, EventArgs.Empty);
    }
}
