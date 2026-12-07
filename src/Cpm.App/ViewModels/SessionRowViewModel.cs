// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Sessions;

namespace Cpm.App.ViewModels;

/// <summary>A chip on a session row. IsWarning shows it in amber; the text always says what it means.</summary>
public sealed record SessionChip(string Text, bool IsWarning);

/// <summary>One row of the session list: cheap to make, so 5,000 rows load at once. Details are built on selection.</summary>
public sealed class SessionRowViewModel
{
    public SessionRowViewModel(SessionInfo info, string profileName, DateTime nowUtc)
    {
        Info = info;
        ProfileName = profileName;
        Title = string.IsNullOrWhiteSpace(info.Title) ? L.T("(untitled)") : info.Title!;
        Project = ProjectOf(info.Cwd);
        SubLine = Project.Length > 0 ? L.F("{0} · {1}", Project, profileName) : profileName;
        LastText = info.LastActivityUtc is { } t ? RelativeTime.Ago(t, nowUtc) : "";
        SizeText = info.Bytes > 0 ? L.Ltr(Fmt.Size(info.Bytes)) : "";
        RetentionChip = info.DeletesInDays is { } d ? L.P(d, "Claude deletes this in {0} day", "Claude deletes this in {0} days") : null;
        var chips = new List<SessionChip>();
        if (info.Archived) chips.Add(new SessionChip(L.T("Archived"), false));
        if (info.Hidden) chips.Add(new SessionChip(L.T("Hidden (signed in to another account)"), false));
        if (info.TranscriptMissing) chips.Add(new SessionChip(L.T("Transcript missing"), true));
        if (info.FolderMissing) chips.Add(new SessionChip(L.T("Folder missing"), true));
        if (RetentionChip != null) chips.Add(new SessionChip(RetentionChip, true));
        Chips = chips;
        SearchText = (Title + "\n" + info.Cwd + "\n" + info.TranscriptPath).ToLowerInvariant();
    }

    public SessionInfo Info { get; }
    public string ProfileName { get; }
    public string Title { get; }
    public string Project { get; }
    public string SubLine { get; }
    public string LastText { get; }
    public string SizeText { get; }
    public string? RetentionChip { get; }
    public IReadOnlyList<SessionChip> Chips { get; }
    public bool HasChips => Chips.Count > 0;

    /// <summary>Title, folder and transcript path, lower-cased, for the search box.</summary>
    public string SearchText { get; }

    public static string ProjectOf(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "";
        var trimmed = cwd.TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }
}
