// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Safety;

public class PathGuardTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly AppPaths app;
    private readonly string appExe;
    private readonly Dictionary<string, string> lnkTargets = new(StringComparer.OrdinalIgnoreCase);
    private readonly PathGuard g;
    private UserRoots r => h.Roots;

    public PathGuardTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        appExe = Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");
        g = PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, appExe,
            p => lnkTargets.TryGetValue(p, out var t) ? t : null);
    }

    public void Dispose() => h.Dispose();

    [Fact]
    public void Refuses_Claude_Data_even_though_it_matches_Claude_dash() =>
        Assert.False(g.Check(Path.Combine(r.LocalAppData, "Claude-Data"), GuardIntent.DeleteProfile).Allowed);

    [Fact]
    public void Refuses_main_root_home_and_appdata_roots()
    {
        foreach (var intent in Enum.GetValues<GuardIntent>())
            foreach (var p in new[] { h.MainDesktopData, h.MainConfig, r.Home, r.RoamingAppData, r.LocalAppData, Path.Combine(r.RoamingAppData, "Claude") })
                Assert.False(g.Check(p, intent).Allowed, intent + " " + p);
    }

    [Fact]
    public void Refuses_dotdot_trick() =>
        Assert.False(g.Check(Path.Combine(r.RoamingAppData, "Claude-omair", "..", "Claude-Data"), GuardIntent.DeleteProfile).Allowed);

    [Fact]
    public void Refuses_outside_allowed_roots()
    {
        foreach (var p in new[] { Path.Combine(r.Home, "Documents", "a.txt"), @"D:\Projects\app", Path.Combine(r.Desktop, "notes.txt") })
            foreach (var intent in Enum.GetValues<GuardIntent>())
                Assert.False(g.Check(p, intent).Allowed, intent + " " + p);
    }

    [Fact]
    public void Refuses_sessiondata_vhdx_for_clean()
    {
        g.AllowForClean(h.MainDesktopData, new[] { "vm_bundles" });
        Assert.False(g.Check(Path.Combine(h.MainDesktopData, "vm_bundles", "claudevm.bundle", "sessiondata.vhdx"), GuardIntent.Clean).Allowed);
        Assert.True(g.Check(Path.Combine(h.MainDesktopData, "vm_bundles", "claudevm.bundle", "rootfs.vhdx"), GuardIntent.Clean).Allowed);
    }

    [Fact]
    public void Refuses_credentials_for_clean_but_profile_delete_may_remove_whole_extra_config()
    {
        var cfg = h.ExtraConfig("omair");
        g.AllowForClean(cfg, new[] { "*" });
        Assert.False(g.Check(Path.Combine(cfg, ".credentials.json"), GuardIntent.Clean).Allowed);
        Assert.False(g.Check(Path.Combine(h.ExtraDesktopData("omair"), "Local State"), GuardIntent.Clean).Allowed);
        Assert.True(g.Check(cfg, GuardIntent.DeleteProfile).Allowed);
        Assert.True(g.Check(h.ExtraDesktopData("omair"), GuardIntent.DeleteProfile).Allowed);
        Assert.True(g.Check(Path.Combine(h.LocalCache("Local"), "Claude-omair"), GuardIntent.DeleteProfile).Allowed);
    }

    [Fact]
    public void Clean_inside_main_data_allowed_only_for_registered_names()
    {
        var mainData = h.MainDesktopData;
        g.AllowForClean(mainData, new[] { "Cache", "claude-code/*" });
        Assert.True(g.Check(Path.Combine(mainData, "Cache", "x"), GuardIntent.Clean).Allowed);
        Assert.True(g.Check(Path.Combine(mainData, "claude-code", "2.1.309"), GuardIntent.Clean).Allowed);
        Assert.False(g.Check(Path.Combine(mainData, "IndexedDB"), GuardIntent.Clean).Allowed);
        Assert.False(g.Check(Path.Combine(mainData, "claude-code"), GuardIntent.Clean).Allowed);
    }

    [Fact]
    public void Restore_may_add_files_inside_main_roots_but_never_rename_them()
    {
        Assert.True(g.Check(Path.Combine(h.MainConfig, "projects", "C--x", "s.jsonl"), GuardIntent.Restore).Allowed);
        Assert.True(g.Check(Path.Combine(h.MainDesktopData, "claude-code-sessions", "a", "b", "local_1.json"), GuardIntent.Restore).Allowed);
        Assert.False(g.Check(h.MainDesktopData, GuardIntent.Restore).Allowed);
        Assert.False(g.Check(h.MainConfig, GuardIntent.Restore).Allowed);
        Assert.True(g.Check(h.ExtraDesktopData("omair"), GuardIntent.Restore).Allowed);
    }

    [Fact]
    public void CreateProfile_allows_new_slug_folders_and_our_shortcuts_only()
    {
        Assert.True(g.Check(Path.Combine(r.RoamingAppData, "Claude-client-a"), GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(Path.Combine(r.LocalAppData, "Claude-client-a", "logs"), GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(Path.Combine(r.Home, ".claude-client-a", "settings.json"), GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(Path.Combine(r.Desktop, "Claude Client A.lnk"), GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(Path.Combine(r.StartMenuPrograms, "Claude Profiles", "Claude Client A.lnk"), GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(Path.Combine(app.IconsDir, "client-a.ico"), GuardIntent.CreateProfile).Allowed);
        var ours = Path.Combine(r.Desktop, "Claude omair.lnk");
        File.WriteAllText(ours, "lnk");
        lnkTargets[ours] = appExe;
        Assert.True(g.Check(ours, GuardIntent.CreateProfile).Allowed);
        Assert.True(g.Check(ours, GuardIntent.DeleteProfile).Allowed);
    }

    [Fact]
    public void CreateProfile_refuses_reserved_slug_and_foreign_lnk()
    {
        Assert.False(g.Check(Path.Combine(r.LocalAppData, "Claude-Data"), GuardIntent.CreateProfile).Allowed);
        Assert.False(g.Check(Path.Combine(r.LocalAppData, "Claude-3p"), GuardIntent.CreateProfile).Allowed);
        Assert.False(g.Check(Path.Combine(r.RoamingAppData, "Claude"), GuardIntent.CreateProfile).Allowed);
        h.AddVirtualized("Roaming", "Claude-twin/Local State");
        Assert.False(g.Check(Path.Combine(r.RoamingAppData, "Claude-twin"), GuardIntent.CreateProfile).Allowed);
        var foreign = Path.Combine(r.Desktop, "Claude Work.lnk");
        File.WriteAllText(foreign, "lnk");
        lnkTargets[foreign] = @"C:\Windows\notepad.exe";
        Assert.False(g.Check(foreign, GuardIntent.CreateProfile).Allowed);
        Assert.False(g.Check(foreign, GuardIntent.DeleteProfile).Allowed);
    }

    [Fact]
    public void Install_allows_only_install_dir_with_expected_suffix()
    {
        Assert.True(g.Check(Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"), GuardIntent.Install).Allowed);
        Assert.True(g.Check(app.InstallDir, GuardIntent.Install).Allowed);
        Assert.True(g.Check(Path.Combine(r.StartMenuPrograms, "Profile Manager for Claude.lnk"), GuardIntent.Install).Allowed);
        Assert.False(g.Check(r.LocalPrograms, GuardIntent.Install).Allowed);
        Assert.False(g.Check(Path.Combine(r.LocalPrograms, "Other App"), GuardIntent.Install).Allowed);
    }

    [Fact]
    public void Write_allows_new_transcript_in_extra_config_but_not_overwrite()
    {
        var newFile = Path.Combine(h.ExtraConfig("omair"), "projects", "C--x", "new.jsonl");
        Assert.True(g.Check(newFile, GuardIntent.Write).Allowed);
        var existing = h.AddTranscript(h.ExtraConfig("omair"), @"C:\x", "old");
        Assert.False(g.Check(existing, GuardIntent.Write).Allowed);
        Assert.True(g.Check(Path.Combine(h.ExtraConfig("omair"), "settings.json"), GuardIntent.Write).Allowed);
        Assert.True(g.Check(h.MainGlobalState, GuardIntent.Write).Allowed);
        Assert.False(g.Check(Path.Combine(h.MainDesktopData, "Local State"), GuardIntent.Write).Allowed);
    }

    [Fact]
    public void Refuses_windows_apps_and_reparse_ancestors()
    {
        Assert.False(g.Check(@"C:\Program Files\WindowsApps\Claude_1\app\x", GuardIntent.Clean).Allowed);
        var target = Path.Combine(r.Temp, "outside-target");
        Directory.CreateDirectory(target);
        var link = Path.Combine(r.RoamingAppData, "Claude-linked");
        Junction.Create(link, target);
        Assert.False(g.Check(Path.Combine(link, "Cache"), GuardIntent.DeleteProfile).Allowed);
        Assert.True(g.Check(link, GuardIntent.DeleteProfile).Allowed);   // the link itself may be removed, as a link
    }
}
