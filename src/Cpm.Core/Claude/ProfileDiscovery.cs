// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

/// <summary>
/// Finds every profile on this computer: the main one (by probing), the extra ones (made by this app or by the old
/// scripts: %APPDATA%\Claude-&lt;slug&gt; + %USERPROFILE%\.claude-&lt;slug&gt;), Claude Code-only ones, and leftovers of
/// deleted ones. Reads only names and dates; it never measures sizes.
/// </summary>
public sealed class ProfileDiscovery
{
    private readonly UserRoots _r;
    private readonly IPlatform _p;
    private readonly ProfileRegistry _reg;
    private readonly StringComparer _names;
    private readonly StringComparison _cmp;

    public ProfileDiscovery(UserRoots r, IPlatform p, ProfileRegistry reg)
    {
        _r = r;
        _p = p;
        _reg = reg;
        _names = p.Os == OsKind.Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        _cmp = p.Os == OsKind.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    public DiscoveryResult Discover()
    {
        var install = _p.DetectClaude();
        var layout = LayoutProbe.Probe(_r, install, _p.Os);
        var pfn = install.PackageFamily;
        var registered = _reg.All();
        var launchers = _p.Os == OsKind.Windows ? LauncherScan.Scan(_r) : Array.Empty<LauncherRef>();
        var links = ScanShortcuts(launchers);

        RegisteredProfile? Reg(string id) => registered.FirstOrDefault(x => _names.Equals(x.Id, id));

        // ---- the main profile
        var userConfig = _p.UserEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var hasUserConfig = !string.IsNullOrWhiteSpace(userConfig);
        var mainConfig = hasUserConfig ? Path.GetFullPath(userConfig!) : Path.Combine(_r.Home, ".claude");
        var mainGlobal = hasUserConfig ? Path.Combine(mainConfig, ".claude.json") : Path.Combine(_r.Home, ".claude.json");
        var mainReg = Reg(Profile.MainId);
        var profiles = new List<Profile>
        {
            new(Profile.MainId, mainReg?.DisplayName ?? L.T("Main"), ProfileKind.Main,
                new ProfileLocation(layout.MainDesktopData, mainConfig, mainGlobal, LogDirs("Claude", pfn),
                    layout.Kind == LayoutKind.Virtualized),
                Array.Empty<LauncherRef>(), links.Where(l => _names.Equals(l.ProfileId, Profile.MainId)).Select(l => l.Path).ToList(), mainReg),
        };

        // ---- extra profiles with a desktop folder
        var extras = new Dictionary<string, (string Data, bool Virtualized)>(_names);
        foreach (var dir in Dirs(_r.RoamingAppData))
        {
            var name = Path.GetFileName(dir);
            if (!IsSlug(name, "Claude-")) continue;
            var slug = name["Claude-".Length..];
            var evidence = LayoutProbe.HasProfileFiles(dir) || Reg(slug) != null || launchers.Any(l => SamePath(l.UserDataDir, dir));
            if (evidence) extras[slug] = (dir, false);
        }
        if (pfn != null)
            foreach (var dir in Dirs(Path.Combine(_r.LocalAppData, "Packages", pfn, "LocalCache", "Roaming")))
            {
                var name = Path.GetFileName(dir);
                if (!IsSlug(name, "Claude-")) continue;
                var slug = name["Claude-".Length..];
                if (!extras.ContainsKey(slug) && LayoutProbe.HasProfileFiles(dir)) extras[slug] = (dir, true);
            }
        foreach (var reg in registered)
            if (!_names.Equals(reg.Id, Profile.MainId) && !extras.ContainsKey(reg.Id) && reg.DesktopData != null && Directory.Exists(reg.DesktopData))
                extras[reg.Id] = (reg.DesktopData, false);

        foreach (var (slug, (data, virt)) in extras)
        {
            var reg = Reg(slug);
            var config = reg?.CodeConfig ?? Path.Combine(_r.Home, ".claude-" + slug);
            var mine = launchers.Where(l => SamePath(l.UserDataDir, data) || SamePath(l.ConfigDir, config)).ToList();
            profiles.Add(new Profile(slug, reg?.DisplayName ?? NameFromShortcut(slug, mine, links) ?? slug, ProfileKind.Extra,
                new ProfileLocation(data, config, Path.Combine(config, ".claude.json"), LogDirs("Claude-" + slug, pfn), virt),
                mine, ShortcutsOf(slug, mine, links), reg));
        }

        // ---- Claude Code-only profiles, and empty config folders of deleted profiles
        var leftovers = new List<Leftover>();
        foreach (var dir in Dirs(_r.Home))
        {
            var name = Path.GetFileName(dir);
            if (!IsSlug(name, ".claude-")) continue;
            var slug = name[".claude-".Length..];
            if (extras.ContainsKey(slug) || SamePath(dir, mainConfig)) continue;
            var mine = launchers.Where(l => SamePath(l.ConfigDir, dir)).ToList();
            var evidence = Reg(slug) != null || mine.Count > 0 || Directory.Exists(Path.Combine(dir, "projects"));
            if (!evidence)
            {
                leftovers.Add(new Leftover(slug, new[] { dir }, 0, L.T("An empty Claude Code folder of a deleted profile.")));
                continue;
            }
            var reg = Reg(slug);
            profiles.Add(new Profile(slug, reg?.DisplayName ?? slug, ProfileKind.CodeOnly,
                new ProfileLocation(null, dir, Path.Combine(dir, ".claude.json"), Array.Empty<string>(), false),
                mine, ShortcutsOf(slug, mine, links), reg));
        }

        // ---- logs-only folders of deleted profiles
        var known = new HashSet<string>(profiles.Select(p => p.Id), _names);
        var logOnly = new Dictionary<string, (string Label, List<string> Paths)>(_names);
        var bases = new List<string> { _r.LocalAppData };
        if (pfn != null) bases.Add(Path.Combine(_r.LocalAppData, "Packages", pfn, "LocalCache", "Local"));
        if (_p.Os == OsKind.Windows)
            foreach (var b in bases)
                foreach (var dir in Dirs(b))
                {
                    var name = Path.GetFileName(dir);
                    if (!IsSlug(name, "Claude-")) continue;
                    var slug = name["Claude-".Length..];
                    if (known.Contains(slug)) continue;
                    if (!logOnly.TryGetValue(slug, out var entry)) logOnly[slug] = entry = (slug, new List<string>());
                    entry.Paths.Add(dir);
                }
        leftovers.AddRange(logOnly.Values.Select(v => new Leftover(v.Label, v.Paths, 0, L.T("Logs of a deleted profile."))));

        // ---- launchers that belong to no profile, or do not work
        var used = profiles.SelectMany(p => p.Launchers).ToHashSet();
        var orphans = launchers.Where(l => l.Broken || !used.Contains(l)).ToList();

        var sorted = profiles.Take(1).Concat(profiles.Skip(1).OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)).ToList();
        return new DiscoveryResult(layout, sorted, leftovers, orphans);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record LinkInfo(string Path, string? ProfileId, string? VbsPath);

    /// <summary>Our shortcuts (--launch &lt;id&gt;) and the old ones that start a VBS launcher through wscript.</summary>
    private List<LinkInfo> ScanShortcuts(IReadOnlyList<LauncherRef> launchers)
    {
        var list = new List<LinkInfo>();
        var places = new List<string>();
        try
        {
            if (Directory.Exists(_r.Desktop)) places.AddRange(Directory.EnumerateFiles(_r.Desktop, "Claude *.lnk"));
            var menu = Path.Combine(_r.StartMenuPrograms, "Claude Profiles");
            if (_r.StartMenuPrograms.Length > 0 && Directory.Exists(menu)) places.AddRange(Directory.EnumerateFiles(menu, "*.lnk"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var path in places)
        {
            var spec = _p.ReadShortcut(path);
            if (spec == null) continue;
            var args = CommandLine.Split(spec.Arguments);
            var i = args.ToList().FindIndex(a => a.Equals("--launch", StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && i + 1 < args.Count) { list.Add(new LinkInfo(path, args[i + 1], null)); continue; }
            var vbs = launchers.FirstOrDefault(l => spec.Arguments.Contains(l.Path, StringComparison.OrdinalIgnoreCase));
            if (vbs != null) list.Add(new LinkInfo(path, null, vbs.Path));
        }
        return list;
    }

    private List<string> ShortcutsOf(string id, List<LauncherRef> mine, List<LinkInfo> links) =>
        links.Where(l => _names.Equals(l.ProfileId, id) || (l.VbsPath != null && mine.Any(m => _names.Equals(m.Path, l.VbsPath))))
            .Select(l => l.Path).ToList();

    private string? NameFromShortcut(string id, List<LauncherRef> mine, List<LinkInfo> links)
    {
        var link = ShortcutsOf(id, mine, links).FirstOrDefault();
        if (link == null) return null;
        var name = Path.GetFileNameWithoutExtension(link);
        return name.StartsWith("Claude ", _cmp) && name.Length > 7 ? name[7..] : null;
    }

    private List<string> LogDirs(string folderName, string? pfn)
    {
        var list = new List<string>();
        if (_p.Os != OsKind.Windows) return list;
        var real = Path.Combine(_r.LocalAppData, folderName, "logs");
        if (Directory.Exists(real)) list.Add(real);
        if (pfn != null)
        {
            var virt = Path.Combine(_r.LocalAppData, "Packages", pfn, "LocalCache", "Local", folderName, "logs");
            if (Directory.Exists(virt)) list.Add(virt);
        }
        return list;
    }

    private bool IsSlug(string name, string prefix) =>
        name.StartsWith(prefix, _cmp) && name.Length > prefix.Length && !ReservedNames.IsReservedDesktopFolder(name);

    private static IEnumerable<string> Dirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).ToList() : new List<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    private bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (a.Contains('%') || b.Contains('%')) return string.Equals(a, b, _cmp);
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), _cmp);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
