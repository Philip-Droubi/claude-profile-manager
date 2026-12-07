// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.App.Services;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Update;

namespace Cpm.App.ViewModels;

/// <summary>An item in the quarantine, with Undo.</summary>
public sealed record QuarantineRowViewModel(string Label, string Detail, IRelayCommand UndoCommand)
{
    public string UndoName => L.F("Undo: {0}", Label);
}

/// <summary>Help &amp; About, as two pages like Disk Cleanup Helper's Help and About tabs. Help: tips, how the app
/// keeps you safe, the questions (with a search) and the user guide. About: the version and license, updates, install and
/// uninstall, the activity history and the deleted items kept for undo.</summary>
public sealed partial class HelpAboutViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly Func<IHelpBackend?> _backend;
    private ReleaseInfo? _release;
    private bool _loading;

    public HelpAboutViewModel(MainViewModel main, Func<IHelpBackend?> backend)
    {
        _main = main;
        _backend = backend;
        Tips = HelpContent.Tips();
        Safety = HelpContent.Safety();
        Faqs = HelpContent.Faqs();
    }

    public IReadOnlyList<TipViewModel> Tips { get; }
    public IReadOnlyList<string> Safety { get; }
    public IReadOnlyList<FaqViewModel> Faqs { get; }

    /// <summary>The About page instead of the Help page.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsHelp))] public partial bool IsAbout { get; set; }
    public bool IsHelp => !IsAbout;

    /// <summary>The questions' search: words of a question or of its answer.</summary>
    [ObservableProperty] public partial string FaqSearch { get; set; } = "";
    public string FaqSearchHint => L.T("Search the questions, for example \"backup\"");
    [ObservableProperty] public partial bool NoFaqMatch { get; private set; }

    partial void OnFaqSearchChanged(string value)
    {
        var q = (value ?? "").Trim();
        foreach (var f in Faqs) f.IsShown = f.Matches(q);
        NoFaqMatch = Faqs.All(f => !f.IsShown);
    }

    /// <summary>Opens the user guide in this language (README.txt and its translations).</summary>
    [RelayCommand]
    private void OpenGuide()
    {
        try { _backend()?.OpenGuide(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { _main.AddLog(L.F("Could not open the user guide: {0}", x.Message)); }
    }
    public ObservableCollection<string> History { get; } = new();
    public ObservableCollection<QuarantineRowViewModel> Quarantined { get; } = new();

    public string? LastChecked => DateTimeOffset.TryParse(_backend()?.LastCheck, out var when)
        ? L.F("Last checked: {0}", when.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : null;

    [RelayCommand]
    private void OpenPortfolio() => _backend()?.Open("https://philip-droubi.github.io/Philip_Droubi_portfolio/");

    [RelayCommand]
    private void OpenGitHub() => _backend()?.Open("https://github.com/Philip-Droubi");

    [RelayCommand]
    private void OpenLinkedIn() => _backend()?.Open("https://www.linkedin.com/in/philip-droubi/");

    public string UnofficialText => L.T("Unofficial – not made by Anthropic.");
    public string LicenseText => L.T("Free and open source under the GNU General Public License v3 (version 3 only), with additional terms (section 7). \"Claude\" is a trademark of Anthropic.");

    [ObservableProperty] public partial bool IsLoaded { get; private set; }
    [ObservableProperty] public partial string VersionText { get; private set; } = "";
    [ObservableProperty] public partial string UpdateStatus { get; private set; } = "";
    [ObservableProperty] public partial bool HasUpdate { get; private set; }
    [ObservableProperty] public partial bool CanUpdateHere { get; private set; }
    [ObservableProperty] public partial bool AutoUpdate { get; set; }
    [ObservableProperty] public partial bool IsInstalled { get; private set; }
    [ObservableProperty] public partial bool CanInstall { get; private set; }
    [ObservableProperty] public partial string InstallText { get; private set; } = "";
    [ObservableProperty] public partial bool HasLicenseFiles { get; private set; }
    public bool HasQuarantine => Quarantined.Count > 0;
    public bool NoHistory => History.Count == 0;

    partial void OnAutoUpdateChanged(bool value)
    {
        if (!_loading && _backend() is { } b) b.AutoUpdate = value;
    }

    /// <summary>Reads everything again (when the tab opens, and after a change).</summary>
    public void Load()
    {
        if (_backend() is not { } b) return;
        _loading = true;
        VersionText = L.F("Version {0}", b.Version);
        AutoUpdate = b.AutoUpdate;
        OnPropertyChanged(nameof(LastChecked));
        IsInstalled = b.IsInstalled;
        CanInstall = b.CanInstall && !IsInstalled;
        InstallText = IsInstalled
            ? L.F("Installed for your user in {0}.", L.LtrPath(b.InstallDir))
            : L.F("Running from {0}. Install it so the shortcuts keep working when you move or delete the downloaded file.", L.LtrPath(b.RunningFrom));
        HasLicenseFiles = b.HasLicenseFiles;
        History.Clear();
        foreach (var line in b.Activity(50)) History.Add(line);
        LoadQuarantine(b);
        OnPropertyChanged(nameof(NoHistory));
        _loading = false;
        IsLoaded = true;
    }

    private void LoadQuarantine(IHelpBackend b)
    {
        Quarantined.Clear();
        foreach (var e in b.Quarantine().OrderByDescending(e => e.MovedUtc))
        {
            var entry = e;
            Quarantined.Add(new QuarantineRowViewModel(e.Label,
                L.F("{0}  ·  {1}", e.MovedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Fmt.Size(e.Bytes)),
                new RelayCommand(() => Undo(entry))));
        }
        OnPropertyChanged(nameof(HasQuarantine));
    }

    private void Undo(QuarantineEntry e)
    {
        if (_backend() is not { } b) return;
        try
        {
            b.Undo(e);
            _main.AddLog(L.F("Brought back: {0}", e.Label));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _main.AddLog(x.Message);
        }
        LoadQuarantine(b);
    }

    /// <summary>Empties the quarantine for good, after the user types how many items there are.</summary>
    [RelayCommand]
    public async Task DeleteQuarantineAsync()
    {
        if (_backend() is not { } b || Quarantined.Count == 0 || _main.Dialogs is not { } dialogs) return;
        var n = Quarantined.Count.ToString(CultureInfo.CurrentCulture);
        var typed = PromptViewModel.AskText(L.T("Delete for good"),
            L.F("{0} deleted items are kept for undo. They will be deleted for good and cannot be brought back. Type {0} to go on.", n), "",
            t => t.Trim() == n ? null : L.F("Type {0} to delete them for good.", n), okText: L.T("Delete for good"));
        if (!await dialogs.ShowPromptAsync(typed) || typed.Text.Trim() != n) return;
        try { b.DeleteQuarantine(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { _main.AddLog(x.Message); }
        LoadQuarantine(b);
    }

    /// <summary>A manual check: always says what it found.</summary>
    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        if (_backend() is not { } b) return;
        UpdateStatus = L.T("Checking for updates…");
        Show(b, await b.CheckAsync(manual: true), manual: true);
    }

    /// <summary>The quiet check at start (at most daily); the newer release, or null.</summary>
    public async Task<ReleaseInfo?> CheckAutomaticallyAsync()
    {
        if (_backend() is not { } b) return null;
        var r = await b.CheckAsync(manual: false);
        Show(b, r, manual: false);
        return r;
    }

    private void Show(IHelpBackend b, ReleaseInfo? r, bool manual)
    {
        OnPropertyChanged(nameof(LastChecked));
        _release = r;
        HasUpdate = r != null;
        CanUpdateHere = r != null && b.CanSelfUpdate;
        if (r != null) UpdateStatus = L.F("Version {0} is available.", r.Version.ToString(2));
        else if (manual) UpdateStatus = b.UpdateProblem ?? L.T("You have the latest version.");
    }

    /// <summary>Downloads, checks and installs the update, then the app restarts (on Mac: opens the release page).</summary>
    [RelayCommand]
    public async Task UpdateNowAsync()
    {
        if (_backend() is not { } b || _release is not { } r) return;
        if (!b.CanSelfUpdate)
        {
            b.Open("https://github.com/" + Updater.Repo + "/releases/latest");
            return;
        }
        UpdateStatus = L.T("Downloading the update…");
        var downloading = true;   // a late progress report must not cover the result
        var path = await b.DownloadAsync(r, new Progress<double>(f =>
        {
            if (downloading) UpdateStatus = L.F("Downloading the update… {0}%", (int)(f * 100));
        }));
        downloading = false;
        if (path == null)
        {
            UpdateStatus = b.UpdateProblem ?? L.T("The update could not be downloaded.");
            return;
        }
        if (!b.InstallUpdate(path, r.Version.ToString(2)))
        {
            UpdateStatus = b.UpdateProblem ?? L.T("The update installs when the running task or restore has finished. Try again then.");
            return;
        }
        _main.RequestExit();
    }

    [RelayCommand]
    private void Install()
    {
        if (_backend() is not { } b) return;
        try
        {
            b.Install();
            _main.AddLog(L.F("Installed in {0}.", L.LtrPath(b.InstallDir)));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            _main.AddLog(x.Message);
        }
        Load();
    }

    [RelayCommand]
    private void Uninstall() => _backend()?.StartUninstall();

    [RelayCommand]
    private void OpenLogFolder() => _backend()?.OpenLogFolder();

    [RelayCommand]
    private void OpenLicense()
    {
        if (_backend() is { LicenseFile: { } f } b) b.Open(f);
    }

    [RelayCommand]
    private void OpenNotice()
    {
        if (_backend() is { NoticeFile: { } f } b) b.Open(f);
    }
}
