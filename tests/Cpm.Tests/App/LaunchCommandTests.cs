// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.Cli;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

public class LaunchCommandTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly List<string> errors = new();

    public LaunchCommandTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => h.Dispose();

    private int Run(string id) => LaunchCommand.Run(id, h.Roots, platform, errors.Add);

    [Fact]
    public void Launch_unknown_profile_exits_2()
    {
        Assert.Equal(2, Run("nobody"));
        Assert.Empty(platform.Started);
        Assert.Single(errors);
        Assert.Contains("nobody", errors[0]);
        Assert.Contains("nobody", File.ReadAllText(new AppPaths(h.Roots, OsKind.Windows).ActivityLogFile));
    }

    [Fact]
    public void Launch_extra_starts_claude_with_its_folders()
    {
        Assert.Equal(0, Run("omair"));
        var (exe, args, env) = Assert.Single(platform.Started);
        Assert.Equal(platform.Install.LauncherPath, exe);
        Assert.Equal(new[] { "--user-data-dir=" + h.ExtraDesktopData("omair") }, args);
        Assert.Equal(h.ExtraConfig("omair"), env["CLAUDE_CONFIG_DIR"]);
        Assert.True(Directory.Exists(Path.Combine(h.Roots.LocalAppData, "Claude-omair", "logs")));
        Assert.Empty(errors);
    }

    [Fact]
    public void Launch_main_keeps_a_user_wide_config_dir()
    {
        platform.UserEnv["CLAUDE_CONFIG_DIR"] = h.MainConfig;
        Assert.Equal(0, Run("main"));
        Assert.Equal(h.MainConfig, platform.Started[0].Env["CLAUDE_CONFIG_DIR"]);
    }

    [Fact]
    public void Launch_without_claude_exits_4()
    {
        platform.Install = ClaudeInstall.None;
        Assert.Equal(4, Run("omair"));
        Assert.Empty(platform.Started);
        Assert.Single(errors);
    }

    [Fact]
    public void Launch_inside_claude_view_reopens_outside_first()
    {
        platform.InsideView = true;
        Assert.Equal(0, Run("omair"));
        Assert.Empty(platform.Started);
        var (_, arguments) = Assert.Single(platform.Relaunched);
        Assert.Equal("--launch omair", arguments);
        // Folders made from inside the package view would land in Claude's private copy: none are made here.
        Assert.False(Directory.Exists(Path.Combine(h.Roots.LocalAppData, "Claude-omair", "logs")));
    }

    [Fact]
    public void Launch_is_case_insensitive_on_windows()
    {
        Assert.Equal(0, Run("OMAIR"));
        Assert.Single(platform.Started);
    }
}
