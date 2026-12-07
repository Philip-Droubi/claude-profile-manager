// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class LauncherTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;

    public LauncherTests() => app = new AppPaths(h.Roots, OsKind.Windows);

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() => new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(app.RegistryFile)).Discover();

    private PathGuard Guard() => PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily,
        Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"), link => platform.ReadShortcut(link)?.Target);

    [Fact]
    public void Main_spec_has_no_flag_and_removes_inherited_config_dir()
    {
        var main = Discover().Profiles[0];
        var spec = Launcher.Build(main, platform.Install, OsKind.Windows);
        Assert.Equal(platform.Install.LauncherPath, spec.Exe);
        Assert.Empty(spec.Args);
        Assert.True(spec.Env.ContainsKey("CLAUDE_CONFIG_DIR"));
        Assert.Null(spec.Env["CLAUDE_CONFIG_DIR"]);

        // A user-wide value is the user's own choice: it is kept.
        var kept = Launcher.Build(main, platform.Install, OsKind.Windows, userConfigDir: @"D:\ClaudeConfig");
        Assert.Equal(@"D:\ClaudeConfig", kept.Env["CLAUDE_CONFIG_DIR"]);
    }

    [Fact]
    public void Extra_spec_passes_dir_with_space_as_one_argument()
    {
        var omair = Discover().Profiles.Single(p => p.Id == "omair");
        Assert.Contains(" ", omair.Paths.DesktopData);   // "Test User"
        var spec = Launcher.Build(omair, platform.Install, OsKind.Windows);
        Assert.Equal(new[] { "--user-data-dir=" + omair.Paths.DesktopData }, spec.Args);
        Assert.Equal(omair.Paths.CodeConfig, spec.Env["CLAUDE_CONFIG_DIR"]);
    }

    [Fact]
    public void Standalone_install_uses_its_exe()
    {
        var standalone = new ClaudeInstall(InstallKind.Standalone, "1.2.3", @"C:\Users\x\AppData\Local\AnthropicClaude\claude.exe", null, null);
        var omair = Discover().Profiles.Single(p => p.Id == "omair");
        Assert.Equal(standalone.LauncherPath, Launcher.Build(omair, standalone, OsKind.Windows).Exe);
        Assert.Throws<InvalidOperationException>(() => Launcher.Build(omair, ClaudeInstall.None, OsKind.Windows));
    }

    [Fact]
    public void Ensure_folders_creates_logs_folder_before_launch()
    {
        h.AddExtraProfile("fresh", signedIn: false, withConfig: false, logsVirtualized: true);
        var fresh = Discover().Profiles.Single(p => p.Id == "fresh");
        var logs = Path.Combine(h.Roots.LocalAppData, "Claude-fresh", "logs");
        var config = h.ExtraConfig("fresh");
        Assert.False(Directory.Exists(logs));
        Launcher.EnsureFolders(fresh, h.Roots, Guard(), OsKind.Windows);
        Assert.True(Directory.Exists(logs));
        Assert.True(Directory.Exists(config));
        Assert.True(Directory.Exists(fresh.Paths.DesktopData));
    }

    [Fact]
    public void Ensure_folders_leaves_the_main_profile_and_mac_alone()
    {
        var d = Discover();
        var before = Directory.GetDirectories(h.Roots.LocalAppData).Length;
        Launcher.EnsureFolders(d.Profiles[0], h.Roots, Guard(), OsKind.Windows);
        Launcher.EnsureFolders(d.Profiles.Single(p => p.Id == "philip"), h.Roots, Guard(), OsKind.Mac);
        Assert.Equal(before, Directory.GetDirectories(h.Roots.LocalAppData).Length);
    }

    [Fact]
    public void Shortcut_points_to_launch_switch()
    {
        var omair = Discover().Profiles.Single(p => p.Id == "omair");
        var exe = Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");
        var icon = Path.Combine(app.IconsDir, "omair.ico");
        Shortcuts.Create(omair, exe, icon, desktop: true, startMenu: true, h.Roots, platform, Guard());

        var desk = platform.Shortcuts[Path.Combine(h.Roots.Desktop, "Claude omair.lnk")];
        Assert.Equal(exe, desk.Target);
        Assert.Equal("--launch omair", desk.Arguments);
        Assert.Equal(icon, desk.IconPath);
        var menu = platform.Shortcuts[Path.Combine(h.Roots.StartMenuPrograms, "Claude Profiles", "Claude omair.lnk")];
        Assert.Equal("--launch omair", menu.Arguments);

        Shortcuts.Remove(omair, h.Roots, platform, Guard());
        Assert.False(File.Exists(desk.LinkPath));
        Assert.False(File.Exists(menu.LinkPath));
    }

    [Fact]
    public void Shortcut_names_drop_characters_windows_refuses()
    {
        Assert.Equal("Claude Work - Acme.lnk", Shortcuts.FileName("Work: Acme"));
        Assert.Equal("Claude Work – Acme.lnk", Shortcuts.FileName("Work – Acme"));
        Assert.Equal("--launch \"my id\"", Shortcuts.Arguments("my id"));
    }

    [Fact]
    public void Remove_keeps_a_shortcut_that_is_not_ours()
    {
        var omair = Discover().Profiles.Single(p => p.Id == "omair");
        var foreign = Path.Combine(h.Roots.Desktop, "Claude omair.lnk");
        platform.CreateShortcut(new Cpm.Core.Platform.ShortcutSpec(foreign, @"C:\Other\tool.exe", "", "", "", ""));
        Shortcuts.Remove(omair, h.Roots, platform, Guard());
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void Initials_come_from_at_most_two_words()
    {
        Assert.Equal("O", Initials.Of("omair"));
        Assert.Equal("LK", Initials.Of("Lina Khoury"));
        Assert.Equal("أ", Initials.Of("أحمد"));
        Assert.Equal("AB", Initials.Of("Anna Bell Carter"));
    }
}
