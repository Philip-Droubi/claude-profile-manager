// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

public sealed record CreateOptions(string DisplayName, string Color, bool DesktopShortcut, bool StartMenuShortcut, string? CopySettingsFromProfileId);

/// <summary>A profile with this name (or folder name) already exists.</summary>
public sealed class ProfileExistsException : Exception
{
    public ProfileExistsException(string message) : base(message) { }
}

/// <summary>Windows keeps a profile of this name inside Claude's package folder; a new one would never be seen.</summary>
public sealed class VirtualizedTwinException : Exception
{
    public VirtualizedTwinException(string message) : base(message) { }
}

/// <summary>A folder made just now appeared in Claude's package copy: the app is running inside Claude's view.</summary>
public sealed class InsideClaudeViewException : Exception
{
    public InsideClaudeViewException(string message) : base(message) { }
}

/// <summary>
/// Makes a new profile (SPEC P3, R14): its three folders first, then the registry entry, the icon, the shortcuts and,
/// if asked, a copy of another profile's Claude Code settings. Every path goes through the guard (CreateProfile).
/// </summary>
public sealed class ProfileCreator
{
    private readonly UserRoots _r;
    private readonly IPlatform _p;
    private readonly ProfileRegistry _reg;
    private readonly PathGuard _g;
    private readonly IIconMaker _icons;
    private readonly string _appExe;

    public ProfileCreator(UserRoots r, IPlatform p, ProfileRegistry reg, PathGuard g, IIconMaker icons, string appExe)
    {
        _r = r;
        _p = p;
        _reg = reg;
        _g = g;
        _icons = icons;
        _appExe = appExe;
    }

    /// <summary>What the last settings copy left out (names of credential keys), for the wizard to list.</summary>
    public IReadOnlyList<string> LeftOut { get; private set; } = Array.Empty<string>();

    public Profile Create(CreateOptions o, DiscoveryResult current)
    {
        var problem = SlugRules.ValidateName(o.DisplayName);
        if (problem != null) throw new ArgumentException(problem);
        var slug = SlugRules.ToSlug(o.DisplayName);
        var cmp = _p.Os == OsKind.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (current.Profiles.Any(x => string.Equals(x.Id, slug, cmp) || string.Equals(x.DisplayName, o.DisplayName, cmp)))
            throw new ProfileExistsException(L.T("A profile with this name already exists."));

        var data = Path.Combine(_r.RoamingAppData, "Claude-" + slug);
        var logsRoot = Path.Combine(_r.LocalAppData, "Claude-" + slug);
        var config = Path.Combine(_r.Home, ".claude-" + slug);
        var windows = _p.Os == OsKind.Windows;
        var pfn = windows ? _p.DetectClaude().PackageFamily : null;
        string? Twin(string localOrRoaming) => pfn == null ? null
            : Path.Combine(_r.LocalAppData, "Packages", pfn, "LocalCache", localOrRoaming, "Claude-" + slug);

        // 1. Windows already keeps a profile of this name inside Claude's package: a new folder outside would be ignored.
        var roamingTwin = Twin("Roaming");
        if (roamingTwin != null && Directory.Exists(roamingTwin))
            throw new VirtualizedTwinException(L.T("Windows keeps a profile with this name inside Claude's own package folder. Choose another name."));
        var localTwin = Twin("Local");
        var localTwinBefore = localTwin != null && Directory.Exists(localTwin);

        // 2. Folders first. Existing folders are reused and never emptied.
        var made = new List<string>();
        try
        {
            var folders = new List<string> { data };
            if (windows) folders.Add(Path.Combine(logsRoot, "logs"));
            folders.Add(config);
            foreach (var dir in folders)
            {
                if (!Directory.Exists(dir))
                {
                    Require(dir);
                    var top = TopNew(dir);
                    _p.CreateDirectory(dir);
                    made.Add(top);
                }
                if ((roamingTwin != null && Directory.Exists(roamingTwin)) || (localTwin != null && !localTwinBefore && Directory.Exists(localTwin)))
                    throw new InsideClaudeViewException(L.T("This app was opened from inside Claude, so Windows shows it a different view of your files. Reopen it from the Start menu or its shortcut, then add the profile again."));
            }
        }
        catch (InsideClaudeViewException)
        {
            Undo(made);
            throw;
        }

        // 3. Registry, icon, shortcuts.
        var registered = new RegisteredProfile(slug, o.DisplayName, o.Color, null, DateTime.UtcNow, null, data, config);
        _reg.Upsert(registered);
        var icon = _icons.Make(slug, o.DisplayName, o.Color);
        var profile = new Profile(slug, o.DisplayName, ProfileKind.Extra,
            new ProfileLocation(data, config, Path.Combine(config, ".claude.json"), new[] { Path.Combine(logsRoot, "logs") }, false),
            Array.Empty<LauncherRef>(), Array.Empty<string>(), registered);
        if (windows) Shortcuts.Create(profile, _appExe, icon, o.DesktopShortcut, o.StartMenuShortcut, _r, _p, _g);

        // 4. Optional copy of another profile's Claude Code set-up, without credentials.
        LeftOut = Array.Empty<string>();
        if (o.CopySettingsFromProfileId != null)
        {
            var from = current.Profiles.FirstOrDefault(x => string.Equals(x.Id, o.CopySettingsFromProfileId, cmp))?.Paths.CodeConfig;
            if (from != null && Directory.Exists(from)) LeftOut = SettingsCopier.Copy(from, config, _g, _p.CreateDirectory);
        }
        return profile;
    }

    private void Require(string path)
    {
        var check = _g.Check(path, GuardIntent.CreateProfile);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
    }

    // The highest folder that does not exist yet: what a CreateDirectory call adds, and what an undo removes.
    private static string TopNew(string dir)
    {
        var top = dir;
        for (var parent = Path.GetDirectoryName(top); parent != null && !Directory.Exists(parent); parent = Path.GetDirectoryName(parent))
            top = parent;
        return top;
    }

    // Removes only folders this run made, and only while they are still empty of files.
    private static void Undo(List<string> made)
    {
        for (var i = made.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(made[i]) && !Directory.EnumerateFiles(made[i], "*", SearchOption.AllDirectories).Any())
                    Directory.Delete(made[i], true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
