// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Health;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>What the Health tab needs from the rest of the app. The app's own is HealthBackend; tests and demo mode use
/// stand-ins.</summary>
public interface IHealthBackend
{
    Task<IReadOnlyList<HealthCheck>> RunAsync();

    /// <summary>Runs a check's fix; null when it worked, otherwise why not.</summary>
    Task<string?> FixAsync(string checkId);

    /// <summary>The report as text; masked: no home folder, e-mail or user name.</summary>
    Task<string> ReportAsync(bool mask);

    Task<IReadOnlyList<DataMapRow>> DataMapAsync();
    void Open(string path);
}

/// <summary>One check in the list: OK, Needs attention, Problem or Info, with its Fix button when it has one.</summary>
public sealed class HealthRowViewModel
{
    public HealthRowViewModel(HealthCheck c, Func<HealthRowViewModel, Task> fix)
    {
        Check = c;
        StatusText = c.Status switch
        {
            HealthStatus.Ok => L.T("OK"),
            HealthStatus.Attention => L.T("NEEDS ATTENTION"),
            HealthStatus.Problem => L.T("PROBLEM"),
            _ => L.T("INFO"),
        };
        FixText = c.FixId switch
        {
            null => "",
            "backup" => L.T("Back up now"),
            "reopen" => L.T("Reopen correctly"),
            "retention" => L.T("Keep longer"),
            "sessions-in-wrong-config" => L.T("Copy the sessions"),
            "claude-updated" => L.T("Find the profiles again"),
            _ => L.T("Fix"),
        };
        FixName = c.FixId == null ? "" : L.F("{0}: {1}", FixText, c.Title);
        FixCommand = new AsyncRelayCommand(() => fix(this), () => HasFix);
    }

    public HealthCheck Check { get; }
    public string Title => Check.Title;
    public string Detail => Check.Detail;
    public string StatusText { get; }
    public bool IsOk => Check.Status == HealthStatus.Ok;
    public bool IsAttention => Check.Status == HealthStatus.Attention;
    public bool IsProblem => Check.Status == HealthStatus.Problem;
    public bool IsInfo => Check.Status == HealthStatus.Info;
    public bool HasFix => Check.FixId != null;
    public string FixText { get; }
    public string FixName { get; }
    public IAsyncRelayCommand FixCommand { get; }
}

/// <summary>One row of the data map, with Open.</summary>
public sealed class DataMapRowViewModel
{
    public DataMapRowViewModel(DataMapRow r, Action<string> open)
    {
        Row = r;
        PathText = L.LtrPath(r.Path);
        SizeText = CleanupItemViewModel.Size(r.Bytes);
        OpenName = L.F("Open {0} of {1}", r.Part, r.ProfileName);
        OpenCommand = new RelayCommand(() => open(r.Path));
    }

    public DataMapRow Row { get; }
    public string Profile => Row.ProfileName;
    public string Part => Row.Part;
    public string PathText { get; }
    public string SizeText { get; }
    public string OpenName { get; }
    public IRelayCommand OpenCommand { get; }
}

/// <summary>
/// The Health tab (SPEC §7): the Claude install and layout cards, the checks (OK, or Needs attention with a Fix
/// button), the data map (profile, part, path, size, Open) and Copy report. Fixes that change files ask first.
/// </summary>
public sealed partial class HealthViewModel : ObservableObject
{
    private readonly Func<IHealthBackend?> _backend;

    public HealthViewModel(MainViewModel owner, Func<IHealthBackend?> backend)
    {
        Owner = owner;
        _backend = backend;
        CheckAgainCommand = new AsyncRelayCommand(() => LoadAsync(findProfiles: true));
        CopyReportCommand = new AsyncRelayCommand(CopyReportAsync, () => CopyToClipboard != null);
    }

    public MainViewModel Owner { get; }
    public ObservableCollection<HealthRowViewModel> Rows { get; } = new();
    public ObservableCollection<DataMapRowViewModel> DataMap { get; } = new();
    public IAsyncRelayCommand CheckAgainCommand { get; }
    public IAsyncRelayCommand CopyReportCommand { get; }
    public bool IsLoaded { get; private set; }
    private int _load;   // the newest load: an older one that ends later shows nothing

    /// <summary>Puts text on the clipboard (set by the view).</summary>
    public Func<string, Task>? CopyToClipboard
    {
        get => _copy;
        set
        {
            _copy = value;
            CopyReportCommand.NotifyCanExecuteChanged();
        }
    }

    private Func<string, Task>? _copy;

    [ObservableProperty] public partial string InstallTitle { get; private set; } = "";
    [ObservableProperty] public partial string InstallText { get; private set; } = "";
    [ObservableProperty] public partial string LayoutText { get; private set; } = "";
    [ObservableProperty] public partial string StatusText { get; private set; } = "";
    [ObservableProperty] public partial bool IsMapLoading { get; private set; }
    [ObservableProperty] public partial int AttentionCount { get; private set; }

    public string SummaryText => !IsLoaded ? L.T("Checking…")
        : AttentionCount == 0 ? L.T("Everything looks fine.") : L.P(AttentionCount, "{0} thing needs attention.", "{0} things need attention.");

    partial void OnAttentionCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));

    /// <param name="findProfiles">Finds the profiles again first (Check again, after a fix): the checks then see what changed.</param>
    public async Task LoadAsync(bool findProfiles = false)
    {
        var version = ++_load;
        if (Owner.Services != null && (findProfiles || _backend() == null)) await Owner.Profiles.LoadAsync();
        var b = _backend();
        if (b == null || version != _load) return;
        StatusText = L.T("Checking…");
        IReadOnlyList<HealthCheck> checks;
        try { checks = await b.RunAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (version == _load) StatusText = L.F("The checks could not run: {0}", e.Message);
            return;
        }
        if (version != _load) return;
        Rows.Clear();
        foreach (var c in checks) Rows.Add(new HealthRowViewModel(c, FixAsync));
        var install = checks.FirstOrDefault(c => c.Id == "claude-installed");
        InstallTitle = install?.Title ?? L.T("Claude Desktop");
        InstallText = install?.Detail ?? "";
        LayoutText = checks.FirstOrDefault(c => c.Id == "layout-known")?.Detail ?? "";
        AttentionCount = checks.Count(c => c.Status is HealthStatus.Attention or HealthStatus.Problem);
        StatusText = "";
        IsLoaded = true;
        OnPropertyChanged(nameof(SummaryText));
        await LoadMapAsync(b, version);
    }

    private async Task LoadMapAsync(IHealthBackend b, int version)
    {
        IsMapLoading = true;
        try
        {
            var rows = await b.DataMapAsync();
            if (version != _load) return;
            DataMap.Clear();
            foreach (var r in rows) DataMap.Add(new DataMapRowViewModel(r, p => _ = Task.Run(() => b.Open(p))));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally
        {
            if (version == _load) IsMapLoading = false;
        }
    }

    // A fix that changes the user's files asks first; the back-up and reopen fixes are the app's own actions.
    private async Task FixAsync(HealthRowViewModel row)
    {
        var b = _backend();
        var id = row.Check.FixId;
        if (b == null || id == null) return;
        switch (id)
        {
            case "backup":
                await Owner.OpenBackupWizardAsync(row.Check.ProfileIds);
                return;
            case "reopen":
                Owner.ReopenCommand.Execute(null);
                return;
        }
        if (id != "claude-updated" && !Owner.CanWrite)
        {
            Owner.AddLog(MainViewModel.WritesOffText);
            return;
        }
        // One task at a time: a fix never writes beside a backup, a restore or a clean (the short start-up clean-up is
        // waited for, as the wizards do).
        await Owner.Profiles.PurgeTask;
        if (Owner.IsBusyWithTask || Owner.Services?.Jobs.IsBusy == true)
        {
            Owner.AddLog(JobRunner.BusyMessage);
            StatusText = JobRunner.BusyMessage;
            return;
        }
        var ask = id switch
        {
            "sessions-in-wrong-config" => L.T("Copy these sessions into their profile's own Claude Code folder? The originals stay where they are."),
            "retention" => L.T("Raise how long Claude keeps sessions for these profiles? Claude and Claude Code of each must be closed."),
            "launcher-broken" or "shortcut-missing" => L.T("Make the shortcuts on the desktop and in the Start menu?"),
            _ => null,
        };
        if (ask != null && Owner.Dialogs != null && !await Owner.Dialogs.ShowPromptAsync(PromptViewModel.Confirm(row.Title, ask, row.FixText))) return;
        string? error;
        using (Owner.Preparing())   // the window waits for it to end, and no task starts beside it
        {
            try { error = await b.FixAsync(id); }
            catch (Exception e) when (e is not OutOfMemoryException) { error = e.Message; }
        }
        Owner.AddLog(error == null ? L.F("Fixed: {0}", row.Title) : L.F("Not fixed: {0}. {1}", row.Title, error));
        await LoadAsync(findProfiles: true);   // the profiles found again: the checks see what the fix changed
        StatusText = error ?? L.F("Fixed: {0}", row.Title);
    }

    private async Task CopyReportAsync()
    {
        var b = _backend();
        if (b == null || CopyToClipboard == null) return;
        try
        {
            var text = await b.ReportAsync(mask: true);
            await CopyToClipboard(text);
            StatusText = L.T("The report is on the clipboard. Your home folder, e-mail addresses and user name are left out where they appear.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            StatusText = L.F("The report could not be copied: {0}", e.Message);   // a clipboard another program holds, say
        }
    }
}
