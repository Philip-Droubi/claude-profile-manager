// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Cleanup;

/// <summary>
/// Measures and cleans the cleanup items (SPEC §6, R4). Every path an item finds is checked by PathGuard (Clean) and
/// against a deny list of its own before it is counted or touched; nothing is ever reached through a link. Clean checks
/// each gated item again right before acting on it and skips it, with the reason, when a profile started meanwhile.
/// Old sessions are backed up first (the writer reads the file back before naming it); only then do they go to quarantine.
/// </summary>
public sealed class CleanupEngine
{
    // Never offered, whatever an item finds: sign-in, the Cowork VM's disks, and the profile folders themselves.
    private static readonly HashSet<string> DeniedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Local State", ".credentials.json", "sessiondata.vhdx", "rootfs.vhdx", "rootfs.vhdx.zst", "config.json", "Cookies",
    };

    private readonly UserRoots _r;
    private readonly PathGuard _g;
    private readonly Quarantine _q;
    private readonly RunningDetector _run;
    private readonly BackupPlanner _planner;
    private readonly ArchiveWriter _archive;
    private readonly ActivityLog _log;
    private readonly string _backupFolder;
    private readonly HashSet<string> _registered = new(StringComparer.OrdinalIgnoreCase);
    private DiscoveryResult? _d;
    private IReadOnlyDictionary<string, int> _days = new Dictionary<string, int>();

    public CleanupEngine(UserRoots r, PathGuard g, Quarantine q, RunningDetector run, BackupPlanner planner,
        ArchiveWriter archive, ActivityLog log, string backupFolder)
    {
        _r = r;
        _g = g;
        _q = q;
        _run = run;
        _planner = planner;
        _archive = archive;
        _log = log;
        _backupFolder = backupFolder;
    }

    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    /// <summary>The app's own folders (automatic backups, quarantine): the items about them find nothing without it.</summary>
    public AppPaths? App { get; init; }

    /// <summary>Reads shortcuts (the launchers our shortcuts replaced).</summary>
    public IPlatform? Platform { get; init; }

    /// <summary>What a measured row covers now (the details card lists them). Empty before Measure.</summary>
    public IReadOnlyList<string> PathsOf(ItemMeasure m)
    {
        if (_d == null) return Array.Empty<string>();
        var p = m.ProfileId == null ? null : _d.Profiles.FirstOrDefault(x => x.Id == m.ProfileId);
        if (m.ProfileId != null && p == null) return Array.Empty<string>();
        return Paths(m.Item, ContextFor(m, p, _d));
    }

    /// <summary>Tests: what an item finds over every profile, as Measure and Clean see it (guarded unless only shown).</summary>
    internal IReadOnlyList<string> FindAll(CleanupItem item, DiscoveryResult d, IReadOnlyDictionary<string, int>? days = null)
    {
        _days = days ?? new Dictionary<string, int>();
        return Contexts(item, d).SelectMany(ctx => Paths(item, ctx)).ToList();
    }

    /// <summary>Tests: what an item's finder returns over every profile, before the guard.</summary>
    internal IReadOnlyList<string> FindRaw(CleanupItem item, DiscoveryResult d) =>
        Contexts(item, d).SelectMany(ctx => item.Find(ctx)).ToList();

    // ================================================================== measure

    /// <param name="olderThanDays">Item id → the user's age limit; an item not listed uses its own default.</param>
    public IReadOnlyList<ItemMeasure> Measure(IEnumerable<CleanupItem> items, DiscoveryResult d, IReadOnlyDictionary<string, int> olderThanDays, CancelFlag c)
    {
        _d = d;
        _days = olderThanDays;
        var list = new List<ItemMeasure>();
        foreach (var item in items)
            foreach (var ctx in Contexts(item, d))
            {
                c.ThrowIfSet();
                var paths = Paths(item, ctx);
                if (paths.Count == 0) continue;
                long bytes = 0;
                var files = 0;
                foreach (var p in paths)
                {
                    var (b, f) = Size(p, c);
                    bytes += b;
                    files += f;
                }
                list.Add(new ItemMeasure(item, ctx.Profile?.Id, bytes, files, Gate(item, ctx.Profile), ctx.OlderThanDays));
            }
        return list;
    }

    private IEnumerable<CleanupContext> Contexts(CleanupItem item, DiscoveryResult d)
    {
        var days = _days.TryGetValue(item.Id, out var n) ? n : item.DefaultDays;
        var now = Clock();
        switch (item.Scope)
        {
            case CleanupScope.Global:
                yield return new CleanupContext(_r, null, d, _run, days, now, App, Platform);
                break;
            case CleanupScope.PerProfile:
                foreach (var p in d.Profiles) yield return new CleanupContext(_r, p, d, _run, days, now, App, Platform);
                break;
            case CleanupScope.PerConfig:
                foreach (var p in d.Profiles.Where(p => p.Paths.CodeConfig != null).DistinctBy(p => Full(p.Paths.CodeConfig!), StringComparer.OrdinalIgnoreCase))
                    yield return new CleanupContext(_r, p, d, _run, days, now, App, Platform);
                break;
        }
    }

    // What a measured row covers is found again with the age limit that measure used, whatever was measured since.
    private CleanupContext ContextFor(ItemMeasure m, Profile? p, DiscoveryResult d) =>
        new(_r, p, d, _run, m.Item.DefaultDays > 0 && m.OlderThanDays > 0 ? m.OlderThanDays : m.Item.DefaultDays, Clock(), App, Platform);

    // What the item finds, each path allowed by the guard and not denied. Only-shown items are measured, never touched.
    private List<string> Paths(CleanupItem item, CleanupContext ctx)
    {
        Register(item, ctx);
        var found = item.Find(ctx).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (item.Mode == CleanupMode.Info) return found;
        return found.Where(p => !Denied(p, ctx.Discovery) && _g.Check(p, GuardIntent.Clean).Allowed).ToList();
    }

    private void Register(CleanupItem item, CleanupContext ctx)
    {
        if (item.Patterns.Count == 0 || item.Mode == CleanupMode.Info) return;
        var roots = item.Roots != null ? item.Roots(ctx).ToList() : new List<string>();
        if (item.Roots == null)
        {
            var scoped = item.Scope == CleanupScope.PerProfile ? ctx.Profile?.Paths.DesktopData
                : item.Scope == CleanupScope.PerConfig ? ctx.Profile?.Paths.CodeConfig : null;
            if (scoped != null) roots.Add(scoped);
        }
        foreach (var root in roots.Where(Directory.Exists))
            if (_registered.Add(item.Id + "|" + Full(root))) _g.AllowForClean(root, item.Patterns);
    }

    private static bool Denied(string path, DiscoveryResult d)
    {
        var full = Full(path);
        if (DeniedNames.Contains(Path.GetFileName(full))) return true;
        if (full.Split('\\', '/').Any(s => s.Equals("Network", StringComparison.OrdinalIgnoreCase))) return true;
        // A profile's own folder, and the folder that holds the main profile (Claude-Data), are never an item.
        foreach (var p in d.Profiles)
            foreach (var root in new[] { p.Paths.DesktopData, p.Paths.CodeConfig, p.Paths.DesktopData is { } data ? Path.GetDirectoryName(data) : null })
                if (root != null && string.Equals(Full(root), full, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static (long Bytes, int Files) Size(string path, CancelFlag c)
    {
        try
        {
            if (SafeFs.IsReparsePoint(path)) return (0, 1);   // a link is removed as a link: what it points to is not counted
            if (File.Exists(path)) return (new FileInfo(path).Length, 1);
            if (!Directory.Exists(path)) return (0, 0);
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            long bytes = 0;
            var files = 0;
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts))
            {
                if (++files % 512 == 0) c.ThrowIfSet();
                bytes += f.Length;
            }
            return (bytes, files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (0, 0); }
    }

    // A gated item waits: for its profile to close, for the Claude Code sessions of its folder to end, or for every
    // Claude to close. A state that cannot be read blocks too.
    private string? Gate(CleanupItem item, Profile? p)
    {
        if (item.Mode == CleanupMode.Info) return null;
        if (item.NeedsNothingRunning && (_run.AnyClaudeRunning() || (_d?.Profiles.Any(_run.HasLiveCliSession) ?? false)))
            return L.T("Close every Claude window and Claude Code session first");
        if (p == null || !(item.NeedsProfileClosed || item.NeedsNoCliForConfig)) return null;
        var state = _run.GetState(p);
        if (state == RunState.Unknown) return L.F("Could not check whether Claude ({0}) is closed", p.DisplayName);
        if (state == RunState.Running) return L.F("Close Claude ({0}) first", p.DisplayName);
        if (item.NeedsNoCliForConfig && state == RunState.CodeRunning) return L.F("Close the Claude Code sessions of {0} first", p.DisplayName);
        return null;
    }

    // ================================================================== clean

    /// <summary>Cleans the chosen measures. Returns what was removed (Bytes) and what was skipped or failed (Errors).</summary>
    /// <param name="archivePassword">For the backup of old sessions; null makes it without a password.</param>
    public OpCounter Clean(IReadOnlyList<ItemMeasure> selected, string? archivePassword, CancelFlag c, IProgressSink s)
    {
        var d = _d ?? throw new InvalidOperationException("Measure first.");
        var total = new OpCounter();
        // "Deleted items kept for undo" first, so it never takes what this clean puts in quarantine.
        var ordered = selected.Where(m => m.Item.Mode != CleanupMode.Info).OrderBy(m => m.Item.Id == "quarantine" ? 0 : 1).ToList();
        var n = 0;
        foreach (var group in ordered.GroupBy(m => m.Item.Id))
        {
            var itemCount = new OpCounter();
            var who = new List<string>();
            var stopped = false;
            try
            {
                foreach (var m in group)
                {
                    if (m.ProfileId != null) who.Add(m.ProfileId);
                    CleanOne(m, d, archivePassword, c, s, itemCount, ref n, ordered.Count);
                }
            }
            catch (OperationCanceledException)
            {
                stopped = true;
            }
            total.Add(itemCount);
            // One line per item in the history (Help & About), whatever the number of profiles it covered.
            _log.Add("clean", group.Key + (who.Count > 0 ? " (" + string.Join(", ", who) + ")" : "") + ": " + itemCount.Ok + " removed, "
                              + Mb(itemCount.Bytes) + " MB" + (itemCount.Failed > 0 ? ", " + itemCount.Failed + " skipped" : "") + (stopped ? ", stopped" : ""));
            if (stopped)
            {
                // What was done stays done (and is said); the rest is not started.
                total.Errors.Add(L.T("The clean was stopped."));
                return total;
            }
        }
        return total;
    }

    private void CleanOne(ItemMeasure m, DiscoveryResult d, string? archivePassword, CancelFlag c, IProgressSink s, OpCounter total, ref int n, int all)
    {
        {
            c.ThrowIfSet();
            s.Report(new JobProgress(m.Item.Title, n++, all, m.ProfileId));
            var count = total;   // counted as it goes: a stop keeps what was already done
            var p = m.ProfileId == null ? null : d.Profiles.FirstOrDefault(x => x.Id == m.ProfileId);
            if (m.ProfileId != null && p == null)
                Skip(count, L.F("The profile {0} was not found. Press F5 and try again.", m.ProfileId));
            else if (Gate(m.Item, p) is { } reason)
                Skip(count, reason);   // SPEC R4: checked again right before acting
            else
            {
                var ctx = ContextFor(m, p, d);
                switch (m.Item.Mode)
                {
                    case CleanupMode.DeleteFiles when m.Item.Id == "quarantine":
                        EmptyQuarantine(m.Item, ctx, count);
                        break;
                    case CleanupMode.DeleteFiles:
                        foreach (var path in Paths(m.Item, ctx)) count.Add(SafeFs.RemoveTree(path, _g, GuardIntent.Clean));
                        break;
                    case CleanupMode.Quarantine:
                        foreach (var path in Paths(m.Item, ctx)) ToQuarantine(path, m.Item.Title, count);
                        break;
                    case CleanupMode.ArchiveThenQuarantine:
                        CleanOldSessions(m.Item, ctx, archivePassword, c, s, count);
                        break;
                }
            }
        }
    }

    private static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    private static void Skip(OpCounter count, string reason)
    {
        count.Failed++;
        count.Errors.Add(reason);
    }

    private void ToQuarantine(string path, string label, OpCounter count)
    {
        try
        {
            var e = _q.Move(path, label, GuardIntent.Clean);
            count.Ok++;
            count.Bytes += e.Bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Skip(count, e.Message);
        }
    }

    private void EmptyQuarantine(CleanupItem item, CleanupContext ctx, OpCounter count)
    {
        var before = Paths(item, ctx).Sum(p => Size(p, new CancelFlag()).Bytes);
        count.Ok += _q.PurgeAll();
        // What is still there (in use, or not in the index): removed for good too.
        foreach (var holder in Paths(item, ctx))
        {
            var r = SafeFs.RemoveTree(holder, _g, GuardIntent.Clean, everything: true);
            if (r.Failed > 0) count.Add(new OpCounter { Failed = r.Failed });
            count.Errors.AddRange(r.Errors);
        }
        count.Bytes += before - Paths(item, ctx).Sum(p => Size(p, new CancelFlag()).Bytes);
    }

    // SPEC C3: the old sessions of a profile go into one backup first (with the password when there is one). Only when
    // that backup was written and read back do their files go to quarantine, each session whole: its record and notes
    // first, so a record never stays behind pointing at a transcript that is gone.
    private void CleanOldSessions(CleanupItem item, CleanupContext ctx, string? password, CancelFlag c, IProgressSink s, OpCounter count)
    {
        var p = ctx.Profile!;
        var sets = Finders.OldSessionSets(ctx)
            .Where(x => x.Paths.All(path => !Denied(path, ctx.Discovery) && _g.Check(path, GuardIntent.Clean).Allowed)).ToList();
        // Quarantine moves within its drive only: a session with a file on another drive would be split. It stays whole.
        var far = sets.Where(x => x.Paths.Any(path => !_q.CanTake(path))).ToList();
        foreach (var (session, paths) in far)
            Skip(count, L.F("{0} is on another drive than the app's data, so it cannot be kept for undo. That session was left as it is.",
                paths.First(path => !_q.CanTake(path))));
        sets = sets.Except(far).ToList();
        if (sets.Count == 0) return;
        var req = new BackupRequest(new[] { p }, BackupPreset.SessionsAndSettings, sets.Select(x => x.Session.Id).ToList(), _backupFolder, password,
            IncludeFileHistory: true, IncludeCoworkFiles: false, SkipDesktopParts: false);
        BackupResult made;
        try
        {
            var plan = _planner.Plan(req, c);
            if (plan.Blockers.Count > 0)
            {
                Skip(count, L.F("The old sessions of {0} were not backed up, so nothing was removed: {1}", p.DisplayName, string.Join(" ", plan.Blockers)));
                return;
            }
            made = _archive.Write(req, plan, c, s);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or DamagedArchiveException)
        {
            Skip(count, L.F("The old sessions of {0} were not backed up, so nothing was removed: {1}", p.DisplayName, e.Message));
            return;
        }
        _log.Add("backup", "old sessions of " + p.Id + " before cleaning");
        // SPEC R4: the backup can take long; the profile may have been opened meanwhile. Checked again before any move.
        if (Gate(item, p) is { } now)
        {
            Skip(count, L.F("The old sessions of {0} were backed up to {1}, but not moved: {2}", p.DisplayName, Path.GetFileName(made.ArchivePath), now));
            return;
        }
        foreach (var (session, paths) in sets)
        {
            c.ThrowIfSet();
            // Only what the backup holds goes: a file it could not read (or app data it left out) keeps its session here.
            var names = paths.Select(x => Directory.Exists(x) ? Path.GetFileName(x) : Path.GetFileNameWithoutExtension(x)).ToList();
            if (made.Skipped.Any(sk => names.Any(nm => sk.Contains(nm, StringComparison.OrdinalIgnoreCase)))
                || (made.DesktopDropped && paths.Any(IsRecordOrNotes)))
            {
                Skip(count, L.F("A file of the session {0} could not be backed up, so it was left as it is.", session.Title ?? session.Id));
                continue;
            }
            if (session.CliSessionId != null && _run.IsCliSessionLive(p, session.CliSessionId))
            {
                Skip(count, L.F("The session {0} is open in Claude Code, so it was left as it is.", session.Title ?? session.Id));
                continue;
            }
            var label = L.F("Old session: {0}", session.Title ?? session.Id);
            var first = paths.Where(IsRecordOrNotes).ToList();
            var rest = paths.Except(first, StringComparer.OrdinalIgnoreCase).ToList();
            var ok = true;
            foreach (var path in first)
            {
                var before = count.Failed;
                ToQuarantine(path, label, count);
                if (count.Failed > before) { ok = false; break; }
            }
            if (!ok) continue;   // the record stayed: its transcript stays with it
            foreach (var path in rest) ToQuarantine(path, label, count);
        }
    }

    private static bool IsRecordOrNotes(string path)
    {
        var parts = Full(path).Split('\\', '/');
        return parts.Any(x => x.Equals("claude-code-sessions", StringComparison.OrdinalIgnoreCase) || x.Equals("side-session-notes", StringComparison.OrdinalIgnoreCase));
    }

    private static string Full(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
}
