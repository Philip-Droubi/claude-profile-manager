// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;

namespace Cpm.Core.Claude;

/// <summary>
/// A profile's shortcuts: "Claude &lt;name&gt;.lnk" on the desktop and in Start menu\Claude Profiles. They start this
/// app with "--launch &lt;id&gt;", which opens Claude as the profile. Windows only in 1.0; on Mac these do nothing.
/// </summary>
public static class Shortcuts
{
    public static void Create(Profile p, string appExe, string iconPath, bool desktop, bool startMenu, UserRoots r, IPlatform plat, PathGuard g)
    {
        if (plat.Os != OsKind.Windows) return;
        var name = FileName(p.DisplayName);
        var places = new List<string>();
        if (desktop) places.Add(Path.Combine(r.Desktop, name));
        if (startMenu && r.StartMenuPrograms.Length > 0)
        {
            var folder = Path.Combine(r.StartMenuPrograms, PathGuard.StartMenuFolderName);
            if (!Directory.Exists(folder))
            {
                Require(g, folder, GuardIntent.CreateProfile);
                Directory.CreateDirectory(folder);
            }
            places.Add(Path.Combine(folder, name));
        }
        foreach (var link in places)
        {
            Require(g, link, GuardIntent.CreateProfile);
            plat.CreateShortcut(new ShortcutSpec(link, appExe, Arguments(p.Id), iconPath,
                L.F("Open Claude as {0}", p.DisplayName), Path.GetDirectoryName(appExe) ?? ""));
        }
    }

    /// <summary>Deletes the profile's shortcuts that are ours (pointing at this app), and the Start menu folder once
    /// it is empty. Shortcuts that point elsewhere are kept.</summary>
    public static void Remove(Profile p, UserRoots r, IPlatform plat, PathGuard g)
    {
        if (plat.Os != OsKind.Windows) return;
        var name = FileName(p.DisplayName);
        var folder = Path.Combine(r.StartMenuPrograms, PathGuard.StartMenuFolderName);
        var links = new List<string> { Path.Combine(r.Desktop, name) };
        if (r.StartMenuPrograms.Length > 0) links.Add(Path.Combine(folder, name));
        links.AddRange(p.Shortcuts);
        foreach (var link in links.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(link) || !g.Check(link, GuardIntent.DeleteProfile).Allowed) continue;
            try { File.Delete(link); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        try
        {
            if (r.StartMenuPrograms.Length > 0 && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()
                && g.Check(folder, GuardIntent.DeleteProfile).Allowed)
                Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>"Claude &lt;name&gt;.lnk", with the characters Windows refuses in file names replaced.</summary>
    public static string FileName(string displayName)
    {
        var s = displayName.Replace(": ", " - ").Replace(':', '-');
        var bad = Path.GetInvalidFileNameChars().Concat(@"<>""/\|?*").ToHashSet();
        var clean = new string(s.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.').Trim();
        while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
        return "Claude " + (clean.Length == 0 ? "profile" : clean) + ".lnk";
    }

    /// <summary>The shortcut's arguments: "--launch &lt;id&gt;", quoted when the id has a space.</summary>
    public static string Arguments(string id) => "--launch " + (id.Contains(' ') ? "\"" + id + "\"" : id);

    private static void Require(PathGuard g, string path, GuardIntent intent)
    {
        var check = g.Check(path, intent);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
    }
}
