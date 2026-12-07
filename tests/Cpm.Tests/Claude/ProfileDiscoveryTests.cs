// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class ProfileDiscoveryTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private ProfileDiscovery Disc() => new(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile));

    public void Dispose() => h.Dispose();

    [Fact]
    public void ThisPc_profiles_are_main_omair_philip_in_that_order()
    {
        var d = Disc().Discover();
        Assert.Equal(new[] { "main", "omair", "philip" }, d.Profiles.Select(p => p.Id));
        Assert.Equal(ProfileKind.Main, d.Profiles[0].Kind);
        Assert.Equal(h.MainDesktopData, d.Profiles[0].Paths.DesktopData);
        Assert.Equal(h.MainConfig, d.Profiles[0].Paths.CodeConfig);
        Assert.Equal(h.MainGlobalState, d.Profiles[0].Paths.CodeGlobalState);
        var omair = d.Profiles[1];
        Assert.Equal(ProfileKind.Extra, omair.Kind);
        Assert.Equal(h.ExtraDesktopData("omair"), omair.Paths.DesktopData);
        Assert.Equal(h.ExtraConfig("omair"), omair.Paths.CodeConfig);
        Assert.Equal(h.ExtraGlobalState("omair"), omair.Paths.CodeGlobalState);
        Assert.Single(omair.Launchers);
        Assert.False(omair.Launchers[0].Broken);
    }

    [Fact]
    public void Claude_Data_is_never_a_profile_called_Data()
    {
        h.Write(Path.Combine(h.Roots.RoamingAppData, "Claude-Data", "Local State"), "{}");
        h.Write(Path.Combine(h.Roots.RoamingAppData, "Claude-3p", "Local State"), "{}");
        var ids = Disc().Discover().Profiles.Select(p => p.Id).ToList();
        Assert.DoesNotContain("Data", ids, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("3p", ids, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Work_logs_only_folder_is_a_leftover()
    {
        var d = Disc().Discover();
        var work = Assert.Single(d.Leftovers, x => x.Label == "Work");
        Assert.Contains(work.Paths, p => p.EndsWith(Path.Combine("LocalCache", "Local", "Claude-Work"), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(d.Profiles, p => p.Id.Equals("Work", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Virtualized_logs_are_listed_in_LogDirs()
    {
        var omair = Disc().Discover().Profiles.Single(p => p.Id == "omair");
        Assert.Contains(omair.Paths.LogDirs, l => l.Equals(Path.Combine(h.LocalCache("Local"), "Claude-omair", "logs"), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Broken_vbs_with_unexpanded_percent_is_flagged()
    {
        var d = Disc().Discover();
        Assert.Contains(d.OrphanLaunchers, x => x.Broken && x.Problem!.Contains("%USERPROFILE%"));
    }

    [Fact]
    public void Discovers_arabic_slug_profile()
    {
        h.AddExtraProfile("أحمد");
        Assert.Contains(Disc().Discover().Profiles, p => p.Id == "أحمد");
    }

    [Fact]
    public void User_wide_CLAUDE_CONFIG_DIR_becomes_main_config_and_global_state_moves_inside_it()
    {
        var custom = Path.Combine(h.Roots.Home, "ClaudeConfig");
        Directory.CreateDirectory(custom);
        platform.UserEnv["CLAUDE_CONFIG_DIR"] = custom;
        var main = Disc().Discover().Profiles[0];
        Assert.Equal(custom, main.Paths.CodeConfig);
        Assert.Equal(Path.Combine(custom, ".claude.json"), main.Paths.CodeGlobalState);
    }

    [Fact]
    public void Lone_claude_slug_config_with_projects_is_a_CodeOnly_profile()
    {
        h.AddTranscript(h.ExtraConfig("solo"), @"C:\work\solo", "11111111-1111-1111-1111-111111111111");
        var solo = Assert.Single(Disc().Discover().Profiles, p => p.Id == "solo");
        Assert.Equal(ProfileKind.CodeOnly, solo.Kind);
        Assert.Null(solo.Paths.DesktopData);
    }

    [Fact]
    public void Empty_lone_claude_slug_config_is_a_leftover()
    {
        Directory.CreateDirectory(h.ExtraConfig("ghost"));
        var d = Disc().Discover();
        Assert.DoesNotContain(d.Profiles, p => p.Id == "ghost");
        Assert.Contains(d.Leftovers, x => x.Label == "ghost");
    }

    [Fact]
    public void Virtualized_extra_profile_is_marked()
    {
        h.AddVirtualized("Roaming", "Claude-boxed/Local State");
        var boxed = Assert.Single(Disc().Discover().Profiles, p => p.Id == "boxed");
        Assert.True(boxed.Paths.DesktopDataVirtualized);
    }
}
