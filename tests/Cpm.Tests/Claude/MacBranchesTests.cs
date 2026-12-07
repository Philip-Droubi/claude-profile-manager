// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Platform.Mac;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

/// <summary>The Mac branches (preview in 1.0): discovery, running state, launch and profile creation.</summary>
public sealed class MacBranchesTests : IDisposable
{
    private readonly FakeHome h = FakeHome.MacShaped();
    private readonly FakePlatform plat = new()
    {
        Os = OsKind.Mac,
        Install = new ClaudeInstall(InstallKind.Standalone, "1.0.0", "/Applications/Claude.app", null, null),
    };

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() =>
        new ProfileDiscovery(h.Roots, plat, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Mac).RegistryFile)).Discover();

    private Profile Omair() => Discover().Profiles.Single(p => p.Id == "omair");

    private const string ClaudeExe = "/Applications/Claude.app/Contents/MacOS/Claude";

    [Fact]
    public void Mac_layout_fake_home_discovers_main_and_extra()
    {
        var d = Discover();
        Assert.Contains(d.Profiles, p => p.Kind == ProfileKind.Main);
        var omair = Assert.Single(d.Profiles, p => p.Id == "omair");
        Assert.Equal(Path.Combine(h.Roots.RoamingAppData, "Claude-omair"), omair.Paths.DesktopData);
    }

    [Fact]
    public void Mac_platform_cannot_clean_in_1_0()
    {
        var mac = new MacPlatform(h.Roots);
        Assert.Equal(OsKind.Mac, mac.Os);
        Assert.False(mac.CanClean);
        Assert.False(mac.IsInsideClaudePackageView());
    }

    [Fact]
    public void An_inherited_config_variable_is_not_the_main_profiles_folder_on_a_mac()
    {
        // Started from a shell that exported another profile's folder: the main profile must not take it over.
        var before = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", "/Users/alex/.claude-work");
        try { Assert.Null(new MacPlatform(h.Roots).UserEnvironmentVariable("CLAUDE_CONFIG_DIR")); }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", before); }
    }

    private RunState State(string? lockTarget)
    {
        var omair = Omair();
        return new RunningDetector(plat, h.MainDesktopData, readLink: path =>
            path == Path.Combine(omair.Paths.DesktopData!, "SingletonLock") ? lockTarget : null).GetState(omair);
    }

    [Fact]
    public void Singleton_lock_with_live_claude_pid_means_running()
    {
        plat.AlivePids.Add(412);
        plat.Processes.Add(new ProcInfo(412, 1, ClaudeExe, ClaudeExe + " --some-other-flag", null));
        Assert.Equal(RunState.Running, State("alex-mbp.local-412"));
    }

    [Fact]
    public void A_claude_process_with_the_profiles_folder_means_running()
    {
        var data = Omair().Paths.DesktopData!;
        plat.Processes.Add(new ProcInfo(500, 1, ClaudeExe, ClaudeExe + " --user-data-dir=" + data, null));
        Assert.Equal(RunState.Running, State(null));
    }

    [Fact]
    public void Singleton_lock_with_dead_pid_means_closed()
    {
        Assert.Equal(RunState.Closed, State("alex-mbp.local-412"));   // 412 is not alive: a stale lock from a crash
    }

    [Fact]
    public void After_a_normal_quit_no_lock_and_no_process_means_closed()
    {
        // Chromium deletes SingletonLock when Claude quits normally: no lock and no Claude process for the profile.
        Assert.Equal(RunState.Closed, State(null));
        // Another profile's Claude does not make this one running.
        plat.Processes.Add(new ProcInfo(700, 1, ClaudeExe, ClaudeExe + " --user-data-dir=/Users/alex/Library/Application Support/Claude-other", null));
        Assert.Equal(RunState.Closed, State(null));
    }

    [Fact]
    public void Unconfirmed_mac_state_is_unknown_and_blocks_desktop_parts()
    {
        // A lock that cannot be read is not "closed".
        Assert.Equal(RunState.Unknown, State("not-a-host-pid"));
        // A live pid that is not Claude is not a confirmed lock either.
        plat.AlivePids.Add(77);
        plat.Processes.Add(new ProcInfo(77, 1, "/usr/bin/vim", "/usr/bin/vim notes.txt", null));
        Assert.Equal(RunState.Unknown, State("alex-mbp.local-77"));
        // (BackupPlanner turns Unknown into a blocker for the desktop parts: "Could not check whether Claude (…) is closed".)
    }

    [Fact]
    public void The_main_profile_is_running_while_a_claude_without_a_profile_folder_runs()
    {
        var main = Discover().Profiles.Single(p => p.Kind == ProfileKind.Main);
        RunState Main() => new RunningDetector(plat, h.MainDesktopData, readLink: _ => null).GetState(main);
        Assert.Equal(RunState.Closed, Main());
        plat.Processes.Add(new ProcInfo(800, 1, ClaudeExe, ClaudeExe, null));   // the main app carries no --user-data-dir
        Assert.Equal(RunState.Running, Main());
    }

    [Fact]
    public void A_code_session_does_not_hide_an_unknown_desktop()
    {
        // Callers read CodeRunning as "the desktop app is closed": only a confirmed closed desktop allows it.
        var sessions = Path.Combine(Omair().Paths.CodeConfig!, "sessions");
        Directory.CreateDirectory(sessions);
        File.WriteAllText(Path.Combine(sessions, "600.json"), "{}");
        plat.AlivePids.Add(600);
        Assert.Equal(RunState.Unknown, State("not-a-host-pid"));          // an unreadable lock: not confirmed closed
        Assert.Equal(RunState.CodeRunning, State("alex-mbp.local-412"));   // a stale lock: closed, so only Code runs
        Assert.Equal(RunState.CodeRunning, State(null));                   // no lock, no Claude: closed
    }

    [Fact]
    public void Mac_launch_uses_open_n_with_env_and_user_data_dir()
    {
        var omair = Omair();
        var spec = Launcher.Build(omair, plat.Install, OsKind.Mac);
        Assert.Equal("/usr/bin/open", spec.Exe);
        Assert.Equal(new[] { "-n", "-a", "/Applications/Claude.app", "--env", "CLAUDE_CONFIG_DIR=" + omair.Paths.CodeConfig,
            "--args", "--user-data-dir=" + omair.Paths.DesktopData }, spec.Args);
        Assert.Equal(omair.Paths.CodeConfig, spec.Env["CLAUDE_CONFIG_DIR"]);
    }

    [Fact]
    public void Mac_terminal_finds_the_newest_bundled_claude()
    {
        foreach (var (ver, done) in new[] { ("2.1.300", true), ("2.1.326", true), ("2.1.400", false) })
        {
            var dir = Path.Combine(h.MainDesktopData, "claude-code", ver);
            Directory.CreateDirectory(dir);
            if (done) File.WriteAllText(Path.Combine(dir, "claude"), "bin");   // 2.1.400 is still downloading
        }
        var omair = Omair();
        new TerminalLauncher(plat, h.MainDesktopData, isOnPath: _ => false).Open(omair, "/Users/alex/Projects/shop", "claude --resume abc");
        var t = Assert.Single(plat.Terminals);
        var expected = Path.Combine(h.MainDesktopData, "claude-code", "2.1.326");
        // After the user's own PATH: a Claude Code the user installed comes first; Desktop's copy is the fallback.
        Assert.Equal("export PATH=\"$PATH\"':" + expected + "'; claude --resume abc", t.Command);
        Assert.Equal(omair.Paths.CodeConfig, t.Env["CLAUDE_CONFIG_DIR"]);
    }

    private sealed class NoIcons : IIconMaker
    {
        public string Make(string id, string displayName, string colorHex) => "";
    }

    [Fact]
    public void Mac_create_makes_no_logs_folder_and_no_shortcut()
    {
        var app = new AppPaths(h.Roots, OsKind.Mac);
        var exe = Path.Combine(app.InstallDir, "Contents", "MacOS", "ClaudeProfileManager");
        var guard = PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, "", exe, l => plat.ReadShortcut(l)?.Target);
        var reg = new ProfileRegistry(app.RegistryFile);
        var p = new ProfileCreator(h.Roots, plat, reg, guard, new NoIcons(), exe)
            .Create(new CreateOptions("Client A", "#7C3AED", true, true, null), new ProfileDiscovery(h.Roots, plat, reg).Discover());
        Assert.True(Directory.Exists(Path.Combine(h.Roots.RoamingAppData, "Claude-client-a")));
        Assert.True(Directory.Exists(Path.Combine(h.Roots.Home, ".claude-client-a")));
        Assert.False(Directory.Exists(Path.Combine(h.Roots.LocalAppData, "Claude-client-a", "logs")));
        Assert.Empty(plat.Shortcuts);
        Assert.Equal("client-a", p.Id);
    }
}
