// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Platform;

namespace Cpm.Core.Claude;

public enum RunState { Closed, Running, CodeRunning, Unknown }

/// <summary>
/// Is this profile's Claude running? The lockfile first, then the processes and their --user-data-dir. The main
/// profile's top process has no flag, so it is recognised through its children. Claude Code CLI processes (also named
/// claude.exe) are not Desktop. When nothing can be read for sure, the answer is Unknown, which blocks changes.
/// </summary>
public sealed class RunningDetector
{
    private static readonly TimeSpan WmiTimeout = TimeSpan.FromSeconds(3);
    private readonly IPlatform _p;
    private readonly string? _mainData;
    private readonly StringComparison _cmp;
    private readonly Func<string, string?> _readLink;

    /// <param name="readLink">Reads a symbolic link's target (the Mac SingletonLock); tests pass their own.</param>
    public RunningDetector(IPlatform p, string? mainDesktopData, Func<string, string?>? readLink = null)
    {
        _p = p;
        _mainData = mainDesktopData;
        _readLink = readLink ?? LockProbe.ReadLink;
        _cmp = p.Os == Paths.OsKind.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    public RunState GetState(Profile profile)
    {
        if (_p.Os == Paths.OsKind.Mac) return MacState(profile);
        bool? held = profile.Paths.DesktopData != null ? LockProbe.IsHeld(profile.Paths.DesktopData, _p.Os, _p.IsProcessAlive) : false;
        if (held == true) return RunState.Running;

        var all = _p.ClaudeProcesses(WmiTimeout, out var timedOut);
        if (timedOut) return RunState.Unknown;
        if (DesktopProcesses(profile, all).Count > 0) return RunState.Running;
        if (CliRunning(profile, all)) return RunState.CodeRunning;
        return held == null ? RunState.Unknown : RunState.Closed;
    }

    /// <summary>
    /// The Mac (preview): running when a Claude process has this profile's folder (for the main profile, also any Claude
    /// app without a folder), or when the SingletonLock names a live Claude. Closed when the lock names a pid that is
    /// gone (a crash), or when there is no lock and no Claude process for the profile: Chromium deletes the lock on a
    /// normal quit. Anything else (a lock that cannot be read, a live pid that is not Claude) is Unknown, which blocks
    /// the desktop parts of backup and restore.
    /// </summary>
    private RunState MacState(Profile profile)
    {
        var all = _p.ClaudeProcesses(WmiTimeout, out var timedOut);
        if (timedOut) return RunState.Unknown;
        if (DesktopProcesses(profile, all).Count > 0) return RunState.Running;
        if (IsMainProfile(profile) && all.Any(p => IsClaudeApp(p) && CommandLine.UserDataDir(p.CommandLine) == null))
            return RunState.Running;   // the main app carries no --user-data-dir
        var lockPath = profile.Paths.DesktopData == null ? null : Path.Combine(profile.Paths.DesktopData, "SingletonLock");
        var target = lockPath == null ? null : _readLink(lockPath);
        var lockExists = target != null || (lockPath != null && File.Exists(lockPath));
        var pid = lockPath == null ? null : LockProbe.MacLockPid(lockPath, _readLink);
        var alive = pid is int lockPid && _p.IsProcessAlive(lockPid);
        if (alive && all.Any(p => p.Pid == pid && IsClaudeApp(p))) return RunState.Running;
        // Callers read CodeRunning as "desktop closed" too, so it needs a confirmed closed desktop.
        var desktopClosed = pid != null ? !alive : !lockExists;
        if (CliRunning(profile, all)) return desktopClosed ? RunState.CodeRunning : RunState.Unknown;
        return desktopClosed ? RunState.Closed : RunState.Unknown;
    }

    private bool IsMainProfile(Profile profile) => profile.Kind == ProfileKind.Main || SamePath(profile.Paths.DesktopData, _mainData);

    private static bool IsClaudeApp(ProcInfo p) => p.ExePath != null && p.ExePath.Contains("/Claude.app/", StringComparison.Ordinal);

    /// <summary>True while any Claude runs (a Desktop window or a Claude Code session), and when that cannot be read.</summary>
    public bool AnyClaudeRunning()
    {
        var all = _p.ClaudeProcesses(WmiTimeout, out var timedOut);
        // crashpad_handler.exe is also Chrome's, Edge's, ...: only Claude's counts.
        return timedOut || all.Any(p => !IsCrashpad(p) || Mentions(p, "claude"));
    }

    private static bool IsCrashpad(ProcInfo p) =>
        p.ExePath != null && Path.GetFileName(p.ExePath).Equals("crashpad_handler.exe", StringComparison.OrdinalIgnoreCase);

    private static bool Mentions(ProcInfo p, string word) =>
        (p.ExePath?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false) || (p.CommandLine?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>True while a process named in &lt;config&gt;\sessions\&lt;pid&gt;.json is alive: a Claude Code session of this
    /// profile's folder, also one that runs as node.exe (an npm install), which the process list does not show.</summary>
    public bool HasLiveCliSession(Profile profile)
    {
        var dir = profile.Paths.CodeConfig == null ? null : Path.Combine(profile.Paths.CodeConfig, "sessions");
        if (dir == null || !Directory.Exists(dir)) return false;
        try
        {
            return Directory.EnumerateFiles(dir, "*.json").Any(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var pid) && _p.IsProcessAlive(pid));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }   // unknown: blocks
    }

    public bool IsAlive(int pid) => _p.IsProcessAlive(pid);

    public IReadOnlyList<ProcInfo> ProcessesOf(Profile profile) =>
        DesktopProcesses(profile, _p.ClaudeProcesses(WmiTimeout, out _));

    private List<ProcInfo> DesktopProcesses(Profile profile, IReadOnlyList<ProcInfo> all)
    {
        var data = profile.Paths.DesktopData;
        if (data == null) return new List<ProcInfo>();
        var desktop = all.Where(p => !IsCli(p)).ToList();
        var mine = desktop.Where(p => SamePath(CommandLine.UserDataDir(p.CommandLine), data)).ToList();
        if (profile.Kind == ProfileKind.Main || SamePath(data, _mainData))
        {
            // The main Claude.exe carries no flag; its children name the main data folder.
            var childParents = mine.Select(p => p.ParentPid).ToHashSet();
            mine.AddRange(desktop.Where(p => CommandLine.UserDataDir(p.CommandLine) == null && childParents.Contains(p.Pid)));
        }
        return mine.DistinctBy(p => p.Pid).ToList();
    }

    private bool IsCli(ProcInfo p) =>
        p.ExePath != null && (p.ExePath.Contains(@"\claude-code\", _cmp) || p.ExePath.Contains("/claude-code/", _cmp));

    /// <summary>A Claude Code session writes &lt;config&gt;\sessions\&lt;pid&gt;.json while it runs.</summary>
    private bool CliRunning(Profile profile, IReadOnlyList<ProcInfo> all)
    {
        var dir = profile.Paths.CodeConfig == null ? null : Path.Combine(profile.Paths.CodeConfig, "sessions");
        if (dir == null || !Directory.Exists(dir)) return false;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir, "*.json").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        foreach (var file in files)
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var pid)) continue;
            if (!_p.IsProcessAlive(pid)) continue;
            // A reused pid belongs to a process that started after the session did.
            var proc = all.FirstOrDefault(p => p.Pid == pid);
            var started = SessionStart(file);
            if (proc?.StartUtc != null && started != null && proc.StartUtc > started.Value.AddMinutes(1)) continue;
            return true;
        }
        return false;
    }

    /// <summary>True while a live Claude Code process has &lt;config&gt;\sessions\&lt;pid&gt;.json naming this session.</summary>
    public bool IsCliSessionLive(Profile profile, string cliSessionId)
    {
        var dir = profile.Paths.CodeConfig == null ? null : Path.Combine(profile.Paths.CodeConfig, "sessions");
        if (dir == null || !Directory.Exists(dir)) return false;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var pid) || !_p.IsProcessAlive(pid)) continue;
                if (string.Equals(SessionIdOf(file), cliSessionId, StringComparison.Ordinal)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    private static string? SessionIdOf(string file)
    {
        try
        {
            var r = new Utf8JsonReader(File.ReadAllBytes(file));
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return null;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var isId = r.ValueTextEquals("sessionId");
                r.Read();
                if (isId && r.TokenType == JsonTokenType.String) return r.GetString();
                r.Skip();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static DateTime? SessionStart(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            if (doc.RootElement.TryGetProperty("startedAt", out var s) && s.TryGetInt64(out var ms))
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    private bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), _cmp); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
