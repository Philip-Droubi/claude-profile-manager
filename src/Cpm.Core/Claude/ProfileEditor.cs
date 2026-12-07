// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.RegularExpressions;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

/// <summary>
/// Rename, colour and notes (SPEC P5). Only the app's own records and shortcuts change: a profile's folders keep their
/// names, so Claude never notices.
/// </summary>
public sealed partial class ProfileEditor
{
    private readonly ProfileRegistry _reg;
    private readonly IPlatform _p;
    private readonly UserRoots _r;
    private readonly PathGuard _g;
    private readonly IIconMaker _icons;
    private readonly string _appExe;

    public ProfileEditor(ProfileRegistry reg, IPlatform p, UserRoots r, PathGuard g, IIconMaker icons, string appExe)
    {
        _reg = reg;
        _p = p;
        _r = r;
        _g = g;
        _icons = icons;
        _appExe = appExe;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColour();

    public void Rename(Profile p, string newDisplayName)
    {
        var problem = SlugRules.ValidateName(newDisplayName);
        if (problem != null) throw new ArgumentException(problem);
        var updated = Current(p) with { DisplayName = newDisplayName.Trim() };
        Update(p, updated);
    }

    public void SetColor(Profile p, string hex)
    {
        if (!HexColour().IsMatch(hex)) throw new ArgumentException("Not a colour: " + hex);
        Update(p, Current(p) with { Color = hex.ToUpperInvariant() });
    }

    public void SetNotes(Profile p, string notes) =>
        _reg.Upsert(Current(p) with { Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim() });

    private RegisteredProfile Current(Profile p) =>
        _reg.Find(p.Id) ?? p.Registered ?? new RegisteredProfile(p.Id, p.DisplayName, ProfileColors.Default(p.Id), null,
            DateTime.UtcNow, null, p.Paths.DesktopData, p.Paths.CodeConfig);

    // Saves the record; the shortcuts that exist are made again with the new name and a new icon.
    private void Update(Profile p, RegisteredProfile updated)
    {
        var (desktop, startMenu) = OurShortcutPlaces(p);
        if (desktop || startMenu) Shortcuts.Remove(p, _r, _p, _g);
        _reg.Upsert(updated);
        if (!desktop && !startMenu) return;
        var color = updated.Color ?? ProfileColors.Default(p.Id);
        var icon = _icons.Make(p.Id, updated.DisplayName, color);
        Shortcuts.Create(p with { DisplayName = updated.DisplayName, Registered = updated }, _appExe, icon, desktop, startMenu, _r, _p, _g);
    }

    /// <summary>Where the profile has shortcuts of ours ("--launch &lt;id&gt;"): on the desktop, in the Start menu.</summary>
    private (bool Desktop, bool StartMenu) OurShortcutPlaces(Profile p)
    {
        if (_p.Os != OsKind.Windows) return (false, false);
        var name = Shortcuts.FileName(p.DisplayName);
        var menuDir = Path.Combine(_r.StartMenuPrograms, PathGuard.StartMenuFolderName);
        var links = p.Shortcuts.Concat(new[] { Path.Combine(_r.Desktop, name), Path.Combine(menuDir, name) })
            .Where(l => File.Exists(l) && IsOurs(l, p.Id)).ToList();
        var cmp = StringComparison.OrdinalIgnoreCase;
        return (links.Any(l => string.Equals(Path.GetDirectoryName(l), _r.Desktop.TrimEnd('\\', '/'), cmp)),
                _r.StartMenuPrograms.Length > 0 && links.Any(l => string.Equals(Path.GetDirectoryName(l), menuDir, cmp)));
    }

    private bool IsOurs(string link, string id)
    {
        var spec = _p.ReadShortcut(link);
        if (spec == null) return false;
        var args = Platform.CommandLine.Split(spec.Arguments).ToList();
        var i = args.FindIndex(a => a.Equals("--launch", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Count && string.Equals(args[i + 1], id, StringComparison.OrdinalIgnoreCase);
    }
}
