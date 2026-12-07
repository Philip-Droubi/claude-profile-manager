// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class RunningDetectorTests : IDisposable
{
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\Claude.exe";
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private Profile P(string id) =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile))
            .Discover().Profiles.Single(p => p.Id == id);

    private RunningDetector Det() => new(platform, h.MainDesktopData);

    [Fact, Trait("Windows", "1")]
    public void Lockfile_held_means_running()
    {
        var omair = P("omair");
        using var hold = File.Open(Path.Combine(omair.Paths.DesktopData!, "lockfile"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(RunState.Running, Det().GetState(omair));
    }

    [Fact]
    public void Closed_profile_with_no_processes_is_closed()
    {
        Assert.Equal(RunState.Closed, Det().GetState(P("omair")));
    }

    [Fact]
    public void Process_with_user_data_dir_maps_to_its_profile()
    {
        var omair = P("omair");
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + omair.Paths.DesktopData + "\"", null));
        Assert.Equal(RunState.Running, Det().GetState(omair));
        Assert.Equal(RunState.Closed, Det().GetState(P("philip")));
    }

    [Fact]
    public void Main_without_flag_inferred_from_children()
    {
        platform.Processes.Add(new ProcInfo(100, 4, ClaudeExe, "\"" + ClaudeExe + "\"", null));
        platform.Processes.Add(new ProcInfo(101, 100, ClaudeExe, "\"" + ClaudeExe + "\" --type=renderer \"--user-data-dir=" + h.MainDesktopData + "\"", null));
        var main = P("main");
        Assert.Equal(RunState.Running, Det().GetState(main));
        Assert.Equal(new[] { 100, 101 }, Det().ProcessesOf(main).Select(p => p.Pid).OrderBy(x => x));
    }

    [Fact]
    public void Cli_claude_exe_is_not_desktop()
    {
        var cli = Path.Combine(h.MainDesktopData, "claude-code", "2.1.326", "a1b2c3d4", "claude.exe");
        platform.Processes.Add(new ProcInfo(200, 100, cli, "\"" + cli + "\" --output-format stream-json", null));
        Assert.Equal(RunState.Closed, Det().GetState(P("main")));
        Assert.Empty(Det().ProcessesOf(P("main")));
    }

    [Fact]
    public void Crashpad_unquoted_path_maps_to_main()
    {
        platform.Processes.Add(new ProcInfo(300, 100, @"C:\x\crashpad_handler.exe",
            @"crashpad_handler.exe --user-data-dir=" + h.MainDesktopData + " --monitor-self", null));
        Assert.Equal(RunState.Running, Det().GetState(P("main")));
    }

    [Fact]
    public void Dead_pid_session_file_is_not_CodeRunning()
    {
        Assert.Equal(RunState.Closed, Det().GetState(P("main")));   // sessions\4242.json, pid 4242 not alive
    }

    [Fact]
    public void Live_pid_session_file_is_CodeRunning()
    {
        platform.AlivePids.Add(4242);
        Assert.Equal(RunState.CodeRunning, Det().GetState(P("main")));
    }

    [Fact]
    public void Wmi_timeout_without_lock_is_Unknown()
    {
        platform.ProcessesTimeOut = true;
        Assert.Equal(RunState.Unknown, Det().GetState(P("omair")));
    }
}
