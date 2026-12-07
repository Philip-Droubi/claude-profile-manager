// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Remap;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Restore;

/// <summary>Thrown by the test hook to stop a restore the way a crash would: nothing is cleaned up.</summary>
internal sealed class SimulatedCrashException : Exception
{
    public SimulatedCrashException(int step) : base("Simulated crash after step " + step) { }
}

/// <summary>
/// Restores a .cpm backup (SPEC B4, R4, R5, R7, R9, R13). Each chosen profile goes through nine steps:
/// 1 verify the whole archive; 2 extract into staging (paths rewritten, project folders renamed to their new cwd,
/// records put under this PC's account folder); 3 for a foreign backup, take out every setting that runs programs and
/// was not ticked; 4 plan every move and write it to the journal; 5 check again that the target is closed; 6 commit
/// (moves only: an existing file is set aside before a new one takes its place, a replaced profile's folders go to the
/// automatic backups first); 7 merge the index files, this PC winning on the same key; 8 retention; 9 done.
/// A crash at any point leaves a journal: Finish or Undo completes it at the next start.
/// </summary>
public sealed class RestoreEngine
{
    private const string DesktopKey = "desktopData", ConfigKey = "codeConfig", GlobalKey = "codeGlobalState", CoworkKey = "coworkFiles";
    private const string Partial = ".cpm-partial";
    private const string DisabledProjects = "projects.json.restored-disabled.json";

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, MaxDepth = 2048 };
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    private static readonly Regex IdFolder = new("^[A-Za-z0-9-]{1,100}$");
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly UserRoots _r;
    private readonly AppPaths _app;
    private readonly IPlatform _p;
    private readonly PathGuard _g;
    private readonly ProfileRegistry _reg;
    private readonly RunningDetector _run;
    private readonly Quarantine _q;

    public RestoreEngine(UserRoots r, AppPaths app, IPlatform p, PathGuard g, ProfileRegistry reg, RunningDetector run, Quarantine q)
    {
        _r = r;
        _app = app;
        _p = p;
        _g = g;
        _reg = reg;
        _run = run;
        _q = q;
    }

    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    /// <summary>Test hook: called after each step with its number; true stops the restore there, like a crash.</summary>
    internal Func<int, bool>? CrashAfterStep { get; set; }

    /// <summary>Test hook: true when two paths are on the same volume (moves across volumes copy instead).</summary>
    internal Func<string, string, bool>? SameVolumeOverride { get; set; }

    /// <summary>Test hook: called at named points (event, path) so a test can fail or crash there.</summary>
    internal Action<string, string>? Probe { get; set; }

    private void Fire(string ev, string path) => Probe?.Invoke(ev, path);

    /// <summary>A .json file bigger than this is restored as it is: JsonPathRewriter reads a whole .json at once (R10).</summary>
    internal long RewriteLimitBytes { get; set; } = 64L << 20;

    private sealed record Target(string Id, string DisplayName, RestoreTarget Kind, string? Desktop, string? Config, string? Global, Profile? Existing);

    /// <param name="ProjectsOnly">A whole .claude.json of which only its "projects" map is restored.</param>
    private sealed record Entry(ManifestFile File, string Key, string Rel, bool ProjectsOnly = false);

    private sealed record Prepared(ManifestProfile Source, List<Entry> Entries, string? Cowork, List<string> Refused);

    private sealed class NoProgress : IProgressSink
    {
        public void Report(JobProgress p) { }
    }

    // ================================================================== preview

    public RestorePreview Preview(RestoreRequest req)
    {
        var blockers = new List<string>();
        try
        {
            using var reader = ArchiveReader.Open(req.ArchivePath, req.Password);
            var m = reader.Manifest;
            var foreign = IsForeign(m);
            var d = Discover();
            var targets = Targets(m, req, d, blockers);
            var folders = new List<(string Project, bool Found)>();
            var running = new List<RunningSetting>();
            var conflicts = new List<string>();
            var old = 0;
            long bytes = 0;
            var first = true;
            foreach (var (pid, t) in targets)
            {
                var prep = Prepare(m, pid, t, req.Map, foreign, first, d);
                first = false;
                foreach (var proj in m.Projects.Where(x => Same(x.Profile, prep.Source.Id)))
                {
                    var cwd = req.Map.Map(proj.Cwd) ?? proj.Cwd;
                    if (!folders.Any(f => Same(f.Project, cwd))) folders.Add((cwd, Directory.Exists(cwd)));
                }
                old += OldSessions(m, prep.Source, t, out _);
                bytes += prep.Entries.Sum(e => e.File.Size);
                if (t.Kind == RestoreTarget.AddTo) conflicts.AddRange(PreviewConflicts(reader, prep, req.Map, t, foreign ? AllowedFor(req, prep) : null));
                // A tick names the profile and the exact value, so it never keeps another profile's or another value's item.
                if (foreign) running.AddRange(FindRunning(reader, prep, req.Map).Select(r => r with { Tick = prep.Source.Id + "/" + r.Tick }));
            }
            return new RestorePreview(blockers, folders, old, running, conflicts, bytes, foreign);
        }
        catch (Exception e) when (IsExpected(e))
        {
            blockers.Add(e.Message);
            return new RestorePreview(blockers, Array.Empty<(string, bool)>(), 0, Array.Empty<RunningSetting>(), Array.Empty<string>(), 0, false);
        }
    }

    // The running settings a foreign backup holds, read from the same rewritten text the restore would stage, so the
    // ticks the user makes are the ticks the filter sees.
    private IReadOnlyList<RunningSetting> FindRunning(ArchiveReader reader, Prepared prep, PathMap map)
    {
        var temp = Path.Combine(_app.StagingDir, "preview-" + Guid.NewGuid().ToString("N"));
        try
        {
            Extract(reader, prep, map, temp, new CancelFlag(), new NoProgress(), IsRunningFile, durable: false);
            return Directory.Exists(temp) ? RunningSettingsFilter.Find(temp) : Array.Empty<RunningSetting>();
        }
        finally
        {
            DeleteOwn(temp);
        }
    }

    private static bool IsRunningFile(Entry e) =>
        (e.Key == ConfigKey && (Same(e.Rel, "settings.json") || new[] { "hooks/", "plugins/", "skills/", "agents/", "commands/" }
            .Any(f => e.Rel.StartsWith(f, StringComparison.OrdinalIgnoreCase))))
        || (e.Key == DesktopKey && (Same(e.Rel, "claude_desktop_config.json") || Same(e.Rel, "git-worktrees.json")
            || ((e.Rel.StartsWith("claude-code-sessions/", StringComparison.OrdinalIgnoreCase) || e.Rel.StartsWith("local-agent-mode-sessions/", StringComparison.OrdinalIgnoreCase))
                && e.Rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && (Path.GetFileName(e.Rel).StartsWith("local_", StringComparison.OrdinalIgnoreCase) || Same(Path.GetFileName(e.Rel), "scheduled-tasks.json")))))
        || (e.Key == GlobalKey && Same(e.Rel, "projects.json"))
        || (e.Key == CoworkKey && RunningSettingsFilter.CoworkKind(e.Rel) != null);

    // Files on both sides that differ once rewritten exactly as the restore would write them. A file this PC only
    // continued (the backup's copy is its beginning) is kept without asking, so it is not listed.
    private IReadOnlyList<string> PreviewConflicts(ArchiveReader reader, Prepared prep, PathMap map, Target t, IReadOnlySet<string>? filter)
    {
        string? Live(Entry e) => MergeKind(e.Key, e.Rel) != null ? null : LivePath(t.Desktop, t.Config, t.Global, prep.Cowork, e.Key, e.Rel);
        bool Overlaps(Entry e) => Live(e) is { } live && File.Exists(live);
        var overlapping = prep.Entries.Where(Overlaps).ToList();
        if (overlapping.Count == 0) return Array.Empty<string>();
        var temp = Path.Combine(_app.StagingDir, "preview-" + Guid.NewGuid().ToString("N"));
        try
        {
            Extract(reader, prep, map, temp, new CancelFlag(), new NoProgress(), Overlaps, durable: false);
            if (filter != null && Directory.Exists(temp)) RunningSettingsFilter.Apply(temp, filter);   // as the restore would leave them
            var list = new List<string>();
            foreach (var e in overlapping)
            {
                var staged = Path.Combine(temp, e.Key, e.Rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(staged) && Classify(Live(e)!, staged) == ConflictKind.Different) list.Add(e.Key + "/" + e.Rel);
            }
            return list;
        }
        finally
        {
            DeleteOwn(temp);
        }
    }

    // The ticks for one profile's items, without the "<profile>/" each tick starts with.
    private static IReadOnlySet<string> AllowedFor(RestoreRequest req, Prepared prep)
    {
        var prefix = prep.Source.Id + "/";
        return req.AllowedRunningSettings.Where(x => x.StartsWith(prefix, StringComparison.Ordinal)).Select(x => x[prefix.Length..]).ToHashSet(StringComparer.Ordinal);
    }

    private int OldSessions(Manifest m, ManifestProfile source, Target t, out int oldestDays)
    {
        var days = t.Kind == RestoreTarget.AddTo && t.Config != null ? RetentionSettings.Read(t.Config).CleanupPeriodDays : source.RetentionDays;
        if (days <= 0) days = Retention.Default.CleanupPeriodDays;
        var now = Clock();
        var ages = m.Sessions.Where(s => Same(s.Profile, source.Id) && s.LastActivityUtc != null)
            .Select(s => (now - s.LastActivityUtc!.Value.ToUniversalTime()).TotalDays).ToList();
        oldestDays = ages.Count == 0 ? 0 : (int)Math.Ceiling(Math.Max(0, ages.Max()));
        return ages.Count(a => a > days);
    }

    // ================================================================== targets

    private List<(string Pid, Target T)> Targets(Manifest m, RestoreRequest req, DiscoveryResult d, List<string> blockers)
    {
        var list = new List<(string, Target)>();
        if (d.Layout.SafeMode)
        {
            // R11: a Claude layout this app does not know is only read, never written.
            blockers.Add(d.Layout.Reason ?? L.T("This app does not know how Claude keeps its files on this PC, so it changes nothing."));
            return list;
        }
        if (req.PerProfile.Count == 0) blockers.Add(L.T("Choose at least one profile to restore."));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, choice) in req.PerProfile)
        {
            var t = ResolveTarget(m, pid, choice, d, blockers);
            if (t == null) continue;
            if (!seen.Add(t.Id))
            {
                blockers.Add(L.F("Two profiles of the backup would go into {0}. Choose another target for one of them.", t.DisplayName));
                continue;
            }
            list.Add((pid, t));
        }
        return list;
    }

    private Target? ResolveTarget(Manifest m, string pid, RestoreChoice choice, DiscoveryResult d, List<string> blockers)
    {
        var source = m.Profiles.FirstOrDefault(x => Same(x.Id, pid));
        if (source == null)
        {
            blockers.Add(L.F("The backup holds no profile named {0}.", pid));
            return null;
        }
        var id = choice.TargetProfileId ?? "";
        if (choice.Target == RestoreTarget.NewProfile)
        {
            var name = string.IsNullOrWhiteSpace(choice.NewDisplayName) ? source.DisplayName : choice.NewDisplayName!;
            var problem = SlugRules.ValidateName(name);
            if (problem != null)
            {
                blockers.Add(problem);
                return null;
            }
            if (id.Length == 0 || SlugRules.ToSlug(id) != id || SlugRules.IsReserved(id) || Same(id, Profile.MainId))
            {
                blockers.Add(L.T("This profile name cannot be used. Choose another one."));
                return null;
            }
            if (RestoreJournal.IsBusy(_app.JournalDir, id))
            {
                blockers.Add(L.F("A restore into {0} has not finished. Finish or undo it first.", name));
                return null;
            }
            var data = Path.Combine(_r.RoamingAppData, "Claude-" + id);
            var config = Path.Combine(_r.Home, ".claude-" + id);
            var pfn = _p.Os == OsKind.Windows ? _p.DetectClaude().PackageFamily : null;
            var twin = pfn == null ? null : Path.Combine(_r.LocalAppData, "Packages", pfn, "LocalCache", "Roaming", "Claude-" + id);
            if (d.Profiles.Any(x => Same(x.Id, id) || Same(x.DisplayName, name)) || _reg.Find(id) != null
                || Directory.Exists(data) || Directory.Exists(config) || (twin != null && Directory.Exists(twin)))
            {
                blockers.Add(L.T("A profile with this name already exists."));
                return null;
            }
            return new Target(id, name, RestoreTarget.NewProfile, data, config, Path.Combine(config, ".claude.json"), null);
        }

        var replaceMain = L.T("The main profile cannot be replaced, because Claude's main folder must never be moved. Choose \"Add to\" instead.");
        var isMain = Same(id, Profile.MainId);
        if (choice.Target == RestoreTarget.Replace && isMain)
        {
            blockers.Add(replaceMain);
            return null;
        }
        if (isMain && d.Layout.Kind == LayoutKind.InstalledNotStarted)
        {
            blockers.Add(L.T("Open Claude once, then close it, so it can create its own folder."));
            return null;
        }
        var p = d.Profiles.FirstOrDefault(x => Same(x.Id, id));
        if (p == null)
        {
            blockers.Add(L.F("The profile {0} was not found on this PC.", id));
            return null;
        }
        if (choice.Target == RestoreTarget.Replace && p.Kind == ProfileKind.Main)
        {
            blockers.Add(replaceMain);
            return null;
        }
        if (_run.GetState(p) != RunState.Closed) blockers.Add(L.F("Close Claude and Claude Code in {0} first, then try again.", p.DisplayName));
        if (RestoreJournal.IsBusy(_app.JournalDir, p.Id)) blockers.Add(L.F("A restore into {0} has not finished. Finish or undo it first.", p.DisplayName));
        return new Target(p.Id, p.DisplayName, choice.Target, p.Paths.DesktopData, p.Paths.CodeConfig, p.Paths.CodeGlobalState, p);
    }

    // ================================================================== what goes where

    private Prepared Prepare(Manifest m, string pid, Target t, PathMap map, bool foreign, bool withShared, DiscoveryResult d)
    {
        var source = m.Profiles.First(x => Same(x.Id, pid));
        var fullCopy = !foreign && m.Preset == nameof(BackupPreset.FullCopyThisPc) && t.Kind != RestoreTarget.AddTo && Same(t.Id, source.Id);

        // Paths into the old profile's folders now point into the target's; each project folder follows its new cwd.
        MapRoot(map, source.Roots.DesktopData, t.Desktop);
        MapRoot(map, source.Roots.CodeConfig, t.Config);
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proj in m.Projects.Where(x => Same(x.Profile, source.Id)))
        {
            var newCwd = map.Map(proj.Cwd);
            if (newCwd == null) continue;
            var folder = ProjectFolderName.Encode(newCwd);
            if (folder == proj.Folder || folders.ContainsKey(proj.Folder)) continue;
            folders[proj.Folder] = folder;
            if (source.Roots.CodeConfig != null && t.Config != null)
                try { map.AddProjectFolderRename(source.Roots.CodeConfig, proj.Folder, t.Config, folder); }
                catch (ArgumentException) { /* a non-Windows folder: its paths stay as they are */ }
        }

        // Records of the profile's own account go under this PC's account folder, so the target's Claude lists them.
        // Records of any other account keep their folder (and their index files stay theirs).
        var own = "profiles/" + source.Id + "/";
        (string Account, string Org)? account = null;
        if (t.Existing != null)
        {
            var a = AccountReader.Read(t.Existing);
            if (a.AccountId is { } ai && a.OrgId is { } oi && IdFolder.IsMatch(ai) && IdFolder.IsMatch(oi)) account = (ai, oi);
        }
        var pairs = m.Files.Where(f => f.Path.StartsWith(own, StringComparison.Ordinal) && f.Root == DesktopKey)
            .Select(f => f.Rel.Split('/')).Where(s => s.Length >= 4 && s[0] == "claude-code-sessions")
            .Select(s => (Account: s[1], Org: s[2])).Distinct().ToList();
        (string Account, string Org)? sourcePair = null;
        if (source.Account is { AccountId: { } sa, OrgId: { } so }) sourcePair = (sa, so);
        else if (pairs.Count == 1) sourcePair = pairs[0];
        // When the target's account is already another folder of the backup, moving the own folder onto it would put two
        // sets of index files in one place: then every folder keeps its name.
        if (account != null && sourcePair != null
            && pairs.Any(p => !(Same(p.Account, sourcePair.Value.Account) && Same(p.Org, sourcePair.Value.Org))
                              && Same(p.Account, account.Value.Account) && Same(p.Org, account.Value.Org)))
            account = null;

        // The Cowork folder is this PC's own (from its Claude settings), never a place the backup names.
        string? cowork = null;
        if (withShared)
        {
            var mine = (t.Existing != null ? new[] { t.Existing } : Array.Empty<Profile>()).Concat(d.Profiles);
            var folder = CoworkPlace.Folder(mine, _r.Home);
            if (Path.IsPathFullyQualified(folder)) cowork = folder;
        }

        var hasProjectsMap = m.Files.Any(f => f.Path == own + GlobalKey + "/projects.json");
        var entries = new List<Entry>();
        var refused = new List<string>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string OneSpelling(string key, string rel)
        {
            // Windows keeps one folder for "DOCS" and "Docs": the first spelling listed is used for every file in it.
            var seg = rel.Split('/');
            var prefix = key;
            for (var k = 0; k < seg.Length - 1; k++)
            {
                var path = prefix + "/" + seg[k];
                if (spelling.TryGetValue(path, out var first)) seg[k] = first;
                else spelling[path] = seg[k];
                prefix += "/" + seg[k];
            }
            return string.Join('/', seg);
        }
        void Add(Entry e)
        {
            e = e with { Rel = OneSpelling(e.Key, e.Rel) };
            // Windows sees "Settings.json" and "settings.json" as one file: the first one listed is the only one restored.
            if (taken.Add(e.Key + "/" + e.Rel)) entries.Add(e);
            else refused.Add(e.File.Root + "/" + e.File.Rel + ": " + L.T("two files of the backup go to the same place"));
        }
        foreach (var f in m.Files)
        {
            var shared = f.Path.StartsWith("shared/", StringComparison.Ordinal);
            if (shared ? !withShared : !f.Path.StartsWith(own, StringComparison.Ordinal)) continue;
            CheckEntry(f, source.Id, shared);
            if (!Writable(f.Rel))
            {
                refused.Add(f.Root + "/" + f.Rel + ": " + L.T("a name Windows cannot use"));
                continue;
            }
            if (shared && cowork == null)
            {
                refused.Add(f.Root + "/" + f.Rel + ": " + L.T("the Cowork folder has no place on this PC"));
                continue;
            }
            var refusal = RestoreEntryRules.Refusal(f.Root, f.Rel, fullCopy);
            if (refusal != null)
            {
                // A whole .claude.json from a full copy that may not come back whole still brings its projects map.
                if (f.Rel == ".claude.json" && f.Root is ConfigKey or GlobalKey && !hasProjectsMap)
                {
                    hasProjectsMap = true;
                    Add(new Entry(f, GlobalKey, "projects.json", ProjectsOnly: true));
                    continue;
                }
                refused.Add(f.Root + "/" + f.Rel + ": " + refusal);
                continue;
            }
            var seg = f.Rel.Split('/');
            if (f.Root == ConfigKey && seg.Length > 2 && seg[0] == "projects" && folders.TryGetValue(seg[1], out var renamed))
                seg[1] = renamed;
            else if (f.Root == DesktopKey && account != null && sourcePair != null && seg.Length >= 4 && seg[0] == "claude-code-sessions"
                     && Same(seg[1], sourcePair.Value.Account) && Same(seg[2], sourcePair.Value.Org))
                (seg[1], seg[2]) = account.Value;
            Add(new Entry(f, f.Root, string.Join('/', seg)));
        }
        return new Prepared(source, entries, cowork, refused);
    }

    private static void MapRoot(PathMap map, string? from, string? to)
    {
        if (from == null || to == null || Same(from.TrimEnd('\\', '/'), to.TrimEnd('\\', '/'))) return;
        try { map.Add(from, to); }
        catch (ArgumentException) { /* a non-Windows root: nothing to map in this version */ }
    }

    // An entry must sit where its manifest line says, under a known root, with a name that stays inside that root.
    private static void CheckEntry(ManifestFile f, string pid, bool shared)
    {
        var expected = shared ? "shared/" + CoworkKey + "/" + f.Rel : "profiles/" + pid + "/" + f.Root + "/" + f.Rel;
        var root = shared ? f.Root == CoworkKey : f.Root is DesktopKey or ConfigKey or GlobalKey;
        if (!root || f.Path != expected || !Contained(f.Rel))
            throw new DamagedArchiveException(L.F("The backup holds an unsafe file name ({0}). It is damaged or was made to cause harm, so it is not opened.", f.Path));
    }

    private static bool Contained(string rel) =>
        rel.Length > 0 && rel.Length <= 2000 && !rel.Contains('\\') && !rel.Contains(':') && !rel.StartsWith('/') && !Path.IsPathRooted(rel)
        && rel.Split('/').All(s => s.Length > 0 && s != "." && s != "..");

    // Names Windows cannot create (or would quietly change): left out one by one, the rest is restored.
    private static bool Writable(string rel) =>
        rel.Split('/').All(s => !s.EndsWith('.') && !s.EndsWith(' ') && s.IndexOfAny("\"<>|*?".ToCharArray()) < 0 && !s.Any(char.IsControl)
                                && !DeviceNames.Contains(s.Split('.')[0].TrimEnd()) && !ShortName.IsMatch(s));

    // "CLAUDE~1": a short name Windows may resolve to an existing folder of another name (".claude").
    private static readonly Regex ShortName = new("~[0-9]", RegexOptions.CultureInvariant);

    private static string? KeysUnder(string key, string rel) => (key, rel) switch
    {
        (GlobalKey, "projects.json") => "",
        (GlobalKey or ConfigKey, ".claude.json") => "projects",
        (DesktopKey, "git-worktrees.json") => "originUrls",
        _ => null,
    };

    /// <summary>The per-profile index files that are merged, never replaced (null for every other file).</summary>
    private static string? MergeKind(string key, string rel)
    {
        if (key == GlobalKey) return rel == "projects.json" ? "projects" : null;
        if (key != DesktopKey) return null;
        if (rel == "git-worktrees.json") return "worktrees";
        var seg = rel.Split('/');
        if (seg.Length == 4 && seg[0] == "claude-code-sessions" && seg[3] == "archived-sessions.idx") return "idx";
        if (seg.Length == 4 && seg[0] is "claude-code-sessions" or "local-agent-mode-sessions" && seg[3] == "scheduled-tasks.json") return "tasks";
        if (seg.Length == 5 && seg[0] == "claude-code-sessions" && seg[3] == "backlog" && seg[4] == "tasks.json") return "backlog";
        return null;
    }

    private static string? LivePath(string? desktop, string? config, string? global, string? cowork, string key, string rel)
    {
        if (key == GlobalKey)
            return rel switch
            {
                "projects.json" or ".claude.json" => global,
                // What the filter took out of projects.json, next to the Claude Code settings so the user can find it.
                DisabledProjects => config == null ? null : Path.Combine(config, ".claude.json.restored-disabled.json"),
                _ => null,
            };
        var root = key switch { DesktopKey => desktop, ConfigKey => config, CoworkKey => cowork, _ => null };
        return root == null ? null : Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
    }

    private static bool IsSession(string key, string rel) =>
        (key == ConfigKey && rel.StartsWith("projects/", StringComparison.Ordinal) && rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        || (key == DesktopKey && rel.StartsWith("claude-code-sessions/", StringComparison.Ordinal)
            && Path.GetFileName(rel).StartsWith("local_", StringComparison.Ordinal) && rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    // ================================================================== apply

    public JobResult Apply(RestoreRequest req, CancelFlag c, IProgressSink s)
    {
        RestoreJournalData? current = null;
        try
        {
            using var reader = ArchiveReader.Open(req.ArchivePath, req.Password);
            var m = reader.Manifest;
            var blockers = new List<string>();
            var d = Discover();
            var targets = Targets(m, req, d, blockers);
            if (blockers.Count > 0) return new JobResult(JobOutcome.Failed, string.Join(Environment.NewLine, blockers));

            // 1. The whole archive is checked first: nothing changes when one file is damaged.
            var check = reader.Verify(c, s);
            if (!check.Ok)
                return new JobResult(JobOutcome.Failed, L.F("{0} file(s) in the backup are damaged, so nothing was restored.", check.Damaged.Count));
            var foreign = IsForeign(m);
            var first = true;
            foreach (var (pid, t) in targets)
            {
                var prep = Prepare(m, pid, t, req.Map, foreign, first, d);
                first = false;
                current = Begin(m, prep, t, req);
                Step(current, 1);

                // 2. Everything is unpacked into staging; nothing live changes yet.
                Extract(reader, prep, req.Map, current.StagingDir, c, s, null, durable: true);
                Step(current, 2);

                // 3. From a foreign backup, nothing that runs programs stays unless it was ticked (R9) for this profile.
                if (foreign) RunningSettingsFilter.Apply(current.StagingDir, AllowedFor(req, prep));
                Step(current, 3);

                Continue(current, 4, s);
                current = null;
            }
            return new JobResult(JobOutcome.Done, null);
        }
        catch (SimulatedCrashException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            Rollback(current);
            return new JobResult(JobOutcome.Cancelled, L.T("The restore was cancelled. Nothing was changed."));
        }
        catch (Exception e) when (IsExpected(e))
        {
            Rollback(current);
            return new JobResult(JobOutcome.Failed, e.Message);
        }
    }

    private RestoreJournalData Begin(Manifest m, Prepared prep, Target t, RestoreRequest req)
    {
        var id = Guid.NewGuid().ToString("N");
        var j = new RestoreJournalData
        {
            Id = id,
            ProfileId = t.Id,
            DisplayName = t.DisplayName,
            Target = t.Kind,
            StagingDir = Path.Combine(_app.StagingDir, id),
            CreatedUtc = Clock(),
        };
        Set(j, "archiveName", Path.GetFileName(req.ArchivePath));
        var sessions = m.Sessions.Where(s => s.Profile == prep.Source.Id).ToList();
        var subject = m.SessionSelection && sessions is [var single] ? single.Title ?? single.Id : prep.Source.DisplayName;
        Set(j, "sourceLabel", subject);
        OldSessions(m, prep.Source, t, out var oldest);
        Set(j, "desktop", t.Desktop);
        Set(j, "config", t.Config);
        Set(j, "global", t.Global);
        Set(j, "cowork", prep.Cowork);
        if (t.Kind == RestoreTarget.NewProfile && _p.Os == OsKind.Windows) Set(j, "logs", Path.Combine(_r.LocalAppData, "Claude-" + t.Id, "logs"));
        Set(j, "color", prep.Source.Color);
        Set(j, "notes", prep.Source.Notes);
        Set(j, "conflicts", req.Conflicts.ToString());
        Set(j, "retention", req.Retention.ToString());
        Set(j, "oldestAgeDays", oldest.ToString(CultureInfo.InvariantCulture));
        if (prep.Refused.Count > 0) Set(j, "refused", string.Join("\n", prep.Refused));
        Require(j.StagingDir);
        Directory.CreateDirectory(j.StagingDir);
        RestoreJournal.Save(_app.JournalDir, j);
        return j;
    }

    /// <param name="durable">Flush every staged file to the disk: a restore finished after a power cut must not
    /// commit files whose bytes never reached it.</param>
    private void Extract(ArchiveReader reader, Prepared prep, PathMap map, string stage, CancelFlag c, IProgressSink s, Func<Entry, bool>? only, bool durable)
    {
        var options = new RemapOptions();
        var root = Path.GetFullPath(stage).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var done = 0;
        foreach (var e in prep.Entries)
        {
            if (only != null && !only(e)) continue;
            c.ThrowIfSet();
            var staged = Path.GetFullPath(Path.Combine(stage, e.Key, e.Rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!staged.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new DamagedArchiveException(L.F("The backup holds an unsafe file name ({0}). It is damaged or was made to cause harm, so it is not opened.", e.File.Path));
            if (File.Exists(staged))
            {
                prep.Refused.Add(e.Key + "/" + e.Rel + ": " + L.T("two files of the backup go to the same place"));
                continue;
            }
            // A .json is rewritten whole, so it is read into memory only up to the limit, whatever the manifest says about
            // its size; a bigger one is restored as it is (R10).
            var json = e.ProjectsOnly || (e.Key != CoworkKey && e.Rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
            var whole = json ? ReadBounded(reader, e.File.Path, RewriteLimitBytes) : null;
            if (e.ProjectsOnly && whole == null)
            {
                prep.Refused.Add(e.File.Root + "/" + e.File.Rel + ": " + L.T("too big to read its projects map"));
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            using (var dst = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (e.ProjectsOnly)
                {
                    using var projects = new MemoryStream();
                    ArchiveWriter.ProjectsMap(whole!, projects);
                    projects.Position = 0;
                    JsonPathRewriter.RewriteJson(projects, dst, map, options, "");
                }
                else if (whole != null) JsonPathRewriter.RewriteJson(new MemoryStream(whole, false), dst, map, options, KeysUnder(e.Key, e.Rel));
                else
                {
                    using var src = reader.OpenEntry(e.File.Path);
                    if (e.Key != CoworkKey && e.Rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) JsonPathRewriter.RewriteJsonl(src, dst, map, options);
                    else src.CopyTo(dst);   // Cowork documents byte for byte; anything else as it is
                }
                if (durable) dst.Flush(true);
            }
            if (e.File.MtimeUtc.Year > 1980) File.SetLastWriteTimeUtc(staged, e.File.MtimeUtc);
            s.Report(new JobProgress(L.T("Unpacking the backup"), ++done, prep.Entries.Count, e.Rel));
        }
    }

    private static byte[]? ReadBounded(ArchiveReader reader, string entry, long limit)
    {
        using var src = reader.OpenEntry(entry);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (ms.Length + n > limit) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private void Continue(RestoreJournalData j, int from, IProgressSink s)
    {
        if (from <= 4)
        {
            Plan(j);
            Step(j, 4);
        }
        if (from <= 5)
        {
            CheckClosed(j, resuming: false);
            Step(j, 5);
        }
        if (from <= 6)
        {
            Commit(j, s);
            Step(j, 6);
        }
        if (from <= 7)
        {
            Merge(j);
            Step(j, 7);
        }
        if (from <= 8)
        {
            FixRetention(j);
            Step(j, 8);
        }
        Complete(j);
    }

    private void Step(RestoreJournalData j, int step)
    {
        j.Step = step;
        RestoreJournal.Save(_app.JournalDir, j);
        if (CrashAfterStep?.Invoke(step) == true) throw new SimulatedCrashException(step);
    }

    // 4. Every move and merge, decided against the live files and written down before anything moves.
    private void Plan(RestoreJournalData j)
    {
        j.Moves.Clear();
        j.Edits.Clear();
        j.CreatedDirs.Clear();
        var desktop = Get(j, "desktop");
        var config = Get(j, "config");
        var global = Get(j, "global");
        var cowork = Get(j, "cowork");
        if (cowork != null) _g.AllowCoworkFiles(cowork);
        var policy = Enum.TryParse<ConflictPolicy>(Get(j, "conflicts"), out var cp) ? cp : ConflictPolicy.KeepBoth;
        var folder = RestoreJournal.FolderFor(_app.JournalDir, j.Id);
        var date = Clock().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!Directory.Exists(j.StagingDir)) throw new IOException(L.T("The restore's unpacked files are missing, so it cannot go on. Undo it and restore again."));
        if (policy == ConflictPolicy.KeepBoth && j.Target == RestoreTarget.AddTo) GiveNewIds(j, desktop, config);

        // Replace: the live folders go to the automatic backups first, so the restored ones land in empty places.
        var movedAway = new List<string>();
        if (j.Target == RestoreTarget.Replace)
        {
            var auto = Path.Combine(_app.AutomaticBackupsDir, Clock().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + j.ProfileId);
            foreach (var (key, root) in new[] { (DesktopKey, desktop), (ConfigKey, config) })
                if (root != null && Directory.Exists(root))
                {
                    j.Moves.Add(new JournalMove { From = root, To = Path.Combine(auto, key), Kind = "autobackup" });
                    movedAway.Add(root);
                }
        }
        bool Away(string path) => movedAway.Any(r => IsUnder(path, r));

        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Created(string? dir)
        {
            // Folders inside a replaced profile's moved-away folders are handled when that move is undone.
            for (var d = dir; d != null && !Away(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d))
                created.Add(d);
        }
        void MoveIn(string staged, string live)
        {
            j.Moves.Add(new JournalMove { From = staged, To = live, Kind = "in" });
            claimed.Add(live);
            Created(Path.GetDirectoryName(live));
        }

        // R14: a new profile gets every one of its folders, even the ones the backup has no files for.
        if (j.Target == RestoreTarget.NewProfile)
            foreach (var dir in new[] { desktop, config, Get(j, "logs") })
                Created(dir);

        foreach (var staged in Directory.EnumerateFiles(j.StagingDir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
        {
            var full = Path.GetRelativePath(j.StagingDir, staged).Replace('\\', '/');
            var slash = full.IndexOf('/');
            if (slash < 0) continue;
            var key = full[..slash];
            var rel = full[(slash + 1)..];
            var live = LivePath(desktop, config, global, cowork, key, rel);
            if (live == null) continue;   // no place for it on this target (a Code-only profile has no desktop folder)
            var merge = MergeKind(key, rel);
            var exists = !Away(live) && File.Exists(live);
            if (merge == "projects" || (merge != null && exists))
            {
                j.Edits.Add(new JournalEdit { Path = live, From = staged, Merge = merge!, Before = exists ? Path.Combine(folder, "edits", j.Edits.Count + ".bak") : null });
                continue;
            }
            if (!exists)
            {
                MoveIn(staged, claimed.Contains(live) ? Beside(live, date, claimed) : live);   // a side copy may already have taken this name
                continue;
            }
            var kind = Classify(live, staged);
            if (kind is ConflictKind.Identical or ConflictKind.IncomingIsPrefix) continue;   // nothing new, or this PC is ahead
            if (IsSession(key, rel) && key == DesktopKey && RunningSettingsFilter.SameRecordApartFromGrants(live, staged)) continue;   // the same session
            if (key == CoworkKey || rel.EndsWith(".restored-disabled.json", StringComparison.OrdinalIgnoreCase))
            {
                MoveIn(staged, Beside(live, date, claimed));   // the Cowork folder is only added to; a filter record is never dropped
                continue;
            }
            if (kind == ConflictKind.ExistingIsPrefix || policy == ConflictPolicy.UseBackup)
            {
                j.Moves.Add(new JournalMove { From = live, To = Path.Combine(folder, "before", key, rel.Replace('/', Path.DirectorySeparatorChar)), Kind = "before" });
                MoveIn(staged, live);
                continue;
            }
            if (policy == ConflictPolicy.KeepThisPc || IsSession(key, rel)) continue;
            MoveIn(staged, Beside(live, date, claimed));   // keep both: this PC's file stays, the backup's goes beside it
        }
        j.CreatedDirs.AddRange(created.OrderByDescending(d => d.Length));

        // Every path is checked before the first move, so a refusal changes nothing.
        foreach (var mv in j.Moves)
        {
            Require(mv.From);
            Require(mv.To);
        }
        foreach (var e in j.Edits) Require(e.Path);
        foreach (var d in j.CreatedDirs) Require(d);
    }

    // Keep both (part of step 4): a transcript or a record that differs from this PC's gets new ids in staging, so both
    // sessions live side by side and this PC's are never overwritten. A new id comes from the journal id and the old
    // id, and the old file is deleted last, so a step 4 that runs again after a crash does the same work again.
    private void GiveNewIds(RestoreJournalData j, string? desktop, string? config)
    {
        var stagedDesktop = Path.Combine(j.StagingDir, DesktopKey);
        var stagedSessions = Path.Combine(stagedDesktop, "claude-code-sessions");
        string[] Records() => Directory.Exists(stagedSessions) ? Directory.GetFiles(stagedSessions, "local_*.json", SearchOption.AllDirectories) : Array.Empty<string>();

        // Transcripts: the file, the <id>\ folder beside it (subagents, tool results) and every record that points at it.
        var stagedProjects = Path.Combine(j.StagingDir, ConfigKey, "projects");
        if (config != null && Directory.Exists(stagedProjects))
            foreach (var folder in Directory.GetDirectories(stagedProjects))
                foreach (var staged in Directory.GetFiles(folder, "*.jsonl"))
                {
                    var old = Path.GetFileNameWithoutExtension(staged);
                    var live = Path.Combine(config, "projects", Path.GetFileName(folder), old + ".jsonl");
                    if (!File.Exists(live) || Classify(live, staged) != ConflictKind.Different) continue;
                    var id = NewId(j.Id, old);
                    foreach (var r in Records()) SetIfEqual(r, "cliSessionId", old, id);
                    var sub = Path.Combine(folder, old);
                    var to = Path.Combine(folder, id);
                    if (Directory.Exists(sub))
                        foreach (var f in Directory.GetFiles(sub, "*", SearchOption.AllDirectories))
                        {
                            var dst = Path.Combine(to, Path.GetRelativePath(sub, f));
                            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                            if (f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) ReplaceSessionId(f, dst, old, id);
                            else CopyDurable(f, dst);
                        }
                    ReplaceSessionId(staged, Path.Combine(folder, id + ".jsonl"), old, id);
                    Fire("keepboth", staged);
                    if (Directory.Exists(sub)) Directory.Delete(sub, true);
                    File.Delete(staged);   // last: until it goes, a step 4 run again redoes all of the above
                }

        // Records: a new local_<uuid> name and sessionId; its notes folder and its archived entry follow.
        if (desktop == null) return;
        foreach (var staged in Records())
        {
            var live = Path.Combine(desktop, Path.GetRelativePath(stagedDesktop, staged));
            if (!File.Exists(live) || Classify(live, staged) == ConflictKind.Identical || RunningSettingsFilter.SameRecordApartFromGrants(live, staged)) continue;
            var doc = ParseObject(staged);
            if (doc == null) continue;   // unreadable: the normal rules keep this PC's record
            var old = Path.GetFileNameWithoutExtension(staged);
            var name = "local_" + NewId(j.Id, old);
            doc["sessionId"] = name;
            var dir = Path.GetDirectoryName(staged)!;
            WriteAtomic(Path.Combine(dir, name + ".json"), new UTF8Encoding(false).GetBytes(doc.ToJsonString()));
            var notes = Path.Combine(stagedDesktop, "side-session-notes", old);
            var newNotes = Path.Combine(stagedDesktop, "side-session-notes", name);
            if (Directory.Exists(notes) && !Directory.Exists(newNotes)) Directory.Move(notes, newNotes);
            var idx = Path.Combine(dir, "archived-sessions.idx");
            if (File.Exists(idx)) RenameArchived(idx, old, name);
            File.Delete(staged);   // last, as above
        }
    }

    private static ConflictKind Classify(string live, string staged)
    {
        using var s = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ConflictResolver.Classify(live, s);
    }

    private static string NewId(string journalId, string old)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(journalId + "/" + old));
        hash[7] = (byte)((hash[7] & 0x0F) | 0x40);   // a version-4 shape, like Claude's own ids
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }

    private static void SetIfEqual(string jsonFile, string prop, string old, string value)
    {
        var doc = ParseObject(jsonFile);
        if (doc == null || doc[prop] is not JsonValue v || !v.TryGetValue<string>(out var s) || s != old) return;
        doc[prop] = value;
        WriteAtomic(jsonFile, new UTF8Encoding(false).GetBytes(doc.ToJsonString()));
    }

    private static void RenameArchived(string idx, string old, string name)
    {
        var doc = ParseObject(idx);
        if (doc?["archived"] is not JsonArray arr) return;
        var changed = false;
        for (var i = 0; i < arr.Count; i++)
            if (arr[i] is JsonValue v && v.TryGetValue<string>(out var s) && s == old)
            {
                arr[i] = name;
                changed = true;
            }
        if (changed) WriteAtomic(idx, new UTF8Encoding(false).GetBytes(doc.ToJsonString()));
    }

    /// <summary>Copies a transcript, turning "sessionId":"old" into the new id; streamed, so a large file is never
    /// loaded whole, and every other byte stays as it was.</summary>
    private static void ReplaceSessionId(string src, string dst, string old, string id)
    {
        var pairs = new[] { "\"sessionId\":\"" + old + "\"", "\"sessionId\": \"" + old + "\"" }
            .Select(p => (From: Encoding.UTF8.GetBytes(p), To: Encoding.UTF8.GetBytes(p.Replace(old, id)))).ToArray();
        var keep = pairs.Max(p => p.From.Length) - 1;
        var marker = "\"sessionId\""u8.ToArray();
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        var buf = new byte[1 << 20];
        var len = 0;
        while (true)
        {
            var n = input.Read(buf, len, buf.Length - len);
            var last = n == 0;
            len += n;
            var safe = last ? len : Math.Max(0, len - keep);   // a match starting before this is seen whole
            var pos = 0;
            while (true)
            {
                var at = buf.AsSpan(pos, len - pos).IndexOf(marker);
                if (at < 0) break;
                at += pos;
                if (at >= safe) break;
                var hit = Array.FindIndex(pairs, p => buf.AsSpan(at, len - at).StartsWith(p.From));
                if (hit < 0)
                {
                    output.Write(buf, pos, at + 1 - pos);
                    pos = at + 1;
                    continue;
                }
                output.Write(buf, pos, at - pos);
                output.Write(pairs[hit].To);
                pos = at + pairs[hit].From.Length;
            }
            var flush = Math.Max(pos, safe);
            output.Write(buf, pos, flush - pos);
            len -= flush;
            Buffer.BlockCopy(buf, flush, buf, 0, len);
            if (last) break;
        }
        output.Flush(true);
    }

    /// <summary>"MEMORY.md" → "MEMORY.restored-2026-11-21.md" (then "-2", "-3" …): a free name next to the file.</summary>
    private static string Beside(string live, string date, ISet<string> claimed)
    {
        var dir = Path.GetDirectoryName(live)!;
        var name = Path.GetFileNameWithoutExtension(live);
        var ext = Path.GetExtension(live);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(dir, name + ".restored-" + date + (n > 1 ? "-" + n : "") + ext);
            if (!File.Exists(candidate) && !claimed.Contains(candidate)) return candidate;
        }
    }

    // 5 (R4). Checked again right before anything live changes, and again when a restore is finished or undone later:
    // Claude by its lockfile and processes, Claude Code by its live sessions in the config folder.
    private void CheckClosed(RestoreJournalData j, bool resuming)
    {
        if (j.Target == RestoreTarget.NewProfile && !resuming)
        {
            var desktop = Get(j, "desktop");
            var config = Get(j, "config");
            if ((desktop != null && Directory.Exists(desktop)) || (config != null && Directory.Exists(config)))
                throw new InvalidOperationException(L.T("A profile with this name was created while the backup was being unpacked. Nothing was changed."));
            return;
        }
        var p = FindProfile(j) ?? FromJournal(j);
        if (_run.GetState(p) != RunState.Closed)
            throw new InvalidOperationException(L.F("Close Claude and Claude Code in {0} first, then try again.", p.DisplayName));
    }

    // 6. Moves only. Each finished move is one line in the progress log, so a crash never repeats or loses one.
    private void Commit(RestoreJournalData j, IProgressSink s)
    {
        if (j.Target == RestoreTarget.NewProfile)
            foreach (var dir in new[] { Get(j, "desktop"), Get(j, "config"), Get(j, "logs") })
                if (dir != null && !Directory.Exists(dir))
                {
                    Require(dir);
                    _p.CreateDirectory(dir);
                }
        var done = DoneMoves(j);
        using var log = new ProgressLog(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id));
        for (var i = 0; i < j.Moves.Count; i++)
        {
            if (done[i]) continue;
            var mv = j.Moves[i];
            switch (mv.Kind)
            {
                case "autobackup": MoveDir(mv.From, mv.To); break;
                case "before": MoveFile(mv.From, mv.To, settingAside: true); break;
                default: MoveFile(mv.From, mv.To, settingAside: false); break;
            }
            log.Mark('m', i, durable: mv.Kind == "autobackup");
            mv.Done = true;
            Fire("moved", mv.To);
            s.Report(new JobProgress(L.T("Restoring files"), i + 1, j.Moves.Count, Path.GetFileName(mv.To)));
        }
    }

    // 7. Index files: entries from the backup are added, this PC's entry wins on the same key, nothing is removed.
    private void Merge(RestoreJournalData j)
    {
        var done = DoneEdits(j);
        using var log = new ProgressLog(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id));
        for (var i = 0; i < j.Edits.Count; i++)
        {
            var e = j.Edits[i];
            if (done[i] || e.From == null) continue;
            MergeOne(j, e, i);
            log.Mark('e', i, durable: false);
            e.Done = true;
        }
    }

    private void MergeOne(RestoreJournalData j, JournalEdit e, int index)
    {
        if (!File.Exists(e.From)) return;
        JsonNode? incoming;
        try { incoming = JsonNode.Parse(File.ReadAllText(e.From!), documentOptions: Lenient); }
        catch (JsonException) { return; }   // the backup's copy cannot be read: this PC's file stays as it is

        JsonObject live;
        if (e.Before != null && File.Exists(e.Before))
        {
            // Run again after a crash: start from the copy of the old file, so the result and what was added are the
            // same as the first time.
            live = ParseObject(e.Before) ?? throw new IOException(L.F("The saved copy of {0} is damaged, so the restore stopped. Undo it to put everything back.", e.Path));
        }
        else if (File.Exists(e.Path) && !e.Created)
        {
            var parsed = ParseObject(e.Path);
            if (parsed == null) return;   // this PC's file cannot be read: it is left as it is
            live = parsed;
            if (e.Before == null && !j.Moves.Any(mv => mv.Kind == "in" && Same(mv.To, e.Path)))
            {
                e.Before = Path.Combine(RestoreJournal.FolderFor(_app.JournalDir, j.Id), "edits", index + ".bak");
                RestoreJournal.Save(_app.JournalDir, j);
            }
            if (e.Before != null)
            {
                CopyDurable(e.Path, e.Before);   // on the disk before the file changes
                e.BeforeSize = new FileInfo(e.Before).Length;
            }
        }
        else
        {
            if (!e.Created)
            {
                e.Created = true;   // written down first: an undo removes only a file this restore made
                RestoreJournal.Save(_app.JournalDir, j);
            }
            live = new JsonObject();
        }

        var added = new List<JournalAdded>();
        switch (e.Merge)
        {
            case "projects": UnionKeyed(live, incoming, "projects", incomingIsTheMap: true, added); break;
            case "idx": UnionItems(live, incoming, "archived", byId: false, added); break;
            case "tasks": UnionItems(live, incoming, "scheduledTasks", byId: true, added); break;
            case "backlog": UnionItems(live, incoming, "items", byId: true, added); break;
            case "worktrees":
                UnionKeyed(live, incoming, "worktrees", false, added);
                UnionKeyed(live, incoming, "originUrls", false, added);
                break;
        }
        if (added.Count > 0 || !File.Exists(e.Path))
            AtomicFile.WriteAllText(e.Path, live.ToJsonString(Indented), keepBak: false, validateJson: true);
        Fire("merged", e.Path);
        e.Added = added;
        RestoreJournal.Save(_app.JournalDir, j);   // what was added, for an undo after the restore
    }

    private static void UnionKeyed(JsonObject live, JsonNode? incoming, string prop, bool incomingIsTheMap, List<JournalAdded> added)
    {
        if ((incomingIsTheMap ? incoming : (incoming as JsonObject)?[prop]) is not JsonObject src || src.Count == 0) return;
        if (live[prop] is not JsonObject dst)
        {
            if (live[prop] != null) return;   // an unexpected shape on this PC: left alone
            dst = new JsonObject();
            live[prop] = dst;
        }
        foreach (var (k, v) in src)
            if (!dst.ContainsKey(k))
            {
                dst[k] = v?.DeepClone();
                added.Add(new JournalAdded { Prop = prop, Key = k, Value = v?.ToJsonString() ?? "null" });
            }
    }

    // Arrays: by "id" (an item without one is added unless an equal item is there), or by the whole value.
    private static void UnionItems(JsonObject live, JsonNode? incoming, string prop, bool byId, List<JournalAdded> added)
    {
        if ((incoming as JsonObject)?[prop] is not JsonArray src || src.Count == 0) return;
        if (live[prop] is not JsonArray dst)
        {
            if (live[prop] != null) return;
            dst = new JsonArray();
            live[prop] = dst;
        }
        string? IdOf(JsonNode? n) => byId ? (n as JsonObject)?["id"]?.ToJsonString() : null;
        var ids = dst.Select(IdOf).Where(x => x != null).ToHashSet(StringComparer.Ordinal);
        foreach (var item in src)
        {
            var id = IdOf(item);
            if (id != null ? !ids.Add(id) : dst.Any(x => JsonNode.DeepEquals(x, item))) continue;
            dst.Add(item?.DeepClone());
            added.Add(new JournalAdded { Prop = prop, Value = item?.ToJsonString() ?? "null" });
        }
    }

    // 8. Retention (R13): keep longer raises cleanupPeriodDays (written down first, so undo can put it back); mark as
    // new gives the restored transcripts today's date.
    private void FixRetention(RestoreJournalData j)
    {
        var fix = Enum.TryParse<RetentionFix>(Get(j, "retention"), out var rf) ? rf : RetentionFix.None;
        var config = Get(j, "config");
        if (fix == RetentionFix.None || config == null) return;
        if (fix == RetentionFix.MarkAsNew)
        {
            var projects = Path.Combine(config, "projects");
            var now = Clock();
            foreach (var mv in j.Moves.Where(x => x.Kind == "in" && x.To.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && IsUnder(x.To, projects)))
                if (File.Exists(mv.To)) File.SetLastWriteTimeUtc(mv.To, now);
            return;
        }
        var settings = Path.Combine(config, "settings.json");
        var edit = j.Edits.FirstOrDefault(e => e.Merge == "retention");
        if (edit == null)
        {
            edit = new JournalEdit { Path = settings, Merge = "retention" };
            if (File.Exists(settings)) edit.Before = Path.Combine(RestoreJournal.FolderFor(_app.JournalDir, j.Id), "edits", "retention.bak");
            else edit.Created = true;
            Set(j, "retention.old", CleanupValue(settings));
            Set(j, "retention.bak", File.Exists(settings + ".bak") ? "1" : "0");
            j.Edits.Add(edit);
            RestoreJournal.Save(_app.JournalDir, j);
        }
        if (edit.Before != null && !File.Exists(edit.Before) && File.Exists(settings))
        {
            CopyDurable(settings, edit.Before);
            edit.BeforeSize = new FileInfo(edit.Before).Length;
            RestoreJournal.Save(_app.JournalDir, j);
        }
        var oldest = int.TryParse(Get(j, "oldestAgeDays"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ? days : 0;
        try { RetentionWriter.KeepLonger(FindProfile(j) ?? FromJournal(j), oldest, _run, _g); }
        catch (InvalidOperationException ex)
        {
            Set(j, "retention.skipped", ex.Message);   // a settings.json it cannot read is left as it is; the restore goes on
        }
        Set(j, "retention.new", CleanupValue(settings));
        edit.Done = true;
    }

    // cleanupPeriodDays as written in settings.json ("" when the key or the file is missing).
    private static string CleanupValue(string settings) =>
        File.Exists(settings) && ParseObject(settings)?["cleanupPeriodDays"] is { } v ? v.ToJsonString() : "";

    // 9. Done: the journal is kept (7 days, for undo), the staging folder goes, a new profile is registered.
    private void Complete(RestoreJournalData j)
    {
        if (j.Target == RestoreTarget.NewProfile)
        {
            Set(j, "registered", "1");   // written down first: an undo removes only a registration this restore made
            RestoreJournal.Save(_app.JournalDir, j);
            _reg.Upsert(new RegisteredProfile(j.ProfileId, j.DisplayName ?? j.ProfileId, Get(j, "color") ?? ProfileColors.Default(j.ProfileId),
                Get(j, "notes"), Clock(), null, Get(j, "desktop"), Get(j, "config")));
        }
        Fire("finishing", j.Id);
        foreach (var mv in j.Moves)
        {
            mv.Done = true;
            if (mv.Kind != "in" || !File.Exists(mv.To)) continue;
            var fi = new FileInfo(mv.To);
            mv.Size = fi.Length;
            mv.MtimeUtc = fi.LastWriteTimeUtc;
        }
        j.Step = 9;
        j.FinishedUtc = Clock();
        RestoreJournal.Save(_app.JournalDir, j);

        // The restore is finished from here on: tidying up may fail without undoing it (PurgeExpired removes leftovers).
        try
        {
            Fire("cleanup", j.StagingDir);
            DeleteOwn(j.StagingDir);
            new ActivityLog(_app.ActivityLogFile, _r).Add("restore", j.ProfileId + " (" + j.Target + ", " + j.Moves.Count(x => x.Kind == "in") + " files)");
        }
        catch (Exception e) when (IsExpected(e)) { }
    }

    // ================================================================== undo after the restore (SPEC B4)

    /// <summary>Finished restores that can still be undone (their journal is kept 7 days, and a replaced profile's
    /// automatic backup must still be there), newest first, each with the files that changed or appeared since the
    /// restore, so the user sees them before confirming. An undo that stopped halfway is always listed.</summary>
    public static IReadOnlyList<FinishedRestore> ListUndoable(string journalDir, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var journals = RestoreJournal.LoadAll(journalDir).ToList();
        return journals
            .Where(j => j.FinishedUtc != null && (RestoreJournal.IsUndoing(j)
                || (at - j.FinishedUtc.Value <= KeepFor && j.Moves.Where(m => m.Kind == "autobackup").All(m => Directory.Exists(m.To)))))
            // Even an empty later restore must be retired before an earlier restore of this profile.
            .Where(j => HasUndoWork(j) || journals.Any(older => Same(older.ProfileId, j.ProfileId) && older.CreatedUtc < j.CreatedUtc))
            .OrderByDescending(j => j.FinishedUtc)
            .Select(j => new FinishedRestore(RestoreJournal.PathFor(journalDir, j.Id), j.ProfileId, j.Target, j.FinishedUtc!.Value, ChangedSince(j),
                Get(j, "archiveName"), Get(j, "sourceLabel"), j.Moves.Count(m => m.Kind == "in" && File.Exists(m.To)
                    && !(Get(j, "cowork") is { } folder && IsUnder(m.To, folder))),
                j.Moves.Count(m => m.Kind is "before" or "autobackup" && (File.Exists(m.To) || Directory.Exists(m.To)))))
            .ToList();
    }

    private static bool HasUndoWork(RestoreJournalData j)
    {
        if (RestoreJournal.IsUndoing(j) || j.Target != RestoreTarget.AddTo || !j.Moves.Any(m => m.Kind == "in")) return true;
        var cowork = Get(j, "cowork");
        return j.Moves.Any(m => File.Exists(m.To) && (m.Kind == "before" || m.Kind == "in" && (cowork == null || !IsUnder(m.To, cowork))))
            || j.Edits.Any(e => File.Exists(e.Path) && (e.Merge == "retention" || e.Added.Count > 0));
    }

    private static IReadOnlyList<string> ChangedSince(RestoreJournalData j)
    {
        var changed = new List<string>();
        foreach (var mv in j.Moves.Where(x => x.Kind == "in" && x.Size != null))
        {
            var fi = new FileInfo(mv.To);
            if (fi.Exists && (fi.Length != mv.Size || fi.LastWriteTimeUtc != mv.MtimeUtc)) changed.Add(mv.To);
        }
        // A new or replaced profile goes to quarantine whole: what was added to it since is listed too.
        if (j.Target is RestoreTarget.NewProfile or RestoreTarget.Replace)
        {
            var ours = j.Moves.Where(x => x.Kind == "in").Select(x => x.To).Concat(j.Edits.Select(e => e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (j.Edits.Any(e => e.Merge == "retention")) ours.UnionWith(j.Edits.Where(e => e.Merge == "retention").Select(e => e.Path + ".bak"));
            foreach (var root in new[] { Get(j, "desktop"), Get(j, "config") })
            {
                if (root == null || !Directory.Exists(root)) continue;
                try { changed.AddRange(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => !ours.Contains(f))); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return changed;
    }

    /// <summary>
    /// Undoes a finished restore (the target must be closed). Everything is checked first, so an undo that cannot be
    /// done changes nothing. A new profile goes to quarantine and leaves the registry; for "Add to", the added files go
    /// to quarantine, the files set aside come back, and only the entries the merges added (and nobody changed since)
    /// are taken out again; for "Replace", the restored folders go to quarantine and the automatic backup comes back.
    /// Restored Cowork documents stay: that folder is only ever added to. Quarantine keeps what was taken for 7 days.
    /// </summary>
    public void UndoCompleted(FinishedRestore f, CancelFlag c)
    {
        var j = RestoreJournal.Load(f.JournalPath) ?? throw new InvalidOperationException(L.T("The restore's journal cannot be read."));
        if (j.FinishedUtc == null) throw new InvalidOperationException(L.T("This restore has not finished. Finish or undo it first."));
        // Each restore's undo assumes the files at its places are the ones it put there: restores into one profile are
        // undone newest first, and never while another one into it is open.
        var others = RestoreJournal.LoadAll(_app.JournalDir).Where(o => o.Id != j.Id && Same(o.ProfileId, j.ProfileId)).ToList();
        if (others.Any(o => o.FinishedUtc == null || RestoreJournal.IsUndoing(o)))
            throw new InvalidOperationException(L.F("Another restore into {0} has not finished. Finish or undo it first.", j.DisplayName ?? j.ProfileId));
        if (others.Any(o => o.CreatedUtc > j.CreatedUtc))
            throw new InvalidOperationException(L.F("A later restore into {0} must be undone first.", j.DisplayName ?? j.ProfileId));
        CheckClosed(j, resuming: true);
        c.ThrowIfSet();
        var label = L.F("Undone restore into {0}", j.DisplayName ?? j.ProfileId);
        var roots = new[] { Get(j, "desktop"), Get(j, "config") }.Where(r => r != null).Select(r => r!).ToList();
        var cowork = Get(j, "cowork");
        var skip = cowork == null ? roots : roots.Append(cowork).ToList();
        var undoing = RestoreJournal.IsUndoing(j);
        var autos = j.Moves.Where(m => m.Kind == "autobackup").ToList();
        var marks = Marks(j);

        // ---- checks first
        var toQuarantine = new List<string>();
        var logsRoot = Get(j, "logs") is { } logs ? Path.GetDirectoryName(logs) : null;
        switch (j.Target)
        {
            case RestoreTarget.NewProfile:
                toQuarantine.AddRange(roots.Where(Directory.Exists));
                if (logsRoot != null && j.CreatedDirs.Contains(logsRoot, StringComparer.OrdinalIgnoreCase) && Directory.Exists(logsRoot)) toQuarantine.Add(logsRoot);
                break;
            case RestoreTarget.Replace:
                foreach (var root in roots)
                {
                    var mv = autos.FirstOrDefault(a => Same(a.From, root));
                    if (mv == null)
                    {
                        if (Directory.Exists(root)) toQuarantine.Add(root);   // the restore made this folder
                        continue;
                    }
                    var at = j.Moves.IndexOf(mv);
                    if (marks.Contains("u " + at) || marks.Contains("a " + at)) continue;   // back already, or on its way
                    if (Directory.Exists(mv.To))
                    {
                        if (Directory.Exists(root)) toQuarantine.Add(root);
                    }
                    else if (!undoing || !Directory.Exists(root))
                        throw new IOException(L.F("The automatic backup of {0} is gone, so this restore can no longer be undone. Nothing was changed.", j.DisplayName ?? j.ProfileId));
                }
                break;
        }
        foreach (var path in toQuarantine)
        {
            Require(path);
            if (!_q.CanTake(path))
                throw new IOException(L.F("{0} is on another drive than the app's data folder, so it cannot go to quarantine. Nothing was changed.", path));
        }
        // Added files to take away (for "Add to" all of them, otherwise those outside the folders that go whole; never
        // the Cowork documents) and set-aside files to put back: decided on the first try and kept in the journal, so a
        // later try never takes for restored data an original that an earlier try put back.
        var planned = Get(j, "undo.take") != null;
        var take = Indexes(Get(j, "undo.take") ?? "", j.Moves.Count);
        var putBack = Indexes(Get(j, "undo.putback") ?? "", j.Moves.Count);
        var added = planned
            ? j.Moves.Where((x, i) => take[i] && !marks.Contains("q " + i) && File.Exists(x.To)).ToList()
            : j.Moves.Where(x => x.Kind == "in" && File.Exists(x.To) && (cowork == null || !IsUnder(x.To, cowork))
                                 && (j.Target == RestoreTarget.AddTo || !roots.Any(r => IsUnder(x.To, r)))).ToList();
        var befores = planned
            ? Enumerable.Range(0, j.Moves.Count).Where(i => putBack[i] && !marks.Contains("b " + i)).ToList()
            : j.Target != RestoreTarget.AddTo ? new List<int>()
            : Enumerable.Range(0, j.Moves.Count).Where(i => j.Moves[i].Kind == "before" && File.Exists(j.Moves[i].To)).ToList();
        foreach (var mv in added) Require(mv.To);
        foreach (var i in befores)
        {
            Require(j.Moves[i].From);
            Require(j.Moves[i].To);
        }
        if (j.Target == RestoreTarget.AddTo)
            foreach (var e in j.Edits) Require(e.Path);

        // ---- then the changes; each step is written to the log ("x", "q", "b", and PutBack's own), so a try that stops
        // halfway goes on from there and never takes away an original it already put back
        if (!undoing || !planned)
        {
            if (!planned)
            {
                Set(j, "undo.take", Join(added.Select(mv => j.Moves.IndexOf(mv))));
                Set(j, "undo.putback", Join(befores));
            }
            Set(j, "undoing", "1");
            RestoreJournal.Save(_app.JournalDir, j);
        }
        using (var log = new ProgressLog(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id)))
        {
            // A restored file an earlier try took away before writing its mark: marked now, before any original comes
            // back to that place, so no later try takes the original for it.
            if (planned)
                for (var i = 0; i < j.Moves.Count; i++)
                    if (take[i] && !marks.Contains("q " + i) && !File.Exists(j.Moves[i].To)) log.Mark('q', i, durable: true);
            switch (j.Target)
            {
                case RestoreTarget.NewProfile:
                    QuarantineFiles(j, label, added, log);
                    foreach (var path in toQuarantine.Where(Directory.Exists))
                        if (Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any()) _q.Move(path, label, GuardIntent.Restore);
                        else DeleteTree(path);   // only empty folders: nothing worth keeping
                    if (_reg.Find(j.ProfileId) != null) _reg.Remove(j.ProfileId);
                    break;
                case RestoreTarget.Replace:
                    QuarantineFiles(j, label, added, log);
                    foreach (var root in roots)
                    {
                        var idx = j.Moves.FindIndex(a => a.Kind == "autobackup" && Same(a.From, root));
                        if (idx < 0)
                        {
                            if (Directory.Exists(root)) _q.Move(root, label, GuardIntent.Restore);   // the restore made this folder
                            continue;
                        }
                        PutBack(idx, j.Moves[idx], label, log, marks, mayDelete: false, null);
                    }
                    break;
                default:
                    for (var i = j.Edits.Count - 1; i >= 0; i--)
                    {
                        if (marks.Contains("x " + i)) continue;
                        if (j.Edits[i].Merge == "retention") PutRetentionBack(j, j.Edits[i]);
                        else Unmerge(j.Edits[i]);
                        log.Mark('x', i, durable: true);
                    }
                    QuarantineFiles(j, label, added, log);
                    foreach (var i in befores.OrderByDescending(x => x))
                    {
                        var mv = j.Moves[i];
                        Fire("putback", mv.From);
                        PutAsideBack(mv);
                        log.Mark('b', i, durable: true);
                    }
                    RemoveCreatedDirs(j);
                    break;
            }
        }
        Discard(j);
        try { new ActivityLog(_app.ActivityLogFile, _r).Add("undo restore", j.ProfileId + " (" + j.Target + ")"); }
        catch (Exception e) when (IsExpected(e)) { }
    }

    // The files the restore added go together into one quarantine entry.
    private void QuarantineFiles(RestoreJournalData j, string label, IReadOnlyList<JournalMove> added, ProgressLog log)
    {
        var undone = Path.Combine(RestoreJournal.FolderFor(_app.JournalDir, j.Id), "undone");
        foreach (var mv in added.Where(x => File.Exists(x.To)))
        {
            var rel = Path.GetRelativePath(j.StagingDir, mv.From);
            if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) rel = Path.GetFileName(mv.To);
            Require(mv.To);
            MoveFile(mv.To, Path.Combine(undone, rel), settingAside: false);
            Fire("taken", mv.To);
            log.Mark('q', j.Moves.IndexOf(mv), durable: true);
        }
        if (Directory.Exists(undone)) _q.Move(undone, label, GuardIntent.Restore);
    }

    // Takes out what a merge added, when it is still exactly as the restore left it; whatever Claude wrote since stays.
    private void Unmerge(JournalEdit e)
    {
        if (e.Added.Count == 0 || !File.Exists(e.Path)) return;
        var live = ParseObject(e.Path);
        if (live == null) return;
        var changed = false;
        foreach (var a in e.Added)
        {
            JsonNode? value;
            try { value = JsonNode.Parse(a.Value); }
            catch (JsonException) { continue; }
            if (a.Key != null)
            {
                if (live[a.Prop] is JsonObject map && map.TryGetPropertyValue(a.Key, out var current) && JsonNode.DeepEquals(current, value))
                {
                    map.Remove(a.Key);
                    changed = true;
                }
            }
            else if (live[a.Prop] is JsonArray arr)
            {
                var at = arr.Select((x, i) => (x, i)).FirstOrDefault(t => JsonNode.DeepEquals(t.x, value), (null, -1)).Item2;
                if (at >= 0)
                {
                    arr.RemoveAt(at);
                    changed = true;
                }
            }
        }
        if (!changed) return;
        Require(e.Path);
        AtomicFile.WriteAllText(e.Path, live.ToJsonString(Indented), keepBak: true, validateJson: true);
    }

    // cleanupPeriodDays goes back to what it was, unless it was changed again since the restore.
    private void PutRetentionBack(RestoreJournalData j, JournalEdit e)
    {
        var old = Get(j, "retention.old");
        var set = Get(j, "retention.new");
        if (old == null || set == null || !File.Exists(e.Path) || CleanupValue(e.Path) != set) return;
        var root = ParseObject(e.Path);
        if (root == null) return;
        if (old.Length == 0) root.Remove("cleanupPeriodDays");
        else root["cleanupPeriodDays"] = JsonNode.Parse(old);
        Require(e.Path);
        AtomicFile.WriteAllText(e.Path, root.ToJsonString(Indented), keepBak: true, validateJson: true);
    }

    /// <summary>Removes finished journals and automatic backups older than 7 days, and staging folders no unfinished
    /// restore uses; returns how many journals and automatic backups went. Nothing an unfinished restore, an undo
    /// under way, or a still-undoable restore needs is touched.</summary>
    public int PurgeExpired()
    {
        var now = Clock();
        var all = RestoreJournal.LoadAll(_app.JournalDir);
        bool Keep(RestoreJournalData j) => j.FinishedUtc == null || RestoreJournal.IsUndoing(j) || now - j.FinishedUtc.Value <= KeepFor;
        var needed = all.Where(Keep).SelectMany(j => j.Moves.Where(m => m.Kind == "autobackup"))
            .Select(m => Path.GetFullPath(Path.GetDirectoryName(m.To)!)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staging = all.Where(j => j.FinishedUtc == null || RestoreJournal.IsUndoing(j))
            .Select(j => Path.GetFullPath(j.StagingDir)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = 0;
        foreach (var j in all.Where(j => !Keep(j)))
        {
            Discard(j);
            removed++;
        }
        if (Directory.Exists(_app.AutomaticBackupsDir))
            foreach (var d in Directory.GetDirectories(_app.AutomaticBackupsDir))
            {
                if (needed.Contains(Path.GetFullPath(d))) continue;
                var name = Path.GetFileName(d);
                var made = name.Length >= 15 && DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : Directory.GetCreationTimeUtc(d);
                if (now - made <= KeepFor) continue;
                DeleteTree(d);
                removed++;
            }
        if (Directory.Exists(_app.StagingDir))
            foreach (var d in Directory.GetDirectories(_app.StagingDir))
                if (!staging.Contains(Path.GetFullPath(d)))
                    try { DeleteOwn(d); }
                    catch (Exception e) when (IsExpected(e)) { }
        return removed;
    }

    // ================================================================== recovery

    /// <summary>The oldest restore that did not finish, or null.</summary>
    public static PendingRestore? FindUnfinished(string journalDir)
    {
        var j = RestoreJournal.LoadAll(journalDir).FirstOrDefault(x => x.FinishedUtc == null);
        return j == null ? null : new PendingRestore(RestoreJournal.PathFor(journalDir, j.Id), j.ProfileId, j.Step);
    }

    /// <summary>Completes an interrupted restore from where it stopped. An undo that was under way is completed instead,
    /// and so is a restore that stopped before step 3 (its unpacked files may be incomplete and the backup is not at
    /// hand): the user restores again.</summary>
    public void Finish(PendingRestore p)
    {
        var j = RestoreJournal.Load(p.JournalPath) ?? throw new InvalidOperationException(L.T("The restore's journal cannot be read."));
        if (j.FinishedUtc != null) return;
        if (RestoreJournal.IsUndoing(j) || j.Step < 3)
        {
            UndoJournal(j);
            return;
        }
        CheckClosed(j, resuming: true);
        Continue(j, j.Step + 1, new NoProgress());
    }

    /// <summary>Puts everything back as it was before an interrupted restore: edits first, then the moves, newest first.</summary>
    public void Undo(PendingRestore p)
    {
        var j = RestoreJournal.Load(p.JournalPath) ?? throw new InvalidOperationException(L.T("The restore's journal cannot be read."));
        UndoJournal(j);
    }

    private void Rollback(RestoreJournalData? j)
    {
        if (j == null) return;
        try { UndoJournal(j); }
        catch (Exception e) when (IsExpected(e)) { /* the journal stays: the next start offers Finish or Undo */ }
    }

    private void UndoJournal(RestoreJournalData j)
    {
        if (j.FinishedUtc != null) throw new InvalidOperationException(L.T("This restore has finished. Undo it from the list of finished restores."));
        // Every move that shows any sign of having started is put back, not only those in the progress log: lines the
        // log lost to a power cut must not leave moves done and their set-aside files behind. Each revert is written to
        // the log as it finishes ("x" an edit, "u" a move), so an undo that stops halfway goes on from there and never
        // reverts a second time what is already back.
        // What to put back is decided once, from the files as they were before anything was put back, and kept in the
        // journal itself (written whole and flushed, unlike the appended log a power cut can tear): a later try must not
        // judge again from files an earlier try already moved back.
        var marks = Marks(j);
        var decided = Get(j, "undo.moves");
        var started = decided != null ? Indexes(decided, j.Moves.Count) : StartedMoves(j, DoneMoves(j));
        var touched = started.Any(x => x) || j.Edits.Any(e => e.Done || e.Created || (e.Before != null && File.Exists(e.Before)));
        if (touched) CheckClosed(j, resuming: true);
        if (decided == null || !RestoreJournal.IsUndoing(j))
        {
            Set(j, "undo.moves", Join(started));
            Set(j, "undoing", "1");   // from here on, Finish completes the undo instead of the restore
            RestoreJournal.Save(_app.JournalDir, j);
        }
        var label = L.F("Undone restore into {0}", j.DisplayName ?? j.ProfileId);
        var cowork = Get(j, "cowork");
        // Whatever the undo takes away (restored files, the current state of edited files) is kept here and goes to
        // quarantine at the end, so anything Claude wrote meanwhile can still be found for 7 days.
        var undone = Path.Combine(RestoreJournal.FolderFor(_app.JournalDir, j.Id), "undone");

        using (var log = new ProgressLog(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id)))
        {
            for (var i = j.Edits.Count - 1; i >= 0; i--)
            {
                if (marks.Contains("x " + i)) continue;
                RevertEdit(j.Edits[i], Path.Combine(undone, "edits", i.ToString(CultureInfo.InvariantCulture)));
                log.Mark('x', i, durable: true);
            }
            if (!marks.Contains("k 0") && j.Edits.Any(e => e.Merge == "retention") && Get(j, "retention.bak") == "0" && Get(j, "config") is { } config)
            {
                var bak = Path.Combine(config, "settings.json.bak");   // RetentionWriter's own .bak, made by this restore
                if (File.Exists(bak))
                {
                    Require(bak);
                    DeleteFile(bak);
                }
                log.Mark('k', 0, durable: true);   // once only: after a folder is put back, a .bak there is the profile's own
            }
            for (var i = j.Moves.Count - 1; i >= 0; i--)
            {
                var mv = j.Moves[i];
                if (!started[i] || marks.Contains("u " + i)) continue;
                if (mv.Kind == "in" && cowork != null && IsUnder(mv.To, cowork)) continue;   // Cowork documents stay: that folder is only added to
                Fire("revert", mv.To);
                if (mv.Kind == "autobackup") PutBack(i, mv, label, log, marks, mayDelete: true, undone);
                else
                {
                    RevertMove(mv, j, undone);
                    log.Mark('u', i, durable: true);
                }
            }
        }
        if (Directory.Exists(undone) && Directory.EnumerateFiles(undone, "*", SearchOption.AllDirectories).Any()) _q.Move(undone, label, GuardIntent.Restore);
        RemoveCreatedDirs(j);
        if (j.Target == RestoreTarget.NewProfile && Get(j, "registered") == "1" && _reg.Find(j.ProfileId) != null) _reg.Remove(j.ProfileId);
        Discard(j);
    }

    private HashSet<string> Marks(RestoreJournalData j) => LogLines(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id)).ToHashSet(StringComparer.Ordinal);

    // The whole lines of the progress log: ended by " .", with no zeros (a power cut's leftovers) and nothing cut short.
    private static IEnumerable<string> LogLines(string path)
    {
        if (!File.Exists(path)) yield break;
        foreach (var raw in File.ReadAllText(path).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains('\0') || !line.EndsWith(" .", StringComparison.Ordinal)) continue;
            yield return line[..^2];
        }
    }

    private static bool[] Indexes(string list, int count)
    {
        var flags = new bool[count];
        foreach (var part in list.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < count) flags[i] = true;
        return flags;
    }

    private static string Join(IEnumerable<int> indexes) => string.Join(",", indexes.Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static string Join(bool[] flags) => Join(Enumerable.Range(0, flags.Length).Where(i => flags[i]));

    /// <summary>
    /// Puts a replaced profile's folder back from the automatic backups, in steps the log records: "a" once whatever
    /// stands in its place is cleared (kept in quarantine when it holds files, deleted only where <paramref name="mayDelete"/>
    /// allows and quarantine is on another drive), "c" once a copy across drives is complete, "u" when done. Run again
    /// after a stop, it goes on from the last step and never takes the complete copy for leftovers.
    /// </summary>
    private void PutBack(int i, JournalMove mv, string label, ProgressLog log, HashSet<string> marks, bool mayDelete, string? keep)
    {
        bool Has(char k) => marks.Contains(k + " " + i);
        if (Has('u')) return;
        if (Directory.Exists(mv.To + Partial)) DeleteTree(mv.To + Partial);   // a forward copy that never finished: the source is whole
        if (!Has('c'))
        {
            if (!Directory.Exists(mv.To))
            {
                // Nothing to put back: it is back already (moved, its mark lost), or it never left.
                if (Directory.Exists(mv.From))
                {
                    log.Mark('u', i, durable: true);
                    return;
                }
                throw new IOException(L.F("The automatic backup of {0} is missing, so its folder cannot be put back. Nothing more was changed.", mv.From));
            }
            if (!Has('a'))
            {
                if (Directory.Exists(mv.From))
                {
                    Require(mv.From);
                    if (!Directory.EnumerateFiles(mv.From, "*", SearchOption.AllDirectories).Any()) DeleteTree(mv.From);
                    else if (_q.CanTake(mv.From)) _q.Move(mv.From, label, GuardIntent.Restore);
                    else if (mayDelete)
                    {
                        // Across drives quarantine cannot take it: a copy is kept with what the undo takes away, then it goes.
                        if (keep != null) CopyTree(mv.From, Path.Combine(keep, Path.GetFileName(mv.From.TrimEnd('\\', '/'))));
                        DeleteTree(mv.From);
                    }
                    else throw new IOException(L.F("{0} is on another drive than the app's data folder, so it cannot go to quarantine. Nothing more was changed.", mv.From));
                }
                log.Mark('a', i, durable: true);
            }
            else if (Directory.Exists(mv.From)) DeleteTree(mv.From);   // a copy back that did not finish
            Require(mv.From);
            if (SameVolume(mv.To, mv.From)) Directory.Move(mv.To, mv.From);
            else
            {
                CopyTree(mv.To, mv.From);
                log.Mark('c', i, durable: true);
                Fire("source-delete", mv.To);
                DeleteTree(mv.To);
            }
        }
        else if (Directory.Exists(mv.To)) DeleteTree(mv.To);   // copied back already: what is left of the backup goes
        RemoveIfEmpty(Path.GetDirectoryName(mv.To));   // AutomaticBackupsDir\<ts>-<profile>: gone once both folders are back
        log.Mark('u', i, durable: true);
    }

    private void RemoveCreatedDirs(RestoreJournalData j)
    {
        foreach (var d in j.CreatedDirs.OrderByDescending(x => x.Length))
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any() && _g.Check(d, GuardIntent.Restore).Allowed)
                Directory.Delete(d);
    }

    // Which moves have begun: those in the log, and those whose files show it. A file moving in to a place that an
    // earlier move clears (a file set aside, a replaced profile's folder moved away) counts only once that earlier move
    // has finished clearing it: until then the file at that place is still this PC's own.
    private static bool[] StartedMoves(RestoreJournalData j, bool[] done)
    {
        var started = new bool[j.Moves.Count];
        var setAside = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var away = new List<(string Root, int Index)>();
        for (var i = 0; i < j.Moves.Count; i++)
        {
            var mv = j.Moves[i];
            if (mv.Kind == "in")
            {
                var guard = setAside.TryGetValue(Path.GetFullPath(mv.To), out var g) ? g : away.Where(a => IsUnder(mv.To, a.Root)).Select(a => a.Index).DefaultIfEmpty(-1).First();
                started[i] = done[i] || ((guard < 0 || (started[guard] && Cleared(j.Moves[guard], done[guard]))) && Started(mv));
                continue;
            }
            started[i] = done[i] || Started(mv);
            if (mv.Kind == "before") setAside[Path.GetFullPath(mv.From)] = i;
            else away.Add((mv.From, i));
        }
        return started;
    }

    private static bool Cleared(JournalMove guard, bool logged) => guard.Kind == "before"
        ? File.Exists(guard.To)   // a set-aside copy appears only whole
        : logged || (Directory.Exists(guard.To) && !Directory.Exists(guard.From));

    private static bool Started(JournalMove mv) => mv.Kind == "autobackup"
        ? !Directory.Exists(mv.From) || Directory.Exists(mv.To) || Directory.Exists(mv.To + Partial)
        : !File.Exists(mv.From) || File.Exists(mv.To) || File.Exists(mv.To + Partial);

    // The old file comes back; the file as it is now (merged, and perhaps changed by Claude since) is kept in "keep".
    private void RevertEdit(JournalEdit e, string keep)
    {
        if (e.Before != null)
        {
            if (!File.Exists(e.Before)) return;   // no copy: the file was never changed
            var bytes = File.ReadAllBytes(e.Before);
            if (e.BeforeSize is { } size && bytes.LongLength != size)
                throw new IOException(L.F("The saved copy of {0} is damaged, so it was not put back. Nothing more was changed.", e.Path));
            Require(e.Path);
            if (File.Exists(e.Path) && !File.ReadAllBytes(e.Path).AsSpan().SequenceEqual(bytes))
                CopyDurable(e.Path, Path.Combine(keep, Path.GetFileName(e.Path)));
            WriteAtomic(e.Path, bytes);
            return;
        }
        if (e.Created && File.Exists(e.Path))
        {
            Require(e.Path);
            MoveFile(e.Path, Path.Combine(keep, Path.GetFileName(e.Path)), settingAside: false);   // this restore made it
        }
    }

    // A restored file leaves its place, kept with what the undo takes away (Claude may have written to it since).
    private void RevertMove(JournalMove mv, RestoreJournalData j, string keep)
    {
        if (mv.Kind == "before")
        {
            PutAsideBack(mv);
            return;
        }
        if (File.Exists(mv.To + Partial)) DeleteFile(mv.To + Partial);
        if (!File.Exists(mv.To)) return;   // never moved, or back already
        if (File.Exists(mv.From))
        {
            // The staged file is still there: the move did not happen (or a copy across drives was not deleted at its
            // source). An exact copy goes; anything else at that place is not this restore's (Claude wrote it) and stays.
            bool same;
            using (var copy = File.OpenRead(mv.To)) same = ConflictResolver.Classify(mv.From, copy) == ConflictKind.Identical;
            if (same) DeleteFile(mv.To);
            return;
        }
        var rel = Path.GetRelativePath(j.StagingDir, mv.From);
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) rel = Path.GetFileName(mv.To);
        Require(mv.To);
        MoveFile(mv.To, FreeIfTaken(Path.Combine(keep, rel)), settingAside: false);
    }

    private static string FreeIfTaken(string path) => File.Exists(path) ? FreeName(path, "kept") : path;

    // A file set aside comes back to its place. When something else is there now (Claude wrote it meanwhile), both are
    // kept: the original goes beside it as "<name>.before-restore.<ext>". Nothing is deleted unless it is an exact copy.
    private void PutAsideBack(JournalMove mv)
    {
        if (File.Exists(mv.To + Partial)) DeleteFile(mv.To + Partial);
        if (!File.Exists(mv.To)) return;   // never set aside, or back already
        if (!File.Exists(mv.From))
        {
            MoveFile(mv.To, mv.From, settingAside: false);
            return;
        }
        bool same;
        using (var s = File.OpenRead(mv.To)) same = ConflictResolver.Classify(mv.From, s) == ConflictKind.Identical;
        if (same) DeleteFile(mv.To);   // a copy across drives whose source was never deleted
        else MoveFile(mv.To, FreeName(mv.From, "before-restore"), settingAside: false);
    }

    private static string FreeName(string path, string tag)
    {
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(dir, name + "." + tag + (n > 1 ? "-" + n : "") + ext);
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static void RemoveIfEmpty(string? dir)
    {
        if (dir != null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    private void Discard(RestoreJournalData j)
    {
        Fire("discard", j.StagingDir);
        DeleteOwn(j.StagingDir);
        DeleteOwn(RestoreJournal.FolderFor(_app.JournalDir, j.Id));
        foreach (var f in new[] { RestoreJournal.PathFor(_app.JournalDir, j.Id), RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id) })
            if (File.Exists(f)) File.Delete(f);
    }

    // ================================================================== moving files

    /// <summary>Moves a file; repeatable after a crash. Across drives it copies to a ".cpm-partial" name first and
    /// flushes it, so a half-copied file is never taken for a whole one and the source goes only once the copy is safe.</summary>
    private void MoveFile(string from, string to, bool settingAside)
    {
        if (File.Exists(to))
        {
            if (!File.Exists(from)) return;   // already moved
            using (var s = File.OpenRead(from))
                if (ConflictResolver.Classify(to, s) == ConflictKind.Identical)
                {
                    s.Dispose();
                    DeleteFile(from);   // the copy finished, the delete did not
                    return;
                }
            if (settingAside) return;   // the old file is set aside and the new one is already in its place
            throw new IOException(L.F("{0} already exists and is not the restored file, so the restore stopped there.", to));
        }
        if (!File.Exists(from)) throw new IOException(L.F("{0} is missing, so the restore cannot go on.", from));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (SameVolume(from, to))
        {
            File.Move(from, to);
            return;
        }
        CopyDurable(from, to);
        Fire("source-delete", from);
        DeleteFile(from);
    }

    private void MoveDir(string from, string to)
    {
        if (Directory.Exists(to))
        {
            if (Directory.Exists(from)) DeleteTree(from);   // the copy across drives finished, the delete did not
            return;
        }
        if (!Directory.Exists(from)) throw new IOException(L.F("{0} is missing, so the restore cannot go on.", from));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (SameVolume(from, to))
        {
            Directory.Move(from, to);
            return;
        }
        var part = to + Partial;
        if (Directory.Exists(part)) DeleteTree(part);
        CopyTree(from, part);
        Directory.Move(part, to);
        Fire("source-delete", from);
        DeleteTree(from);
    }

    private void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            Fire("copy", f);
            CopyDurable(f, Path.Combine(to, Path.GetFileName(f)));
        }
        foreach (var d in Directory.GetDirectories(from))
            if (!SafeFs.IsReparsePoint(d)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Copies to "&lt;to&gt;.cpm-partial", flushes it to the disk, then renames it: the copy exists only whole.</summary>
    private static void CopyDurable(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var part = to + Partial;
        using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(output);
            output.Flush(true);
        }
        File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(from));
        File.Move(part, to, true);
        var keep = File.GetAttributes(from) & (FileAttributes.Hidden | FileAttributes.System);
        if (keep != 0) File.SetAttributes(to, File.GetAttributes(to) | keep);
    }

    // The bytes as they were (a byte-order mark included), written beside the file, flushed, then renamed into place.
    private static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(true);
            }
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    // Read-only files included (SafeFs makes them writable first); it fails loudly when anything is left.
    private void DeleteTree(string path)
    {
        Require(path);
        var r = SafeFs.RemoveTree(path, _g, GuardIntent.Restore, everything: true);
        if (Directory.Exists(path) || File.Exists(path))
            throw new IOException(L.F("{0} could not be removed: {1}", path, string.Join("; ", r.Errors.Take(3))));
    }

    private static void DeleteFile(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) return;
        if (fi.IsReadOnly) fi.IsReadOnly = false;
        fi.Delete();
    }

    // Our own scratch folders (staging, the journal's folder of one restore) only.
    private void DeleteOwn(string dir)
    {
        if (!Directory.Exists(dir)) return;
        var full = Path.GetFullPath(dir);
        if (!IsUnder(full, _app.StagingDir) && !IsUnder(full, _app.JournalDir))
            throw new GuardRefusedException(dir, "not one of the restore's own folders");
        Directory.Delete(full, true);
    }

    private bool SameVolume(string a, string b) =>
        SameVolumeOverride?.Invoke(a, b) ?? string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private sealed class ProgressLog : IDisposable
    {
        private readonly FileStream _fs;

        public ProgressLog(string path)
        {
            _fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            if (_fs.Length > 0) _fs.Write("\n"u8);   // whatever a power cut left at the end stays on its own line
        }

        public void Mark(char kind, int index, bool durable) => Line(kind + " " + index.ToString(CultureInfo.InvariantCulture), durable);

        // Each line ends " ." so a line cut short by a power cut never reads as another, shorter one.
        public void Line(string text, bool durable)
        {
            _fs.Write(Encoding.ASCII.GetBytes(text + " .\n"));
            _fs.Flush(durable);
        }

        public void Dispose() => _fs.Dispose();
    }

    private bool[] DoneMoves(RestoreJournalData j) => Done(j, 'm', j.Moves.Select(x => x.Done).ToArray());

    private bool[] DoneEdits(RestoreJournalData j) => Done(j, 'e', j.Edits.Select(x => x.Done).ToArray());

    private bool[] Done(RestoreJournalData j, char kind, bool[] done)
    {
        foreach (var line in LogLines(RestoreJournal.ProgressPathFor(_app.JournalDir, j.Id)))
        {
            if (line.Length > 2 && line[0] == kind && int.TryParse(line.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < done.Length)
                done[i] = true;
        }
        return done;
    }

    // ================================================================== small helpers

    private bool IsForeign(Manifest m) => m.BackupId.Length == 0 || !ArchiveWriter.ReadWritten(_app).Contains(m.BackupId);

    private DiscoveryResult Discover() => new ProfileDiscovery(_r, _p, _reg).Discover();

    private Profile? FindProfile(RestoreJournalData j) => Discover().Profiles.FirstOrDefault(x => Same(x.Id, j.ProfileId));

    private static Profile FromJournal(RestoreJournalData j) =>
        new(j.ProfileId, j.DisplayName ?? j.ProfileId, ProfileKind.Extra,
            new ProfileLocation(Get(j, "desktop"), Get(j, "config"), Get(j, "global"), Array.Empty<string>(), false),
            Array.Empty<LauncherRef>(), Array.Empty<string>(), null);

    private void Require(string path)
    {
        var r = _g.Check(path, GuardIntent.Restore);
        if (!r.Allowed) throw new GuardRefusedException(path, r.Reason ?? "refused");
    }

    private static JsonObject? ParseObject(string path)
    {
        try { return JsonNode.Parse(File.ReadAllText(path), documentOptions: Lenient) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static bool IsUnder(string path, string root)
    {
        var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        return p.Length > r.Length && p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Set(RestoreJournalData j, string key, string? value)
    {
        if (value != null) j.Data[key] = value;
    }

    private static string? Get(RestoreJournalData j, string key) => j.Data.TryGetValue(key, out var v) ? v : null;

    private static bool IsExpected(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidOperationException or DamagedArchiveException or UnsupportedFormatException
            or WrongPasswordException or JsonException or ArgumentException or InvalidDataException or System.Security.Cryptography.CryptographicException;
}
