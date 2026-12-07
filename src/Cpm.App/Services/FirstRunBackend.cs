// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Localization;

namespace Cpm.App.Services;

/// <summary>First run on this PC: finds Claude and the old-script profiles, brings them in, saves the choices.</summary>
public sealed class FirstRunBackend : IFirstRunBackend
{
    private readonly AppServices _s;
    private readonly Action _reopen;
    private DiscoveryResult? _d;

    public FirstRunBackend(AppServices s, Action reopen)
    {
        _s = s;
        _reopen = reopen;
    }

    public Task<FirstRunScan> ScanAsync() => Task.Run(() =>
    {
        var install = _s.Platform.DetectClaude();
        var d = new ProfileDiscovery(_s.Roots, _s.Platform, _s.Registry).Discover();
        _d = d;
        var rows = LegacyImport.Plan(d);
        var accounts = rows.Select(r => (r.Profile.Id, AccountReader.Read(r.Profile).Email))
            .Where(x => x.Email != null).ToDictionary(x => x.Id, x => x.Email!);
        var main = d.Profiles[0];

        var list = new List<ChecklistItem>
        {
            install.Kind == InstallKind.None
                ? new ChecklistItem(L.T("Claude Desktop"), false, L.T("Claude Desktop isn't installed for this Windows account."))
                : new ChecklistItem(L.T("Claude Desktop"), true,
                    (install.Kind == InstallKind.Msix ? L.T("Microsoft Store") : L.T("installer")) + (install.Version != null ? " · " + L.Ltr(install.Version) : "")),
            new ChecklistItem(L.T("Claude Code"), main.Paths.CodeConfig != null && Directory.Exists(main.Paths.CodeConfig),
                main.Paths.CodeConfig != null && Directory.Exists(main.Paths.CodeConfig) ? L.T("Found") : L.T("Not used on this PC yet")),
            main.Paths.DesktopData != null
                ? new ChecklistItem(L.T("Main profile"), true, L.T("Found"))
                : new ChecklistItem(L.T("Main profile"), false, d.Layout.Kind == LayoutKind.InstalledNotStarted
                    ? L.T("Open Claude once, then look again.") : d.Layout.Reason ?? L.T("Not found")),
            new ChecklistItem(L.T("Profiles made with the old scripts"), rows.Count > 0,
                rows.Count == 0 ? L.T("None") : L.F("{0}: {1}", rows.Count, string.Join(", ", rows.Select(r => r.Profile.DisplayName)))),
            new ChecklistItem(L.T("Leftovers of deleted profiles"), d.Leftovers.Count > 0,
                d.Leftovers.Count == 0 ? L.T("None") : L.F("{0}: {1}", d.Leftovers.Count, string.Join(", ", d.Leftovers.Select(x => x.Label)))),
        };
        var folder = BackupFolderSuggestion.Suggest(BackupFolderSuggestion.ThisPc(),
            Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\");
        var profiles = d.Profiles.Where(p => p.Kind != ProfileKind.CodeOnly).Select(p => (p.Id, p.DisplayName)).ToList();
        return new FirstRunScan(list, rows, accounts, profiles, _s.Platform.IsInsideClaudePackageView(), folder);
    });

    public Task ImportAsync(IReadOnlyList<ImportRow> rows) => Task.Run(() =>
    {
        var d = _d ?? new ProfileDiscovery(_s.Roots, _s.Platform, _s.Registry).Discover();
        var (exe, _) = _s.ShortcutTarget();
        var icons = new ProfileIcons(_s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(_s.Platform.DetectClaude().PackageInstallDir));
        LegacyImport.Apply(rows, exe, _s.Roots, _s.Platform, _s.Registry, icons, _s.Guard(d, exe));
        _s.Activity.Add("import", string.Join(", ", rows.Select(r => r.Profile.Id)));
    });

    public void Save(string key, string value) => _s.Settings.Write(key, value);

    public void Reopen() => _reopen();
}
