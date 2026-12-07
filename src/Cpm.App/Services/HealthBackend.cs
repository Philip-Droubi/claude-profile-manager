// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.Core.Claude;
using Cpm.Core.Health;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.Services;

/// <summary>The Health tab's link to the real checks: a context from the latest discovery; everything off the UI thread.</summary>
public sealed class HealthBackend : IHealthBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _d;
    private readonly HealthService _service = new();

    public HealthBackend(AppServices s, DiscoveryResult d)
    {
        _s = s;
        _d = d;
    }

    private HealthContext Context()
    {
        var install = _s.Platform.DetectClaude();
        var (exe, _) = _s.ShortcutTarget();
        return new HealthContext(_s.Roots, _s.Platform, install, _d, _s.Settings, exe,
            new ProfileIcons(_s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(install.PackageInstallDir)), _s.Guard(_d, exe),
            new RunningDetector(_s.Platform, _d.Layout.MainDesktopData), _s.Drives, _s.UtcNow(), JournalDir: _s.Paths.JournalDir);
    }

    public Task<IReadOnlyList<HealthCheck>> RunAsync() => Task.Run(() => _service.RunAll(Context()));

    public Task<string?> FixAsync(string checkId) => Task.Run(() =>
    {
        var ok = _service.Fix(checkId, Context());
        if (ok) _s.Activity.Add("health fix", checkId);
        return ok ? null : _service.LastFixError ?? L.T("It could not be fixed.");
    });

    public Task<string> ReportAsync(bool mask) => Task.Run(() => _service.Report(Context(), mask));

    public Task<IReadOnlyList<DataMapRow>> DataMapAsync() => Task.Run(() => HealthService.DataMap(Context(), new CancelFlag()));

    public void Open(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) _s.Platform.OpenFolder(path);
    }
}
