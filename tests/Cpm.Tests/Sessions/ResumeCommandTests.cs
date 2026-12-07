// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Sessions;

public class ResumeCommandTests : IDisposable
{
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private Profile Omair() =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover()
            .Profiles.Single(p => p.Id == "omair");

    private static SessionInfo Session(SessionKind kind, string? cwd, string? transcript, string cli = "c1") =>
        new("omair", kind, kind == SessionKind.Cli ? cli : "local_r1", cli, cwd, "t", null, null, null, false, false, null,
            transcript, 10, false, cwd != null && !Directory.Exists(cwd), null);

    [Fact]
    public void Resume_runs_in_the_session_folder_by_id()
    {
        var cwd = Path.Combine(h.Roots.Home, "work");
        Directory.CreateDirectory(cwd);
        Assert.Equal((cwd, "claude --resume c1"), ResumeCommand.For(Session(SessionKind.Cli, cwd, @"C:\t\c1.jsonl"), h.Roots.Home));
    }

    [Fact]
    public void Resume_uses_transcript_path_when_folder_missing()
    {
        var transcript = Path.Combine(h.Roots.Home, ".claude-omair", "projects", "C--gone", "it's c1.jsonl");
        var (folder, command) = ResumeCommand.For(Session(SessionKind.Cli, Path.Combine(h.Roots.Home, "gone"), transcript), h.Roots.Home);
        Assert.Equal(h.Roots.Home, folder);
        Assert.Equal("claude --resume '" + transcript.Replace("'", "''") + "'", command);
    }

    [Fact]
    public void Resume_blocked_while_session_is_live()
    {
        var omair = Omair();
        h.Write(Path.Combine(h.ExtraConfig("omair"), "sessions", "4242.json"), "{\"pid\":4242,\"sessionId\":\"c1\",\"cwd\":\"C:\\\\x\"}");
        platform.AlivePids.Add(4242);
        var run = new RunningDetector(platform, h.MainDesktopData);
        Assert.NotNull(ResumeCommand.BlockedReason(Session(SessionKind.Cli, null, "x", "c1"), omair, run));
        Assert.Null(ResumeCommand.BlockedReason(Session(SessionKind.Cli, null, "x", "c2"), omair, run));
        platform.AlivePids.Clear();
        Assert.Null(ResumeCommand.BlockedReason(Session(SessionKind.Cli, null, "x", "c1"), omair, run));
    }

    [Fact]
    public void Desktop_session_is_blocked_while_the_profile_runs()
    {
        var omair = Omair();
        var run = new RunningDetector(platform, h.MainDesktopData);
        Assert.Null(ResumeCommand.BlockedReason(Session(SessionKind.DesktopCode, null, "x"), omair, run));
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + omair.Paths.DesktopData + "\"", null));
        Assert.NotNull(ResumeCommand.BlockedReason(Session(SessionKind.DesktopCode, null, "x"), omair, run));
        Assert.Null(ResumeCommand.BlockedReason(Session(SessionKind.Cli, null, "x"), omair, run));   // a CLI session may resume beside Claude
    }
}
