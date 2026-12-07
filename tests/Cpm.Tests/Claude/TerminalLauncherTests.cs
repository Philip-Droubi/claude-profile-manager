// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform.Windows;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class TerminalLauncherTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private Profile Get(string id) =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover()
            .Profiles.Single(p => p.Id == id);

    private TerminalLauncher Launcher(bool claudeOnPath = false) => new(platform, h.MainDesktopData, _ => claudeOnPath);

    private static string Script(IReadOnlyList<string> args) => args[args.ToList().IndexOf("-Command") + 1];

    [Fact]
    public void Terminal_command_sets_config_dir_and_path_inside_the_shell_command()
    {
        var omair = Get("omair");
        Launcher().Open(omair, @"C:\React\raf-project", "claude");
        var t = Assert.Single(platform.Terminals);
        Assert.Equal(h.ExtraConfig("omair"), t.Env["CLAUDE_CONFIG_DIR"]);
        Assert.Equal("Claude omair", t.Title);

        var (_, args) = TerminalCommand.Build(t.Folder, t.Env, t.Command, t.Title, @"C:\wt.exe");
        var script = Script(args);
        var cliDir = Path.Combine(h.MainDesktopData, "claude-code", "2.1.326", "a1b2c3d4");
        Assert.Contains("$env:CLAUDE_CONFIG_DIR='" + h.ExtraConfig("omair") + "'", script);
        Assert.Contains("$env:PATH='" + cliDir + ";'+$env:PATH", script);
        Assert.EndsWith("claude", script);
        Assert.True(script.IndexOf("$env:PATH", StringComparison.Ordinal) < script.IndexOf("; claude", StringComparison.Ordinal));
    }

    [Fact]
    public void Path_is_left_alone_when_claude_is_already_on_it()
    {
        Launcher(claudeOnPath: true).Open(Get("omair"), @"C:\x", null);
        Assert.DoesNotContain("$env:PATH", platform.Terminals[0].Command ?? "");
    }

    [Fact]
    public void Terminal_for_main_removes_config_dir()
    {
        Launcher().Open(Get("main"), @"C:\x", null);
        var t = Assert.Single(platform.Terminals);
        Assert.True(t.Env.ContainsKey("CLAUDE_CONFIG_DIR"));
        Assert.Null(t.Env["CLAUDE_CONFIG_DIR"]);
        var script = Script(TerminalCommand.Build(t.Folder, t.Env, t.Command, t.Title, null).Args);
        Assert.StartsWith("Remove-Item Env:CLAUDE_CONFIG_DIR -ErrorAction SilentlyContinue;", script);
    }

    [Fact]
    public void Terminal_quotes_folder_and_doubles_single_quotes()
    {
        var folder = @"C:\Users\Test User\it's here";
        Launcher().Open(Get("omair"), folder, null);
        var t = platform.Terminals[0];
        var (exe, args) = TerminalCommand.Build(t.Folder, t.Env, t.Command, t.Title, @"C:\wt.exe");
        Assert.Equal(@"C:\wt.exe", exe);
        Assert.Equal(folder, args[args.ToList().IndexOf("-d") + 1]);   // one argument: the process quotes it
        Assert.Contains(@"Set-Location -LiteralPath 'C:\Users\Test User\it''s here'", Script(args));
    }

    [Fact]
    public void Sign_in_state_reads_key_names_only()
    {
        var omair = Get("omair");
        Assert.Equal(CliSignInState.SignedIn, Launcher().SignInState(omair));   // FakeHome writes claudeAiOauth
        File.WriteAllText(Path.Combine(h.ExtraConfig("omair"), ".credentials.json"), "{\"mcpOAuth\":{\"x\":\"sk-ant-FAKE\"}}");
        Assert.Equal(CliSignInState.NotSignedIn, Launcher().SignInState(omair));
        File.WriteAllText(Path.Combine(h.ExtraConfig("omair"), ".credentials.json"), "not json sk-ant-FAKE");
        Assert.Equal(CliSignInState.NotSignedIn, Launcher().SignInState(omair));
        File.Delete(Path.Combine(h.ExtraConfig("omair"), ".credentials.json"));
        Assert.Equal(CliSignInState.NotSignedIn, Launcher().SignInState(omair));
        Assert.DoesNotContain(TestLogSink.AllLogTexts, t => t.Contains("sk-ant-FAKE"));
    }
}
