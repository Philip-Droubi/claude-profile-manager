// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

/// <summary>One profile made by the old scripts, as first run shows it.</summary>
public sealed record ImportRow(Profile Profile, bool DesktopFound, bool ConfigFound, LauncherRef? OldLauncher, bool ShortcutMissing, bool MakeShortcut);

/// <summary>
/// Brings in the profiles the old Add-Claude-Profile scripts made (SPEC P4): the app registers them and makes its own
/// shortcuts. Nothing is moved or deleted; the old VBS launchers stay until the user removes them in Clean up.
/// </summary>
public static class LegacyImport
{
    /// <summary>Every extra profile the app does not know yet (main and broken launchers are never rows).</summary>
    public static IReadOnlyList<ImportRow> Plan(DiscoveryResult d) =>
        d.Profiles
            .Where(p => p.Kind != ProfileKind.Main && p.Registered == null)
            .Select(p =>
            {
                var desktop = p.Paths.DesktopData != null && Directory.Exists(p.Paths.DesktopData);
                var config = p.Paths.CodeConfig != null && Directory.Exists(p.Paths.CodeConfig);
                var old = p.Launchers.FirstOrDefault(l => l.Kind == LauncherKind.OldVbs && !l.Broken);
                var missing = p.Shortcuts.Count == 0;
                return new ImportRow(p, desktop, config, old, missing, missing && desktop);
            })
            .ToList();

    public static void Apply(IReadOnlyList<ImportRow> rows, string appExe, UserRoots r, IPlatform p, ProfileRegistry reg, IIconMaker icons, PathGuard g)
    {
        foreach (var row in rows)
        {
            var prof = row.Profile;
            var color = prof.Registered?.Color ?? ProfileColors.Default(prof.Id);
            var registered = new RegisteredProfile(prof.Id, prof.DisplayName, color, null, DateTime.UtcNow, null,
                prof.Paths.DesktopData, prof.Paths.CodeConfig);
            reg.Upsert(registered);
            if (!row.MakeShortcut || !row.DesktopFound || p.Os != OsKind.Windows) continue;

            // A shortcut of the same name that is not ours (an old one pointing at the VBS) is left where it is.
            var name = Shortcuts.FileName(prof.DisplayName);
            var desktop = Free(Path.Combine(r.Desktop, name), p);
            var startMenu = r.StartMenuPrograms.Length > 0 && Free(Path.Combine(r.StartMenuPrograms, PathGuard.StartMenuFolderName, name), p);
            if (!desktop && !startMenu) continue;
            var icon = icons.Make(prof.Id, prof.DisplayName, color);
            Shortcuts.Create(prof with { Registered = registered }, appExe, icon, desktop, startMenu, r, p, g);
        }
    }

    private static bool Free(string link, IPlatform p)
    {
        if (!File.Exists(link)) return true;
        var spec = p.ReadShortcut(link);
        return spec != null && spec.Arguments.Contains("--launch", StringComparison.OrdinalIgnoreCase);
    }
}
