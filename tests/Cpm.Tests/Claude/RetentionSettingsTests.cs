// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class RetentionSettingsTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();

    public void Dispose() => h.Dispose();

    [Fact]
    public void Defaults_are_30_days_for_cli_and_never_for_desktop()
    {
        Assert.Equal(new Retention(30, 0), RetentionSettings.Read(h.MainConfig));
        Assert.Equal(new Retention(30, 0), RetentionSettings.Read(Path.Combine(h.Roots.Home, "missing")));
    }

    [Fact]
    public void Reads_both_settings_and_ignores_bad_values()
    {
        h.Write(Path.Combine(h.MainConfig, "settings.json"), "{\"cleanupPeriodDays\": 90, \"desktopSessionCleanupPeriodDays\": 14, \"model\": \"opus\"}");
        Assert.Equal(new Retention(90, 14), RetentionSettings.Read(h.MainConfig));
        h.Write(Path.Combine(h.MainConfig, "settings.json"), "{\"cleanupPeriodDays\": \"ninety\", \"desktopSessionCleanupPeriodDays\": -3}");
        Assert.Equal(new Retention(30, 0), RetentionSettings.Read(h.MainConfig));
        h.Write(Path.Combine(h.MainConfig, "settings.json"), "not json");
        Assert.Equal(new Retention(30, 0), RetentionSettings.Read(h.MainConfig));
    }
}
