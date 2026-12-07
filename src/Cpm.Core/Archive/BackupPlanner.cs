// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;

namespace Cpm.Core.Archive;

/// <summary>
/// Works out what a backup will contain (SPEC §8): the allow-list for the normal presets, everything but caches, logs,
/// programs, the VM and locks for a full copy. Everything left out is counted by rule. Also gathers the manifest's
/// profiles, projects and sessions, and the blockers and warnings the wizard shows before anything is written.
/// </summary>
public sealed class BackupPlanner
{
    private static readonly EnumerationOptions Walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private readonly UserRoots _r;
    private readonly RunningDetector _run;
    private readonly SessionIndex _index;
    private readonly IDriveFacts _drives;

    public BackupPlanner(UserRoots r, RunningDetector run, SessionIndex index, IDriveFacts drives)
    {
        _r = r;
        _run = run;
        _index = index;
        _drives = drives;
    }

    /// <summary>Data folders of profiles not being backed up and the app's own folder: the Cowork files folder may hold
    /// none of them either (their sign-in data or quarantined files would go in).</summary>
    public IReadOnlyList<string> OtherDataFolders { get; init; } = Array.Empty<string>();

    public BackupPlan Plan(BackupRequest req) => Plan(req, new CancelFlag());

    /// <summary>As above; the walk stops (OperationCanceledException) once <paramref name="c"/> is set.</summary>
    public BackupPlan Plan(BackupRequest req, CancelFlag c)
    {
        var files = new List<PlannedFile>();
        var excluded = new Dictionary<string, (int Count, long Bytes)>();
        var blockers = new List<string>();
        var warnings = new List<string>();
        var profiles = new List<ManifestProfile>();
        var projects = new List<ManifestProject>();
        var sessions = new List<ManifestSession>();
        var desktopSkipped = new List<string>();
        var foundChosen = false;
        var full = req.Preset == BackupPreset.FullCopyThisPc;
        if (full && string.IsNullOrEmpty(req.Password))
            blockers.Add(L.T("A full copy holds your sign-in, so it needs a password."));

        void Exclude(string rule, long bytes)
        {
            excluded.TryGetValue(rule, out var e);
            excluded[rule] = (e.Count + 1, e.Bytes + bytes);
        }

        foreach (var p in req.Profiles)
        {
            c.ThrowIfSet();
            var list = SafeBuild(p, c);
            var only = req.OnlySessionIds?.ToHashSet(StringComparer.Ordinal);
            var chosen = only == null ? list : list.Where(s => only.Contains(s.Id) || (s.CliSessionId != null && only.Contains(s.CliSessionId))).ToList();
            if (chosen.Count > 0) foundChosen = true;
            // Every transcript of a chosen session: a continued Code-tab session has earlier ones too.
            var transcriptIds = chosen.SelectMany(s => s.TranscriptIds is { Count: > 0 } ids ? ids
                    : s.TranscriptPath != null ? new[] { Path.GetFileNameWithoutExtension(s.TranscriptPath) } : Array.Empty<string>())
                .ToHashSet(StringComparer.Ordinal);
            var recordIds = chosen.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            if (only != null) recordIds.UnionWith(only);

            // Claude Code folder
            if (p.Paths.CodeConfig != null && Directory.Exists(p.Paths.CodeConfig))
                foreach (var (path, rel, size) in Files(p.Paths.CodeConfig, c))
                {
                    var rule = ExclusionRules.Exclude("codeConfig", rel, req.Preset, req.IncludeFileHistory);
                    if (rule == null && only != null && !SelectedTranscriptFile(rel, transcriptIds)) rule = ExclusionRules.NotSelected;
                    if (rule != null) { Exclude(rule, size); continue; }
                    files.Add(new PlannedFile(path, "codeConfig", rel, size, rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase), false, p.Id));
                }

            // Global state: only its projects map (a full copy takes the file whole when it lives outside the folder)
            var global = p.Paths.CodeGlobalState;
            if (global != null && File.Exists(global))
            {
                var inside = p.Paths.CodeConfig != null && global.StartsWith(p.Paths.CodeConfig.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                // A session backup takes none of it: the map holds every project's settings, and the whole file (a full
                // copy only) holds the sign-in. Never the whole file outside a full copy.
                if (only == null)
                {
                    if (!full) files.Add(new PlannedFile(global, "codeGlobalState", "projects.json", new FileInfo(global).Length, false, false, p.Id));
                    else if (!inside) files.Add(new PlannedFile(global, "codeGlobalState", Path.GetFileName(global), new FileInfo(global).Length, false, false, p.Id));
                }
            }

            // Desktop data: needs the profile closed
            var desktopFiles = new List<PlannedFile>();
            if (p.Paths.DesktopData != null && Directory.Exists(p.Paths.DesktopData))
                foreach (var (path, rel, size) in Files(p.Paths.DesktopData, c))
                {
                    var rule = ExclusionRules.Exclude("desktopData", rel, req.Preset, req.IncludeFileHistory);
                    if (rule == null && only != null && !SelectedDesktopFile(rel, recordIds)) rule = ExclusionRules.NotSelected;
                    if (rule != null) { Exclude(rule, size); continue; }
                    desktopFiles.Add(new PlannedFile(path, "desktopData", rel, size, false, true, p.Id));
                }
            if (desktopFiles.Count > 0)
            {
                var state = _run.GetState(p);
                if (req.SkipDesktopParts || (req.SkipDesktopFor?.Contains(p.Id, StringComparer.OrdinalIgnoreCase) ?? false))
                {
                    foreach (var f in desktopFiles) Exclude(L.T("app data skipped"), f.Size);
                    desktopSkipped.Add(p.Id);
                    warnings.Add(L.F("The app data of {0} (Code tab and Cowork sessions, desktop settings) is left out of this backup. Its Claude Code sessions and settings are in it.", p.DisplayName));
                }
                else
                {
                    if (state == RunState.Unknown)
                        blockers.Add(L.F("Could not check whether Claude ({0}) is closed. Check again, or back up without its app data.", p.DisplayName));
                    else if (state != RunState.Closed && state != RunState.CodeRunning)
                        blockers.Add(L.F("Close Claude ({0}) to back up its app data, or choose to back up only the Claude Code sessions.", p.DisplayName));
                    files.AddRange(desktopFiles);
                }
            }

            var account = AccountReader.Read(p);
            profiles.Add(new ManifestProfile(p.Id, p.DisplayName, p.Kind == ProfileKind.Main, p.Registered?.Color ?? ProfileColors.Default(p.Id),
                p.Registered?.Notes, account.Source == AccountSource.None ? null : new ManifestAccount(account.Email, account.OrgName, account.AccountId, account.OrgId),
                new ManifestRoots(p.Paths.DesktopData, p.Paths.CodeConfig, p.Paths.CodeGlobalState, req.IncludeCoworkFiles ? CoworkFolder(req.Profiles) : null),
                p.Paths.CodeConfig != null ? RetentionSettings.Read(p.Paths.CodeConfig).CleanupPeriodDays : Retention.Default.CleanupPeriodDays));
            foreach (var g in chosen.Where(s => !string.IsNullOrEmpty(s.Cwd)).GroupBy(s => s.Cwd!, StringComparer.OrdinalIgnoreCase))
                projects.Add(new ManifestProject(p.Id, g.Key, ProjectFolderName.Encode(g.Key), g.Count(), g.Sum(s => s.Bytes)));
            sessions.AddRange(chosen.Select(s => new ManifestSession(p.Id, s.Kind.ToString(), s.Id, s.CliSessionId, s.Cwd, s.Title, s.LastActivityUtc)));
        }

        // A session backup whose sessions are gone (Claude cleaned them up since the list was read) holds nothing to keep.
        if (req.OnlySessionIds != null && !foundChosen)
            blockers.Add(L.T("The chosen session was not found any more. Press F5 to see the sessions as they are now."));

        // The Cowork files folder is shared by all profiles: stored once. A Cowork folder that holds the home folder, a
        // profile's data or the backup folder would take sign-in data (and earlier backups) into the file: refused.
        // Inside it, sign-in and identity files never go in, at any depth.
        if (req.IncludeCoworkFiles && CoworkFolder(req.Profiles) is { } cowork && Directory.Exists(cowork))
        {
            var top = Full(cowork);
            bool Holds(string? inner) => inner != null && (Same(Full(inner), top) || Full(inner).StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (Holds(_r.Home) || Holds(req.DestinationFolder)
                || req.Profiles.Any(p => Holds(p.Paths.DesktopData) || Holds(p.Paths.CodeConfig) || Holds(p.Paths.CodeGlobalState))
                || OtherDataFolders.Any(Holds))
                blockers.Add(L.F("The Cowork files folder ({0}) also holds Claude's own data or the backup folder, so it cannot go in a backup. Leave Cowork files out, or give Cowork a folder of its own in Claude's settings.", cowork));
            else
                foreach (var (path, rel, size) in Files(cowork, c))
                {
                    if (CoworkNever(rel)) { Exclude("sign-in", size); continue; }
                    files.Add(new PlannedFile(path, "coworkFiles", rel, size, false, false, null));
                }
        }

        var bytes = files.Sum(f => f.Size);
        var (destBlockers, destWarnings) = DestinationCheck.Run(req.DestinationFolder, bytes, files.Count == 0 ? 0 : files.Max(f => f.Size), _drives);
        blockers.AddRange(destBlockers);
        warnings.AddRange(destWarnings);

        return new BackupPlan(files, excluded.Select(kv => new Exclusion(kv.Key, kv.Value.Count, kv.Value.Bytes)).ToList(), bytes,
            blockers, warnings, _r.Home, profiles, projects, sessions, desktopSkipped);
    }

    private IReadOnlyList<SessionInfo> SafeBuild(Profile p, CancelFlag c)
    {
        try { return _index.Build(p, AccountReader.Read(p), c); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<SessionInfo>(); }
    }

    // projects/<folder>/<id>.jsonl and projects/<folder>/<id>/** of the chosen sessions; nothing else of projects/.
    // Their file-history/<id>/** too, which the rules keep out unless the request includes the undo history.
    private static bool SelectedTranscriptFile(string rel, HashSet<string> ids)
    {
        var parts = rel.Split('/');
        if (parts.Length >= 3 && parts[0] == "file-history") return ids.Contains(parts[1]);
        if (parts.Length < 3 || parts[0] != "projects") return false;   // a session backup takes only the sessions
        var name = parts[2];
        return ids.Contains(parts.Length == 3 ? Path.GetFileNameWithoutExtension(name) : name);
    }

    // A session backup takes, of the app data, only what belongs to the chosen sessions: their records, their Cowork
    // folders and their side notes (other sessions' conversations stay out of a file made to keep or share one).
    private static bool SelectedDesktopFile(string rel, HashSet<string> ids)
    {
        var parts = rel.Split('/');
        if (parts[0].Equals("claude-code-sessions", StringComparison.OrdinalIgnoreCase))
        {
            // Only the chosen records: backlog, scheduled tasks and the archive index hold other sessions too.
            var name = parts[^1];
            return name.StartsWith("local_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                   && ids.Contains(Path.GetFileNameWithoutExtension(name));
        }
        if (parts[0].Equals("local-agent-mode-sessions", StringComparison.OrdinalIgnoreCase))
            return parts.Skip(1).Any(seg => ids.Contains(seg) || seg.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && ids.Contains(seg[..^5]));
        if (parts[0].Equals("side-session-notes", StringComparison.OrdinalIgnoreCase))
            return parts.Length > 2 && ids.Contains(parts[1]);
        return false;   // the desktop settings (MCP servers and their keys) and other app files are not the session's
    }

    private static IEnumerable<(string Path, string Rel, long Size)> Files(string root, CancelFlag c)
    {
        List<FileInfo> all;
        try { all = new DirectoryInfo(root).EnumerateFiles("*", Walk).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        var n = 0;
        foreach (var f in all)
        {
            if (++n % 256 == 0) c.ThrowIfSet();
            yield return (f.FullName, Path.GetRelativePath(root, f.FullName).Replace('\\', '/').Normalize(System.Text.NormalizationForm.FormC), f.Length);
        }
    }

    private string? CoworkFolder(IReadOnlyList<Profile> profiles) => CoworkPlace.Folder(profiles, _r.Home);

    private static string Full(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Names that are sign-in or identity data wherever they are: never in a backup, even inside the Cowork folder.
    private static readonly HashSet<string> SecretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".credentials.json", ".claude.json", "ant-did", "ant-device-registry.json", "ccd-ids.json", "buddy-tokens.json", "remote-control-state.json",
        "ssh-remote-server-state.json", "ccd-environment-config.json", "cowork-enabled-cli-ops.json", "mcp-needs-auth-cache.json",
    };

    private static bool CoworkNever(string rel)
    {
        var parts = rel.Split('/');
        var name = parts[^1];
        return SecretNames.Contains(name) || name.StartsWith(".claude.json.", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("host-creds-", StringComparison.OrdinalIgnoreCase)
               || parts.Any(x => x.Equals("ccd-session-secrets", StringComparison.OrdinalIgnoreCase) || x.Equals("plugin-mcp-auth", StringComparison.OrdinalIgnoreCase));
    }
}
