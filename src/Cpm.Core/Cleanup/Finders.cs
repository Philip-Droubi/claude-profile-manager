// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Restore;
using Cpm.Core.Sessions;

namespace Cpm.Core.Cleanup;

/// <summary>
/// What each cleanup item finds (SPEC §6 C1–C3; the places are those of research/1). Finders only read: every path
/// they return still goes through PathGuard.Check(path, GuardIntent.Clean) before anything is done to it. A folder
/// that cannot be read finds nothing.
/// </summary>
public static partial class Finders
{
    private static readonly EnumerationOptions Flat = new() { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = 0 };
    private static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static readonly string[] DesktopCacheNames =
    {
        "Cache", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "DawnGraphiteCache", "DawnWebGPUCache", "GPUPersistentCache",
        "Crashpad", "VideoDecodeStats", "sentry",
    };

    [GeneratedRegex(@"^Claude-.+-OldBackup-.+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OldBackupFolder();

    // ------------------------------------------------------------------ helpers

    private static List<FileSystemInfo> Entries(string? dir)
    {
        if (dir == null || !Directory.Exists(dir)) return new List<FileSystemInfo>();
        try { return new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Flat).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<FileSystemInfo>(); }
    }

    private static IEnumerable<string> Dirs(string? dir) => Entries(dir).OfType<DirectoryInfo>().Select(d => d.FullName);

    private static IEnumerable<string> Files(string? dir, string pattern = "*")
    {
        if (dir == null || !Directory.Exists(dir)) return Array.Empty<string>();
        try { return Directory.EnumerateFiles(dir, pattern, Flat).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static DateTime LastWrite(string path) => Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);

    private static bool OlderThan(string path, CleanupContext c) => c.OlderThanDays <= 0 || LastWrite(path) < c.Now.AddDays(-c.OlderThanDays);

    /// <summary>The newest time anything in it was written: a folder's own date changes only when an entry is added
    /// directly in it, so a file written today deep inside an "old" folder would be lost.</summary>
    internal static DateTime NewestWrite(string path)
    {
        var newest = LastWrite(path);
        if (!Directory.Exists(path) || Safety.SafeFs.IsReparsePoint(path)) return newest;
        try
        {
            foreach (var e in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Deep))
                if (e.LastWriteTimeUtc > newest) newest = e.LastWriteTimeUtc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MaxValue; }   // unknown: not old
        return newest;
    }

    private static bool AllOlderThan(string path, CleanupContext c) => c.OlderThanDays <= 0 || NewestWrite(path) < c.Now.AddDays(-c.OlderThanDays);

    /// <summary>Claude's package folders (LocalCache of each Claude_* package): the Store install virtualises there.</summary>
    internal static IEnumerable<string> PackageCaches(CleanupContext c, string localOrRoaming) =>
        Dirs(Path.Combine(c.Roots.LocalAppData, "Packages"))
            .Where(d => Path.GetFileName(d).StartsWith("Claude_", StringComparison.OrdinalIgnoreCase))
            .Select(d => Path.Combine(d, "LocalCache", localOrRoaming))
            .Where(Directory.Exists);

    // ------------------------------------------------------------------ Safe

    public static IEnumerable<string> DesktopCaches(CleanupContext c)
    {
        var data = c.Profile?.Paths.DesktopData;
        if (data == null) return Array.Empty<string>();
        return DesktopCacheNames.Select(n => Path.Combine(data, n)).Where(Exists).ToList();
    }

    public static IEnumerable<string> OldLogs(CleanupContext c)
    {
        var found = new List<string>();
        foreach (var dir in c.Profile?.Paths.LogDirs ?? Array.Empty<string>())
        {
            if (!Directory.Exists(dir)) continue;
            try { found.AddRange(Directory.EnumerateFiles(dir, "*.log", Deep).Where(f => OlderThan(f, c))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>The relative places code-temp finds in a Claude Code folder.</summary>
    public static readonly string[] CodeTempPatterns =
    {
        "shell-snapshots", "session-env/*", "telemetry/*", "cache/model-catalog", "plugins/plugin-directory-cache*.json",
        "mcp-needs-auth-cache.json", "sessions/*.json", "sessions/*.key",
    };

    public static IEnumerable<string> CodeTemp(CleanupContext c)
    {
        var cfg = c.Profile?.Paths.CodeConfig;
        if (cfg == null || !Directory.Exists(cfg)) return Array.Empty<string>();
        var found = new List<string>();
        void Add(string p) { if (Exists(p)) found.Add(p); }
        Add(Path.Combine(cfg, "shell-snapshots"));
        foreach (var d in Dirs(Path.Combine(cfg, "session-env")))
            if (Entries(d).Count == 0) found.Add(d);   // only empty ones: a running session keeps its environment there
        found.AddRange(Entries(Path.Combine(cfg, "telemetry")).Select(e => e.FullName));
        Add(Path.Combine(cfg, "cache", "model-catalog"));
        found.AddRange(Files(Path.Combine(cfg, "plugins"), "plugin-directory-cache*.json"));
        Add(Path.Combine(cfg, "mcp-needs-auth-cache.json"));
        // sessions\<pid>.json and <pid>.<sha256>.key of sessions whose process is gone.
        foreach (var f in Files(Path.Combine(cfg, "sessions")))
        {
            var name = Path.GetFileName(f);
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            if (dot <= 0 || !int.TryParse(name[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) continue;
            if (!(name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".key", StringComparison.OrdinalIgnoreCase))) continue;
            if (!c.Running.IsAlive(pid)) found.Add(f);
        }
        return found;
    }

    public static IEnumerable<string> TempClaude(CleanupContext c) =>
        Entries(Path.Combine(c.Roots.Temp, "claude")).Select(e => e.FullName).Where(p => AllOlderThan(p, c)).ToList();

    public static IEnumerable<string> CliNodejsCache(CleanupContext c) =>
        PackageCaches(c, "Local").SelectMany(lc => Entries(Path.Combine(lc, "claude-cli-nodejs", "Cache")))
            .Select(e => e.FullName).Where(p => AllOlderThan(p, c)).ToList();

    /// <summary>Logs-only folders of deleted profiles, and launchers that open nothing. A Claude-* folder that holds
    /// anything but logs (an Explorer copy of a profile, another program's folder) is never taken for one.</summary>
    public static IEnumerable<string> Leftovers(CleanupContext c) =>
        c.Discovery.Leftovers.SelectMany(l => l.Paths).Where(p => Directory.Exists(p) && LogsOnly(p))
            .Concat(c.Discovery.OrphanLaunchers.Select(l => l.Path).Where(File.Exists))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Only a "logs" folder and *.log files at the top (what Claude leaves in %LOCALAPPDATA%\Claude-<name>).
    private static bool LogsOnly(string dir)
    {
        if (Safety.SafeFs.IsReparsePoint(dir)) return false;
        foreach (var e in Entries(dir))
        {
            if (e is DirectoryInfo d && d.Name.Equals("logs", StringComparison.OrdinalIgnoreCase) && !Safety.SafeFs.IsReparsePoint(d.FullName)) continue;
            if (e is FileInfo f && f.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
            return false;
        }
        return !LayoutProbe.HasProfileFiles(dir);
    }

    /// <summary>Old VBS launchers of profiles that have one of our shortcuts ("--launch &lt;id&gt;"). A VBS that a shortcut
    /// still starts is never offered: the profile's shortcuts include old ones that point at the script.</summary>
    public static IEnumerable<string> ReplacedLaunchers(CleanupContext c)
    {
        if (c.Platform == null) return Array.Empty<string>();
        var orphans = c.Discovery.OrphanLaunchers.Select(l => l.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        foreach (var p in c.Discovery.Profiles)
        {
            var specs = p.Shortcuts.Select(link => { try { return c.Platform.ReadShortcut(link); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } })
                .OfType<Platform.ShortcutSpec>().ToList();
            var ours = specs.Any(s =>
            {
                var args = Platform.CommandLine.Split(s.Arguments);
                var i = args.ToList().FindIndex(a => a.Equals("--launch", StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i + 1 < args.Count && args[i + 1].Equals(p.Id, StringComparison.OrdinalIgnoreCase);
            });
            if (!ours) continue;
            foreach (var l in p.Launchers.Where(l => l.Kind == LauncherKind.OldVbs && !l.Broken && File.Exists(l.Path) && !orphans.Contains(l.Path)))
                if (!specs.Any(s => s.Arguments.Contains(l.Path, StringComparison.OrdinalIgnoreCase) || s.Target.Equals(l.Path, StringComparison.OrdinalIgnoreCase)))
                    found.Add(l.Path);
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Where .claude.json and its temporary copies are: the home folder for the main profile.</summary>
    internal static string? GlobalStateFolder(CleanupContext c) =>
        c.Profile?.Paths.CodeGlobalState is { } g ? Path.GetDirectoryName(g) : null;

    public static IEnumerable<string> StateCopies(CleanupContext c)
    {
        var found = new List<string>();
        if (GlobalStateFolder(c) is { } dir) found.AddRange(Files(dir, ".claude.json.tmp.*"));
        var cfg = c.Profile?.Paths.CodeConfig;
        if (cfg != null)
            found.AddRange(Files(Path.Combine(cfg, "backups"), ".claude.json.backup.*")
                .OrderByDescending(f => BackupStamp(f)).ThenByDescending(File.GetLastWriteTimeUtc).Skip(3));   // the newest 3 stay
        return found;
    }

    private static long BackupStamp(string file) =>
        long.TryParse(Path.GetFileName(file)[".claude.json.backup.".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var ms) ? ms : 0;

    public static IEnumerable<string> PartialDownloads(CleanupContext c)
    {
        var code = c.Profile?.Paths.DesktopData is { } data ? Path.Combine(data, "claude-code") : null;
        return Dirs(code).SelectMany(v => Files(v, "download.*.partial")).ToList();
    }

    // ------------------------------------------------------------------ Your call

    private sealed record CodeCopy(string Folder, Version Version, bool Complete);

    private static List<CodeCopy> CodeCopies(CleanupContext c)
    {
        var code = c.Profile?.Paths.DesktopData is { } data ? Path.Combine(data, "claude-code") : null;
        var list = new List<CodeCopy>();
        foreach (var v in Dirs(code))
        {
            if (SafeFsLink(v) || !Version.TryParse(Path.GetFileName(v), out var version)) continue;   // a folder we do not understand stays
            // Complete: some <hash> folder holds the program and Claude's ".verified" marker. A partial download never is.
            var complete = Dirs(v).Any(h => (File.Exists(Path.Combine(h, "claude.exe")) || File.Exists(Path.Combine(h, "claude")))
                                            && File.Exists(Path.Combine(h, ".verified")));
            list.Add(new CodeCopy(v, version, complete));
        }
        return list;
    }

    private static bool SafeFsLink(string path) => Safety.SafeFs.IsReparsePoint(path);

    /// <summary>The copy Claude uses: the highest version that is complete.</summary>
    internal static string? CurrentCodeCopy(CleanupContext c) =>
        CodeCopies(c).Where(x => x.Complete).OrderByDescending(x => x.Version).FirstOrDefault()?.Folder;

    public static IEnumerable<string> OldClaudeCode(CleanupContext c)
    {
        var copies = CodeCopies(c);
        var current = copies.Where(x => x.Complete).OrderByDescending(x => x.Version).FirstOrDefault();
        if (current == null) return Array.Empty<string>();   // no complete copy: nothing is offered
        var pins = PinnedVersions(c);
        // Only copies older than the current one: a newer folder may be an update being downloaded.
        return copies.Where(x => x.Version < current.Version && !pins.Contains(x.Version.ToString())).Select(x => x.Folder).ToList();
    }

    // Sessions can pin a Claude Code version (cliBinaryPin in their record): that copy stays.
    private static HashSet<string> PinnedVersions(CleanupContext c)
    {
        var pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var records = c.Profile?.Paths.DesktopData is { } data ? Path.Combine(data, "claude-code-sessions") : null;
        if (records == null || !Directory.Exists(records)) return pins;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(records, "local_*.json", Deep).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return pins; }
        foreach (var f in files)
        {
            try
            {
                using var s = Safety.SafeFs.OpenShared(f);
                using var doc = JsonDocument.Parse(s);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("cliBinaryPin", out var pin)) continue;
                if (pin.ValueKind == JsonValueKind.String && pin.GetString() is { Length: > 0 } v) pins.Add(Trim(v));
                else if (pin.ValueKind == JsonValueKind.Object && pin.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.String)
                    pins.Add(Trim(ver.GetString() ?? ""));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return pins;
        static string Trim(string v) => Version.TryParse(v, out var parsed) ? parsed.ToString() : v;
    }

    public static IEnumerable<string> OldFileHistory(CleanupContext c)
    {
        var cfg = c.Profile?.Paths.CodeConfig;
        return cfg == null ? Array.Empty<string>() : Dirs(Path.Combine(cfg, "file-history")).Where(d => OlderThan(d, c)).ToList();
    }

    /// <summary>Old sessions, each with every file that belongs to it (SPEC C3): the transcript and its folder, the earlier
    /// transcripts grouped under it, its record, its side notes and its file history. Cowork sessions are not offered.</summary>
    public static IReadOnlyList<(SessionInfo Session, IReadOnlyList<string> Paths)> OldSessionSets(CleanupContext c)
    {
        var p = c.Profile;
        if (p == null || c.OlderThanDays <= 0) return Array.Empty<(SessionInfo, IReadOnlyList<string>)>();
        IReadOnlyList<SessionInfo> all;
        try { all = new SessionIndex(c.Roots, () => c.Now).Build(p, AccountReader.Read(p), new CancelFlag()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<(SessionInfo, IReadOnlyList<string>)>(); }
        var cutoff = c.Now.AddDays(-c.OlderThanDays);
        var sets = new List<(SessionInfo, IReadOnlyList<string>)>();
        foreach (var s in all.Where(s => s.Kind != SessionKind.Cowork && s.LastActivityUtc is { } last && last < cutoff))
        {
            var paths = SessionPaths(p, s);
            // The record's date is the Code tab's; a session continued with "claude --resume" only writes its transcript.
            if (paths.Count > 0 && paths.All(x => NewestWrite(x) < cutoff)) sets.Add((s, paths));
        }
        return sets;
    }

    internal static List<string> SessionPaths(Profile p, SessionInfo s)
    {
        var paths = new List<string>();
        void Add(string path) { if (Exists(path) && !paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path); }
        var ids = s.TranscriptIds is { Count: > 0 } t ? t
            : s.TranscriptPath != null ? new[] { Path.GetFileNameWithoutExtension(s.TranscriptPath) } : Array.Empty<string>();
        var folder = s.TranscriptPath != null ? Path.GetDirectoryName(s.TranscriptPath) : null;
        foreach (var id in ids)
        {
            if (folder != null)
            {
                Add(Path.Combine(folder, id + ".jsonl"));
                Add(Path.Combine(folder, id));
            }
            if (p.Paths.CodeConfig != null) Add(Path.Combine(p.Paths.CodeConfig, "file-history", id));
        }
        if (s.Kind == SessionKind.DesktopCode && p.Paths.DesktopData is { } data)
        {
            if (s.AccountFolder != null) Add(Path.Combine(data, "claude-code-sessions", s.AccountFolder, s.Id + ".json"));
            Add(Path.Combine(data, "side-session-notes", s.Id));
        }
        return paths;
    }

    public static IEnumerable<string> OldSessions(CleanupContext c) => OldSessionSets(c).SelectMany(x => x.Paths).ToList();

    /// <summary>An automatic backup is kept at least as long as the undo of its restore (7 days).</summary>
    public const int AutoBackupMinDays = 7;

    public static IEnumerable<string> OldAutoBackups(CleanupContext c)
    {
        if (c.App == null) return Array.Empty<string>();
        var cutoff = c.Now.AddDays(-Math.Max(c.OlderThanDays, AutoBackupMinDays));
        // What a restore still needs: an unfinished one (Finish or Undo at start), an undo under way, or one finished
        // in the last 7 days (its undo brings the replaced profile back from here).
        var needed = new List<string>();
        foreach (var j in RestoreJournal.LoadAll(c.App.JournalDir))
            if (j.FinishedUtc == null || RestoreJournal.IsUndoing(j) || c.Now - j.FinishedUtc.Value <= TimeSpan.FromDays(AutoBackupMinDays))
                needed.AddRange(j.Moves.Where(m => m.Kind == "autobackup").Select(m => Path.GetFullPath(m.To).TrimEnd('\\', '/')));
        bool Needed(string dir)
        {
            var full = Path.GetFullPath(dir).TrimEnd('\\', '/');
            return needed.Any(n => n.Equals(full, StringComparison.OrdinalIgnoreCase) || n.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }
        // Named <yyyyMMdd-HHmmss>-<profile> when made; the folder's own dates are those of the profile it holds.
        return Dirs(c.App.AutomaticBackupsDir).Where(d => !Needed(d)).Where(d =>
        {
            var name = Path.GetFileName(d);
            return name.Length >= 15 && DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var made) && made < cutoff;
        }).ToList();
    }

    public static IEnumerable<string> QuarantineHolders(CleanupContext c) =>
        c.App == null ? Array.Empty<string>() : Dirs(c.App.QuarantineDir).ToList();

    public static IEnumerable<string> OldBackupFolders(CleanupContext c) =>
        Dirs(c.Roots.Desktop).Where(d => OldBackupFolder().IsMatch(Path.GetFileName(d))).ToList();

    // ------------------------------------------------------------------ Only shown

    public static IEnumerable<string> CoworkVm(CleanupContext c) =>
        c.Profile?.Paths.DesktopData is { } data && Directory.Exists(Path.Combine(data, "vm_bundles")) ? new[] { Path.Combine(data, "vm_bundles") } : Array.Empty<string>();

    public static IEnumerable<string> ClaudeCodeCurrent(CleanupContext c) =>
        CurrentCodeCopy(c) is { } current ? new[] { current } : Array.Empty<string>();

    public static IEnumerable<string> PackageOtherApps(CleanupContext c) =>
        PackageCaches(c, "Roaming").Concat(PackageCaches(c, "Local"))
            .SelectMany(Entries)
            // Claude's own: its folders, the sign-in key store Windows keeps there (Microsoft\Crypto) and its markers.
            .Where(e => !e.Name.StartsWith("claude", StringComparison.OrdinalIgnoreCase) && !e.Name.StartsWith('.')
                        && !e.Name.Equals("Microsoft", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.FullName).ToList();

    public static IEnumerable<string> LargestSessions(CleanupContext c)
    {
        var p = c.Profile;
        if (p == null) return Array.Empty<string>();
        try
        {
            return new SessionIndex(c.Roots, () => c.Now).Build(p, AccountReader.Read(p), new CancelFlag())
                .Where(s => s.TranscriptPath != null && File.Exists(s.TranscriptPath)).OrderByDescending(s => s.Bytes).Take(10)
                .Select(s => s.TranscriptPath!).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}
