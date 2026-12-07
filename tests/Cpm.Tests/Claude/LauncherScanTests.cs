// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class LauncherScanTests
{
    [Fact]
    public void Reads_config_dir_and_user_data_dir_from_utf16_vbs()
    {
        using var h = FakeHome.ThisPc();
        var all = LauncherScan.Scan(h.Roots);
        var omair = Assert.Single(all, l => l.Path.EndsWith("Launch-Claude-omair.vbs", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LauncherKind.OldVbs, omair.Kind);
        Assert.Equal(h.ExtraDesktopData("omair"), omair.UserDataDir);
        Assert.Equal(h.ExtraConfig("omair"), omair.ConfigDir);
        Assert.False(omair.Broken);
    }

    [Fact]
    public void Missing_target_folder_is_broken()
    {
        using var h = FakeHome.Create();
        h.AddVbsLauncher("ClaudeProfileShortcuts", "Launch-Claude-gone", Path.Combine(h.Roots.RoamingAppData, "Claude-gone"), h.ExtraConfig("gone"));
        var l = Assert.Single(LauncherScan.Scan(h.Roots));
        Assert.True(l.Broken);
        Assert.Contains("Claude-gone", l.Problem);
    }
}
