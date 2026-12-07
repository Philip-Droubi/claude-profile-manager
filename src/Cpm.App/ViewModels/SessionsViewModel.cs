// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.App.Cli;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Sessions;

namespace Cpm.App.ViewModels;

/// <summary>The details panel of the selected session, with its actions.</summary>
public sealed partial class SessionDetailsViewModel : ObservableObject
{
    /// <summary>How many details panels were built (tests check that a long list builds none until a row is picked).</summary>
    public static int BuiltCount;

    public SessionDetailsViewModel(SessionRowViewModel row, SessionsViewModel owner)
    {
        Interlocked.Increment(ref BuiltCount);
        Row = row;
        var s = row.Info;
        IsDesktop = s.Kind != SessionKind.Cli;
        KindText = s.Kind switch
        {
            SessionKind.DesktopCode => L.T("Code tab session"),
            SessionKind.Cowork => L.T("Cowork session"),
            _ => L.T("Claude Code session (terminal)"),
        };
        Lines = new List<(string Label, string Value)>
        {
            (L.T("Profile"), row.ProfileName),
            (L.T("Type"), KindText),
            (L.T("Started"), s.CreatedUtc is { } c ? RelativeTime.Date(c) : "–"),
            (L.T("Last activity"), s.LastActivityUtc is { } l ? RelativeTime.Ago(l, owner.Now()) : "–"),
            (L.T("Model"), s.Model ?? "–"),
            (L.T("Folder"), s.Cwd != null ? L.Ltr(s.Cwd) : "–"),
            (L.T("Transcript"), s.TranscriptPath != null ? L.Ltr(s.TranscriptPath) : L.T("missing")),
            (L.T("Size"), row.SizeText.Length > 0 ? row.SizeText : "–"),
        }.Select(x => new DetailLine(x.Label, x.Value)).ToList();
        MainActionText = IsDesktop ? L.T("Open in Claude") : L.T("Resume in terminal");
        SecondaryActionText = L.T("Resume in terminal");
        MainActionCommand = new AsyncRelayCommand(() => IsDesktop ? owner.OpenInClaudeAsync(row) : owner.ResumeAsync(row));
        SecondaryActionCommand = new AsyncRelayCommand(() => owner.ResumeAsync(row), () => s.TranscriptPath != null);
        OpenFolderCommand = new RelayCommand(() => owner.OpenFolder(row), () => SessionsViewModel.StoredFile(s) != null);
        DeleteCommand = new AsyncRelayCommand(() => owner.DeleteAsync(row), () => owner.CanDelete);
        BackUpCommand = new AsyncRelayCommand(() => owner.BackUpAsync(row), () => owner.CanBackUp);
        SaveMarkdownCommand = new AsyncRelayCommand(() => owner.SaveMarkdownAsync(row), () => s.TranscriptPath != null);
    }

    public SessionRowViewModel Row { get; }
    public bool IsDesktop { get; }
    public bool ShowSecondary => IsDesktop;
    public string KindText { get; }
    public IReadOnlyList<DetailLine> Lines { get; }
    public string MainActionText { get; }
    public string SecondaryActionText { get; }
    public IAsyncRelayCommand MainActionCommand { get; }
    public IAsyncRelayCommand SecondaryActionCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }
    public IAsyncRelayCommand BackUpCommand { get; }
    public IAsyncRelayCommand SaveMarkdownCommand { get; }
    [ObservableProperty] public partial string? Notice { get; set; }
}

public sealed record DetailLine(string Label, string Value);

/// <summary>
/// The Sessions tab (SPEC S1–S6): every session of every profile, filtered by profile, project, type and a search,
/// sorted by last activity, size or title. Chat conversations live in the user's Claude account online; the note at
/// the top links to the official export.
/// </summary>
public sealed partial class SessionsViewModel : ObservableObject
{
    public const string ExportUrl = "https://support.claude.com/en/articles/9450526-export-your-claude-data";
    private readonly AppServices? _s;
    private readonly MainViewModel _owner;
    private List<SessionRowViewModel> _all = new();
    private bool _loading;

    public SessionsViewModel(AppServices? services, MainViewModel owner, Func<DateTime>? utcNow = null)
    {
        _s = services;
        _owner = owner;
        Now = utcNow ?? services?.UtcNow ?? (() => DateTime.UtcNow);
        TypeChoices.Add(new CopyChoice(null, L.T("All types")));
        TypeChoices.Add(new CopyChoice(nameof(SessionKind.DesktopCode), L.T("Code tab")));
        TypeChoices.Add(new CopyChoice(nameof(SessionKind.Cli), L.T("Terminal (CLI)")));
        TypeChoices.Add(new CopyChoice(nameof(SessionKind.Cowork), L.T("Cowork")));
        SortChoices.Add(new CopyChoice("activity", L.T("Last activity")));
        SortChoices.Add(new CopyChoice("size", L.T("Size")));
        SortChoices.Add(new CopyChoice("title", L.T("Title")));
        TypeFilter = TypeChoices[0];
        SortChoice = SortChoices[0];
        OpenExportCommand = new RelayCommand(() => ExportLinkRequested?.Invoke(this, ExportUrl));
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CanWrite)) {
                Details?.BackUpCommand.NotifyCanExecuteChanged();
                Details?.DeleteCommand.NotifyCanExecuteChanged();
            }
        };
        SetSessions(Array.Empty<(SessionInfo, string)>());
    }

    public Func<DateTime> Now { get; }
    public ObservableCollection<CopyChoice> ProfileChoices { get; } = new();
    public ObservableCollection<CopyChoice> ProjectChoices { get; } = new();
    public ObservableCollection<CopyChoice> TypeChoices { get; } = new();
    public ObservableCollection<CopyChoice> SortChoices { get; } = new();
    public IRelayCommand OpenExportCommand { get; }

    /// <summary>The view opens the official export page in the browser.</summary>
    public event EventHandler<string>? ExportLinkRequested;

    [ObservableProperty] public partial IReadOnlyList<SessionRowViewModel> Visible { get; private set; } = Array.Empty<SessionRowViewModel>();
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial CopyChoice? ProfileFilter { get; set; }
    [ObservableProperty] public partial CopyChoice? ProjectFilter { get; set; }
    [ObservableProperty] public partial CopyChoice? TypeFilter { get; set; }
    [ObservableProperty] public partial CopyChoice? SortChoice { get; set; }
    [ObservableProperty] public partial SessionRowViewModel? Selected { get; set; }
    [ObservableProperty] public partial SessionDetailsViewModel? Details { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string CountText { get; private set; } = "";

    public bool HasDetails => Details != null;
    public bool NoDetails => Details == null;
    public bool IsLoaded { get; private set; }

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnProfileFilterChanged(CopyChoice? value) => Apply();
    partial void OnProjectFilterChanged(CopyChoice? value) => Apply();
    partial void OnTypeFilterChanged(CopyChoice? value) => Apply();
    partial void OnSortChoiceChanged(CopyChoice? value) => Apply();

    partial void OnSelectedChanged(SessionRowViewModel? value)
    {
        Details = value == null ? null : new SessionDetailsViewModel(value, this);
        OnPropertyChanged(nameof(HasDetails));
        OnPropertyChanged(nameof(NoDetails));
    }

    /// <summary>Finds every profile's sessions in the background (after the profiles are known).</summary>
    public async Task LoadAsync()
    {
        if (_s == null || _loading) return;
        _loading = true;
        IsLoading = true;
        try
        {
            if (_owner.Profiles.Last == null) await _owner.Profiles.LoadAsync();
            var d = _owner.Profiles.Last;
            if (d == null) return;
            var s = _s;
            var rows = await Task.Run(() =>
            {
                var index = new SessionIndex(s.Roots, s.UtcNow);
                var list = new List<(SessionInfo, string)>();
                foreach (var p in d.Profiles)
                {
                    try { list.AddRange(index.Build(p, AccountReader.Read(p), new CancelFlag()).Select(x => (x, p.DisplayName))); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                return list;
            });
            SetSessions(rows);
            IsLoaded = true;
        }
        finally
        {
            _loading = false;
            IsLoading = false;
        }
    }

    public void SetSessions(IEnumerable<(SessionInfo Info, string ProfileName)> rows)
    {
        var now = Now();
        _all = rows.Select(r => new SessionRowViewModel(r.Info, r.ProfileName, now)).ToList();
        ProfileChoices.Clear();
        ProfileChoices.Add(new CopyChoice(null, L.T("All profiles")));
        foreach (var p in _all.GroupBy(r => r.Info.ProfileId).Select(g => new CopyChoice(g.Key, g.First().ProfileName)))
            ProfileChoices.Add(p);
        ProjectChoices.Clear();
        ProjectChoices.Add(new CopyChoice(null, L.T("All projects")));
        foreach (var name in _all.Select(r => r.Project).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            ProjectChoices.Add(new CopyChoice(name, name));
        ProfileFilter = ProfileChoices[0];
        ProjectFilter = ProjectChoices[0];
        Apply();
    }

    private void Apply()
    {
        IEnumerable<SessionRowViewModel> q = _all;
        if (ProfileFilter?.Id is { } pid) q = q.Where(r => r.Info.ProfileId == pid);
        if (ProjectFilter?.Id is { } proj) q = q.Where(r => string.Equals(r.Project, proj, StringComparison.OrdinalIgnoreCase));
        if (TypeFilter?.Id is { } kind) q = q.Where(r => r.Info.Kind.ToString() == kind);
        var search = SearchText?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(search)) q = q.Where(r => r.SearchText.Contains(search, StringComparison.Ordinal));
        q = SortChoice?.Id switch
        {
            "size" => q.OrderByDescending(r => r.Info.Bytes),
            "title" => q.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderByDescending(r => r.Info.LastActivityUtc ?? DateTime.MinValue),
        };
        Visible = q.ToList();
        CountText = L.P(Visible.Count, "{0} session", "{0} sessions");
        if (Selected != null && !Visible.Contains(Selected)) Selected = null;
    }

    // ------------------------------------------------------------------ actions

    private Profile? ProfileOf(SessionRowViewModel row) =>
        _owner.Profiles.Last?.Profiles.FirstOrDefault(p => p.Id == row.Info.ProfileId);

    public Task OpenInClaudeAsync(SessionRowViewModel row)
    {
        if (_s == null) return Task.CompletedTask;
        string? error = null;
        LaunchCommand.Run(row.Info.ProfileId, _s.Roots, _s.Platform, m => error = m);
        var note = error ?? L.T("In the Code tab, type /resume to open this session.");
        if (Details != null) Details.Notice = note;
        _owner.AddLog(note);
        return Task.CompletedTask;
    }

    public async Task ResumeAsync(SessionRowViewModel row)
    {
        var p = ProfileOf(row);
        if (_s == null || p == null) return;
        var run = new RunningDetector(_s.Platform, _owner.Profiles.Last?.Layout.MainDesktopData);
        var blocked = await Task.Run(() => ResumeCommand.BlockedReason(row.Info, p, run));
        if (blocked != null)
        {
            if (Details != null) Details.Notice = blocked;
            return;
        }
        var term = new TerminalLauncher(_s.Platform, _owner.Profiles.Last?.Layout.MainDesktopData);
        if (term.SignInState(p) == CliSignInState.NotSignedIn && _owner.Dialogs != null)
        {
            var account = AccountReader.Read(p).Email ?? p.DisplayName;
            var ok = await _owner.Dialogs.ShowPromptAsync(PromptViewModel.Confirm(L.T("Resume in terminal"),
                L.F("Claude Code in a terminal needs its own sign-in once. Sign in with the same account as this profile ({0}).", account),
                L.T("Open terminal")));
            if (!ok) return;
        }
        var (folder, command) = ResumeCommand.For(row.Info, _s.Roots.Home);
        try
        {
            term.Open(p, folder, command);
            _owner.AddLog(L.F("Resumed \"{0}\" in a terminal.", row.Title));
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (Details != null) Details.Notice = e.Message;
        }
    }

    /// <summary>Back up for the selected session: only that session, with the settings, into the backup folder.</summary>
    public bool CanDelete => _owner.CanWrite && _s != null;
    internal async Task DeleteAsync(SessionRowViewModel row)
    {
        await _owner.DeleteItemAsync(row.Title, (backend, cancel) => backend.DeleteSession(row.Info, cancel));
        await LoadAsync();
        if (_owner.Backup.IsLoaded) await _owner.Backup.LoadAsync();
    }

    public bool CanBackUp => _owner.CanWrite;

    public async Task BackUpAsync(SessionRowViewModel row)
    {
        // A Code-tab or Cowork session's record is in the app data, which needs its profile closed.
        var r = await _owner.Backup.QuickBackUpAsync(new[] { row.Info.ProfileId }, new[] { row.Info.Id }, L.F("the session \"{0}\"", row.Title),
            needsAppData: row.Info.Kind != SessionKind.Cli);
        if (Details == null || Details.Row != row) return;
        if (r.Error != null) Details.Notice = r.Error;
        else if (r.Made) Details.Notice = L.F("Backed up to {0}", L.Ltr(r.ArchivePath ?? ""));
    }

    internal static string? StoredFile(SessionInfo session)
    {
        if (File.Exists(session.TranscriptPath)) return session.TranscriptPath;
        if (File.Exists(session.RecordPath)) return session.RecordPath;
        return session.TranscriptPaths.FirstOrDefault(File.Exists);
    }

    public void OpenFolder(SessionRowViewModel row)
    {
        if (_s != null && StoredFile(row.Info) is { } path) _s.Platform.OpenFolder(path);
    }

    public async Task SaveMarkdownAsync(SessionRowViewModel row)
    {
        if (_s == null || row.Info.TranscriptPath == null || _owner.Dialogs == null) return;
        var name = string.Concat(row.Title.Split(Path.GetInvalidFileNameChars())).Trim();
        var path = await _owner.Dialogs.PickSaveFileAsync(L.T("Save as Markdown"), (name.Length > 0 ? name[..Math.Min(60, name.Length)] : "session") + ".md", "md");
        if (path == null) return;
        var transcript = row.Info.TranscriptPath;
        var roots = _s.Roots;
        try
        {
            await Task.Run(() =>
            {
                using var fs = File.Create(path);
                MarkdownExport.Write(transcript, fs, maskHome: false, roots);
            });
            if (Details != null) Details.Notice = L.F("Saved {0}", L.Ltr(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (Details != null) Details.Notice = e.Message;
        }
    }
}
