// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class ClaudeCloserTests : IDisposable
{
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover();

    private ClaudeCloser Closer(DiscoveryResult d) =>
        new(new RunningDetector(platform, d.Layout.MainDesktopData), platform, TimeSpan.FromMilliseconds(20));

    [Fact]
    public async Task Closer_continues_when_lock_released()
    {
        var d = Discover();
        var omair = d.Profiles.Single(p => p.Id == "omair");
        var lockfile = Path.Combine(omair.Paths.DesktopData!, "lockfile");
        File.WriteAllText(lockfile, "");
        var held = new FileStream(lockfile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var wait = Closer(d).WaitUntilClosedAsync(omair, TimeSpan.FromSeconds(10), new CancelFlag());
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);
        held.Dispose();
        Assert.True(await wait);
    }

    [Fact]
    public async Task Closer_gives_up_after_the_timeout_and_on_cancel()
    {
        var d = Discover();
        var omair = d.Profiles.Single(p => p.Id == "omair");
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + omair.Paths.DesktopData + "\"", null));
        Assert.False(await Closer(d).WaitUntilClosedAsync(omair, TimeSpan.FromMilliseconds(100), new CancelFlag()));
        var flag = new CancelFlag();
        flag.Set();
        Assert.False(await Closer(d).WaitUntilClosedAsync(omair, TimeSpan.FromSeconds(10), flag));
    }

    [Fact]
    public void Force_close_kills_only_that_profiles_processes()
    {
        var d = Discover();
        var omair = d.Profiles.Single(p => p.Id == "omair");
        platform.Processes.Add(new ProcInfo(100, 4, ClaudeExe, "\"" + ClaudeExe + "\"", null));                                     // main
        platform.Processes.Add(new ProcInfo(101, 100, ClaudeExe, "\"" + ClaudeExe + "\" --type=renderer \"--user-data-dir=" + h.MainDesktopData + "\"", null));
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + omair.Paths.DesktopData + "\"", null));
        platform.Processes.Add(new ProcInfo(501, 500, ClaudeExe, "\"" + ClaudeExe + "\" --type=gpu-process \"--user-data-dir=" + omair.Paths.DesktopData + "\"", null));
        Closer(d).ForceClose(omair);
        Assert.Equal(new[] { 500, 501 }, platform.Killed.OrderBy(x => x));
    }
}
