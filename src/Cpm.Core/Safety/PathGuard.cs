// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.RegularExpressions;
using Cpm.Core.Paths;

namespace Cpm.Core.Safety;

/// <summary>
/// The one gate every delete, move and write goes through (SPEC R1, R2, R3). It refuses by default: each intent has a
/// short list of allowed places, the main profile's folders are never deleted or moved, and nothing is reached through
/// a link. Paths are compared without case on Windows and with case on Mac.
/// </summary>
public sealed class PathGuard
{
    public const string AppShortcutName = "Profile Manager for Claude.lnk";
    public const string StartMenuFolderName = "Claude Profiles";

    private static readonly string[] CleanNeverNames = { ".credentials.json", "Local State", "sessiondata.vhdx" };
    private static readonly string[] WriteNames = { "settings.json", ".claude.json", "claude_desktop_config.json" };
    private static readonly Regex OldBackupFolder = new("^Claude-.+-OldBackup-.+$", RegexOptions.IgnoreCase);

    private readonly UserRoots _r;
    private readonly AppPaths _app;
    private readonly string? _mainData;
    private readonly string? _mainConfig;
    private readonly string _mainGlobal;
    private readonly string _pfn;
    private readonly string _appExe;
    private readonly Func<string, string?>? _lnkTarget;
    private readonly StringComparison _cmp;
    private readonly List<(string Root, Regex[][] Patterns)> _clean = new();
    private readonly object _lock = new();
    private string? _cowork;

    private PathGuard(UserRoots roots, AppPaths app, string? mainData, string? mainConfig, string pfn, string appExe,
        Func<string, string?>? lnkTarget)
    {
        _cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _r = roots;
        _app = app;
        _mainData = string.IsNullOrEmpty(mainData) ? null : Norm(mainData);
        _mainConfig = string.IsNullOrEmpty(mainConfig) ? null : Norm(mainConfig);
        var defaultConfig = Norm(Path.Combine(roots.Home, ".claude"));
        _mainGlobal = _mainConfig == null || Same(_mainConfig, defaultConfig)
            ? Norm(Path.Combine(roots.Home, ".claude.json"))
            : Norm(Path.Combine(_mainConfig, ".claude.json"));
        _pfn = pfn;
        _appExe = appExe;
        _lnkTarget = lnkTarget;
    }

    /// <param name="lnkTargetReader">Returns a shortcut's target, so only our own shortcuts are ever touched.</param>
    public static PathGuard Create(UserRoots roots, AppPaths app, string? mainDesktopData, string? mainCodeConfig,
        string packageFamily, string appExe, Func<string, string?>? lnkTargetReader = null) =>
        new(roots, app, mainDesktopData, mainCodeConfig, packageFamily, appExe, lnkTargetReader);

    /// <summary>Registers what Clean may touch under <paramref name="root"/>: anchored patterns from the cleanup catalog.</summary>
    public void AllowForClean(string root, IEnumerable<string> anchoredPatterns)
    {
        var compiled = anchoredPatterns.Select(p => p.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Glob).ToArray()).ToArray();
        lock (_lock) _clean.Add((Norm(root), compiled));
    }

    /// <summary>The Cowork files folder a restore may add files to (never delete there).</summary>
    public void AllowCoworkFiles(string folder) { lock (_lock) _cowork = Norm(folder); }

    public GuardResult Check(string path, GuardIntent intent)
    {
        if (string.IsNullOrWhiteSpace(path)) return GuardResult.No("empty path");
        if (path.Split('\\', '/').Any(s => s == "..")) return GuardResult.No("path contains ..");
        string full;
        try { full = Norm(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return GuardResult.No("invalid path"); }

        if (full.Split('\\', '/').Any(s => s.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase)))
            return GuardResult.No("program files of Windows apps");
        if (IsTopFolder(full)) return GuardResult.No("a top-level folder");
        if (HasLinkAbove(full)) return GuardResult.No("reached through a link");

        return intent switch
        {
            GuardIntent.DeleteProfile => DeleteProfile(full),
            GuardIntent.CreateProfile => CreateProfile(full),
            GuardIntent.Clean => Clean(full),
            GuardIntent.Write => Write(full),
            GuardIntent.Restore => Restore(full),
            GuardIntent.Install => Install(full),
            _ => GuardResult.No("unknown intent"),
        };
    }

    // ------------------------------------------------------------------ intents

    private GuardResult DeleteProfile(string full)
    {
        if (IsMain(full)) return GuardResult.No("the main profile is never deleted");
        if (ExtraRootOf(full) != null) return GuardResult.Ok;
        if (UnderOrSame(full, Local("ClaudeProfileShortcuts")) || UnderOrSame(full, Local("ClaudeShortcuts"))) return GuardResult.Ok;
        if (IsShortcutPlace(full)) return IsOurShortcut(full) ? GuardResult.Ok : GuardResult.No("a shortcut that is not ours");
        if (Same(full, StartMenuFolder())) return GuardResult.Ok;
        return GuardResult.No("not part of an extra profile");
    }

    private GuardResult CreateProfile(string full)
    {
        if (IsMain(full)) return GuardResult.No("the main profile");
        if (UnderOrSame(full, Norm(_app.IconsDir))) return GuardResult.Ok;
        if (Same(full, StartMenuFolder())) return GuardResult.Ok;
        if (IsShortcutPlace(full)) return IsOurShortcut(full) ? GuardResult.Ok : GuardResult.No("a shortcut that is not ours");
        var roaming = SegmentUnder(full, _r.RoamingAppData);
        if (roaming != null && IsSlugFolder(roaming, "Claude-"))
            return Directory.Exists(Path.Combine(LocalCache("Roaming"), roaming))
                ? GuardResult.No("Windows keeps this profile inside Claude's package folder")
                : GuardResult.Ok;
        var local = SegmentUnder(full, _r.LocalAppData);
        if (local != null && IsSlugFolder(local, "Claude-")) return GuardResult.Ok;
        var home = SegmentUnder(full, _r.Home);
        if (home != null && IsSlugFolder(home, ".claude-")) return GuardResult.Ok;
        return GuardResult.No("not a new profile's folder");
    }

    private GuardResult Clean(string full)
    {
        var name = Path.GetFileName(full);
        if (CleanNeverNames.Any(n => n.Equals(name, _cmp))) return GuardResult.No("a file that is never cleaned");
        if (full.Split('\\', '/').Any(s => s.Equals("Network", _cmp))) return GuardResult.No("sign-in data is never cleaned");

        lock (_lock)
            foreach (var (root, patterns) in _clean)
            {
                if (!Under(full, root)) continue;
                var rel = Path.GetRelativePath(root, full).Split('\\', '/');
                if (patterns.Any(p => MatchesPrefix(p, rel))) return GuardResult.Ok;
            }

        // Logs-only leftovers of deleted profiles. On Mac the two AppData roots are one folder, so this would be a
        // whole profile there: not allowed.
        if (!Same(Norm(_r.RoamingAppData), Norm(_r.LocalAppData)))
        {
            var local = SegmentUnder(full, _r.LocalAppData);
            if (local != null && IsSlugFolder(local, "Claude-")) return GuardResult.Ok;
        }
        var lcLocal = SegmentUnder(full, LocalCache("Local"));
        if (lcLocal != null && IsSlugFolder(lcLocal, "Claude-")) return GuardResult.Ok;
        if (Under(full, Norm(Path.Combine(_r.Temp, "claude")))) return GuardResult.Ok;
        if (Under(full, Norm(Path.Combine(LocalCache("Local"), "claude-cli-nodejs")))) return GuardResult.Ok;
        if (UnderOrSame(full, Local("ClaudeProfileShortcuts")) || UnderOrSame(full, Local("ClaudeShortcuts"))) return GuardResult.Ok;
        if (Under(full, Norm(_app.AutomaticBackupsDir)) || Under(full, Norm(_app.QuarantineDir))) return GuardResult.Ok;
        var desk = SegmentUnder(full, _r.Desktop);
        if (desk != null && OldBackupFolder.IsMatch(desk)) return GuardResult.Ok;
        return GuardResult.No("not a registered cleanup item");
    }

    private GuardResult Write(string full)
    {
        var name = Path.GetFileName(full);
        var parent = Path.GetDirectoryName(full);
        if (parent != null && WriteNames.Any(n => n.Equals(name, _cmp)))
        {
            var p = Norm(parent);
            if ((_mainConfig != null && Same(p, _mainConfig)) || (_mainData != null && Same(p, _mainData))) return GuardResult.Ok;
            var root = ExtraRootOf(p);
            if (root != null && Same(root, p)) return GuardResult.Ok;
        }
        if (Same(full, _mainGlobal)) return GuardResult.Ok;
        var extra = ExtraRootOf(full);
        if (extra != null && Path.GetFileName(extra).StartsWith(".claude-", _cmp) && Under(full, Norm(Path.Combine(extra, "projects"))))
            return File.Exists(full) ? GuardResult.No("an existing transcript is never overwritten") : GuardResult.Ok;
        if (UnderOrSame(full, Norm(_app.DataDir))) return GuardResult.Ok;
        return GuardResult.No("not a file the app may write");
    }

    private GuardResult Restore(string full)
    {
        if ((_mainData != null && Same(full, _mainData)) || (_mainConfig != null && Same(full, _mainConfig)))
            return GuardResult.No("the main profile's folder is never moved");
        if (IsMain(full)) return GuardResult.Ok;
        if (ExtraRootOf(full) != null) return GuardResult.Ok;
        foreach (var d in new[] { _app.StagingDir, _app.JournalDir, _app.AutomaticBackupsDir, _app.QuarantineDir })
            if (UnderOrSame(full, Norm(d))) return GuardResult.Ok;
        string? cowork;
        lock (_lock) cowork = _cowork;
        if (cowork != null && UnderOrSame(full, cowork))
            return File.Exists(full) ? GuardResult.No("files in the Cowork folder are only added, never replaced") : GuardResult.Ok;
        return GuardResult.No("not a place a restore writes to");
    }

    private GuardResult Install(string full)
    {
        var dir = Norm(_app.InstallDir);
        var expected = OperatingSystem.IsWindows() || !dir.EndsWith(".app", _cmp)
            ? Path.Combine("Programs", "Claude Profile Manager")
            : ".app";
        if (dir.EndsWith(expected, _cmp) && UnderOrSame(full, dir)) return GuardResult.Ok;
        if (Same(full, Norm(Path.Combine(_r.Desktop, AppShortcutName)))) return GuardResult.Ok;
        if (_r.StartMenuPrograms.Length > 0 && Same(full, Norm(Path.Combine(_r.StartMenuPrograms, AppShortcutName)))) return GuardResult.Ok;
        return GuardResult.No("not the app's install folder");
    }

    // ------------------------------------------------------------------ helpers

    private bool IsMain(string full) =>
        (_mainData != null && UnderOrSame(full, _mainData)) ||
        (_mainConfig != null && UnderOrSame(full, _mainConfig)) ||
        Same(full, _mainGlobal);

    /// <summary>The extra-profile root that contains <paramref name="full"/>, or null.</summary>
    private string? ExtraRootOf(string full)
    {
        foreach (var (baseDir, prefix) in new[]
                 {
                     (_r.RoamingAppData, "Claude-"), (_r.LocalAppData, "Claude-"),
                     (LocalCache("Roaming"), "Claude-"), (LocalCache("Local"), "Claude-"), (_r.Home, ".claude-"),
                 })
        {
            var seg = SegmentUnder(full, baseDir);
            if (seg != null && IsSlugFolder(seg, prefix)) return Norm(Path.Combine(baseDir, seg));
        }
        return null;
    }

    private bool IsSlugFolder(string name, string prefix)
    {
        if (!name.StartsWith(prefix, _cmp) || name.Length <= prefix.Length) return false;
        // Claude-Data, Claude-3p, claude-cli-nodejs and the app's .cpm- folders look like profiles but are not.
        return !Claude.ReservedNames.IsReservedDesktopFolder(name);
    }

    /// <summary>The first folder name of <paramref name="full"/> below <paramref name="baseDir"/>, or null if not below.</summary>
    private string? SegmentUnder(string full, string baseDir)
    {
        if (string.IsNullOrEmpty(baseDir)) return null;
        var b = Norm(baseDir);
        if (!Under(full, b)) return null;
        return Path.GetRelativePath(b, full).Split('\\', '/')[0];
    }

    private bool IsShortcutPlace(string full)
    {
        if (!full.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return false;
        var parent = Norm(Path.GetDirectoryName(full)!);
        if (Same(parent, Norm(_r.Desktop))) return Path.GetFileName(full).StartsWith("Claude ", _cmp);
        return _r.StartMenuPrograms.Length > 0 && Same(parent, StartMenuFolder());
    }

    private bool IsOurShortcut(string full)
    {
        if (!File.Exists(full)) return true;   // a new shortcut
        var target = _lnkTarget?.Invoke(full);
        return target != null && Path.GetFileName(target).Equals(Path.GetFileName(_appExe), StringComparison.OrdinalIgnoreCase);
    }

    private string StartMenuFolder() => _r.StartMenuPrograms.Length == 0 ? "\0" : Norm(Path.Combine(_r.StartMenuPrograms, StartMenuFolderName));

    private string LocalCache(string localOrRoaming) => Path.Combine(_r.LocalAppData, "Packages", _pfn, "LocalCache", localOrRoaming);

    private string Local(string name) => Norm(Path.Combine(_r.LocalAppData, name));

    private bool IsTopFolder(string full)
    {
        if (Path.GetPathRoot(full) is { } root && Same(full, Norm(root))) return true;
        foreach (var d in new[] { _r.Home, _r.RoamingAppData, _r.LocalAppData, _r.Temp, _r.Desktop, _r.StartMenuPrograms, _r.LocalPrograms })
            if (d.Length > 0 && Same(full, Norm(d))) return true;
        return false;
    }

    /// <summary>True when a folder between a user root and the path is a junction or symlink.</summary>
    private bool HasLinkAbove(string full)
    {
        var roots = new[] { _r.Home, _r.Temp }.Where(d => d.Length > 0).Select(Norm).ToArray();
        var dir = Path.GetDirectoryName(full);
        while (dir != null)
        {
            var d = Norm(dir);
            if (!roots.Any(root => Under(d, root))) break;
            try
            {
                if (Directory.Exists(d) && File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)) return true;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            dir = Path.GetDirectoryName(d);
        }
        return false;
    }

    private static bool MatchesPrefix(Regex[] pattern, string[] rel)
    {
        if (rel.Length < pattern.Length) return false;
        for (var i = 0; i < pattern.Length; i++)
            if (!pattern[i].IsMatch(rel[i])) return false;
        return true;
    }

    private Regex Glob(string segment) =>
        new("^" + Regex.Escape(segment).Replace("\\*", ".*") + "$",
            _cmp == StringComparison.OrdinalIgnoreCase ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant);

    private static string Norm(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    private bool Same(string a, string b) => string.Equals(a, b, _cmp);

    private bool Under(string full, string root) =>
        full.Length > root.Length && full.StartsWith(root, _cmp) && (full[root.Length] == '\\' || full[root.Length] == '/');

    private bool UnderOrSame(string full, string root) => Same(full, root) || Under(full, root);
}
