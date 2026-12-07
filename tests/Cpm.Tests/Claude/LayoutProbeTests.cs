// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class LayoutProbeTests
{
    private static readonly ClaudeInstall Msix = new(InstallKind.Msix, "6.6395.0.0", null, "Claude_pzs8sxrjxfjjc", null);

    [Fact]
    public void ThisPc_main_is_Claude_Data()
    {
        using var h = FakeHome.ThisPc();
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.Equal(LayoutKind.ClaudeData, l.Kind);
        Assert.EndsWith(Path.Combine("Claude-Data", "claude_pzs8sxrjxfjjc"), l.MainDesktopData);
        Assert.False(l.SafeMode);
    }

    [Fact]
    public void Old_layout_main_is_AppData_Claude()
    {
        using var h = FakeHome.Create().AddMainClaudeData("AppDataRoaming");
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.Equal(LayoutKind.AppDataRoaming, l.Kind);
        Assert.Equal(Path.Combine(h.Roots.RoamingAppData, "Claude"), l.MainDesktopData);
    }

    [Fact]
    public void Virtualized_main_is_found_in_LocalCache()
    {
        using var h = FakeHome.Create().AddMainClaudeData("Virtualized");
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.Equal(LayoutKind.Virtualized, l.Kind);
        Assert.Equal(h.MainDesktopData, l.MainDesktopData);
    }

    [Fact]
    public void Marker_without_data_is_not_main()
    {
        using var h = FakeHome.Create();
        h.Write(Path.Combine(h.Roots.RoamingAppData, "Claude", ".user-data-left.claude_pzs8sxrjxfjjc"), "{\"realPath\":\"moved\"}");
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.NotEqual(Path.Combine(h.Roots.RoamingAppData, "Claude"), l.MainDesktopData);
        Assert.NotEqual(LayoutKind.AppDataRoaming, l.Kind);
    }

    [Fact]
    public void Unknown_layout_turns_on_safe_mode_with_reason()
    {
        using var h = FakeHome.Create();
        h.Write(Path.Combine(h.Roots.RoamingAppData, "Claude", ".user-data-left.claude_pzs8sxrjxfjjc"), "{\"realPath\":\"moved\"}");
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.Equal(LayoutKind.Unknown, l.Kind);
        Assert.True(l.SafeMode);
        Assert.False(string.IsNullOrWhiteSpace(l.Reason));
    }

    [Fact]
    public void Fresh_install_without_data_is_InstalledNotStarted_not_safe_mode()
    {
        using var h = FakeHome.Create();
        var l = LayoutProbe.Probe(h.Roots, Msix, OsKind.Windows);
        Assert.Equal(LayoutKind.InstalledNotStarted, l.Kind);
        Assert.False(l.SafeMode);
        Assert.Null(l.MainDesktopData);
    }

    [Fact]
    public void No_claude_at_all_is_NotInstalled()
    {
        using var h = FakeHome.Create();
        Assert.Equal(LayoutKind.NotInstalled, LayoutProbe.Probe(h.Roots, ClaudeInstall.None, OsKind.Windows).Kind);
    }
}
