// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Health;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Health;

/// <summary>Task 23's review round: what the reviewers confirmed in the health checks.</summary>
public class HealthReviewFixTests
{
    private static HealthCheck Run(HealthScene s, string id, HealthContext? ctx = null) => HealthService.Checks.Single(c => c.Id == id).Run(ctx ?? s.Ctx());

    // ------------------------------------------------------------------ important

    [Fact]
    public void A_fix_waits_for_an_unfinished_restore_into_the_profile()
    {
        using var s = new HealthScene();
        s.AddNearSession();
        var settings = Path.Combine(s.H.ExtraConfig("omair"), "settings.json");
        File.WriteAllText(settings, "{\"cleanupPeriodDays\": 30}");
        RestoreJournal.Save(s.S.Paths.JournalDir, new RestoreJournalData
        {
            Id = "j1", ProfileId = "omair", DisplayName = "omair", Target = RestoreTarget.AddTo, Step = 4,
            StagingDir = Path.Combine(s.S.Paths.StagingDir, "j1"), CreatedUtc = HealthScene.Now.AddMinutes(-5),
        });
        var service = new HealthService();
        Assert.False(service.Fix("retention", s.Ctx()));
        Assert.Equal(L.F("A restore into {0} has not finished. Finish or undo it first.", "omair"), service.LastFixError);
        Assert.Equal("{\"cleanupPeriodDays\": 30}", File.ReadAllText(settings));

        s.AddStray();
        Assert.False(service.Fix("sessions-in-wrong-config", s.Ctx()));
        Assert.Equal(L.F("A restore into {0} has not finished. Finish or undo it first.", "omair"), service.LastFixError);
    }

    [Fact, Trait("Windows", "1")]
    public void A_failed_copy_leaves_nothing_half_done_and_can_be_done_again()
    {
        using var s = new HealthScene();
        var original = s.AddStray();
        var locked = Path.Combine(Path.GetDirectoryName(original)!, "c-stray", "subagents", "agent-1.jsonl");
        var service = new HealthService();
        var targetDir = Path.Combine(s.H.ExtraConfig("omair"), "projects", Path.GetFileName(Path.GetDirectoryName(original)!));
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(service.Fix("sessions-in-wrong-config", s.Ctx()));
        Assert.False(File.Exists(Path.Combine(targetDir, "c-stray.jsonl")));   // the transcript comes last: none without its folder
        Assert.Empty(Directory.Exists(targetDir) ? Directory.GetFiles(targetDir, "*.cpm-partial", SearchOption.AllDirectories) : Array.Empty<string>());
        Assert.Equal(HealthStatus.Attention, Run(s, "sessions-in-wrong-config").Status);   // still to do

        Assert.True(service.Fix("sessions-in-wrong-config", s.Ctx()), service.LastFixError);
        Assert.True(File.Exists(Path.Combine(targetDir, "c-stray.jsonl")));
        Assert.True(File.Exists(Path.Combine(targetDir, "c-stray", "subagents", "agent-1.jsonl")));
    }

    [Fact, Trait("Windows", "1")]
    public void A_broken_old_launcher_is_said_without_a_fix_that_cannot_work()
    {
        using var s = new HealthScene();
        // An old script for omair whose app-data folder is gone: it opens nothing.
        s.H.AddVbsLauncher("ClaudeProfileShortcuts", "Launch-Claude-omair-old", Path.Combine(s.H.Roots.RoamingAppData, "Claude-omair-gone"), s.H.ExtraConfig("omair"));
        var r = Run(s, "launcher-broken");
        Assert.Equal(HealthStatus.Attention, r.Status);
        Assert.Null(r.FixId);
        Assert.Contains(L.T("Make the shortcuts again"), r.Detail);
    }

    [Fact]
    public void Keep_longer_changes_nothing_when_one_profile_is_open()
    {
        using var s = new HealthScene();
        s.AddNearSession();   // omair
        var philipLine = FakeHome.Line(new System.Text.Json.Nodes.JsonObject { ["type"] = "user", ["cwd"] = s.Project, ["sessionId"] = "p-near", ["entrypoint"] = "cli",
            ["timestamp"] = "2026-10-31T10:00:00Z", ["message"] = new System.Text.Json.Nodes.JsonObject { ["role"] = "user", ["content"] = "Hi" } });
        var t = s.H.AddTranscript(s.H.ExtraConfig("philip"), s.Project, "p-near", philipLine);
        File.SetLastWriteTimeUtc(t, HealthScene.Now.AddDays(-25));
        s.Platform.Processes.Add(new ProcInfo(9400, 1, @"C:\Program Files\WindowsApps\Claude\claude.exe", "claude.exe --user-data-dir=\"" + s.H.ExtraDesktopData("philip") + "\"", HealthScene.Now));
        var service = new HealthService();
        Assert.False(service.Fix("retention", s.Ctx()));
        Assert.False(File.Exists(Path.Combine(s.H.ExtraConfig("omair"), "settings.json")) &&
                     File.ReadAllText(Path.Combine(s.H.ExtraConfig("omair"), "settings.json")).Contains("cleanupPeriodDays", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ minor

    [Fact]
    public void A_check_that_throws_anything_is_said_and_the_others_still_run()
    {
        using var s = new HealthScene();
        var ctx = s.Ctx() with { Drives = new ThrowingDrives() };
        var all = new HealthService().RunAll(ctx);
        Assert.Equal(HealthService.Checks.Count, all.Count);
        Assert.Contains(all, c => c.Id == "low-disk" && c.Status is HealthStatus.Problem or HealthStatus.Info);
    }

    private sealed class ThrowingDrives : Cpm.Core.Archive.IDriveFacts
    {
        public Cpm.Core.Backup.DriveFact For(string folder) => throw new NotSupportedException("no drive here");
        public bool IsInSyncFolder(string folder) => false;
    }

    [Fact]
    public void A_profile_without_shortcuts_is_said_but_not_alarmed()
    {
        using var s = new HealthScene();   // ThisPc: omair and philip have only their old scripts
        var r = Run(s, "shortcut-missing");
        Assert.Equal(HealthStatus.Info, r.Status);   // the user may not want shortcuts: shown, with Fix, not "needs attention"
        Assert.NotNull(r.FixId);
    }

    [Fact]
    public void Masking_the_user_name_never_garbles_the_report()
    {
        var roots = new UserRoots(@"C:\Users\Claude", @"C:\Users\Claude\AppData\Roaming", @"C:\Users\Claude\AppData\Local", @"C:\Temp",
            @"C:\Users\Claude\Desktop", "", @"C:\Users\Claude\AppData\Local\Programs");
        var m = Report.Mask(@"Claude Desktop: Msix. app data: C:\Users\Claude\AppData\Roaming\Claude-omair", roots);
        Assert.StartsWith("Claude Desktop:", m, StringComparison.Ordinal);   // the app's own words stay
        Assert.Contains(@"%USERPROFILE%\AppData\Roaming\Claude-omair", m);

        var al = new UserRoots(@"D:\Home\Al", @"D:\Home\Al\AppData\Roaming", @"D:\Home\Al\AppData\Local", @"D:\Temp", @"D:\Home\Al\Desktop", "", "");
        var m2 = Report.Mask(@"made on Al's PC, logs in E:\Backups\Al\logs, Alpha stays", al);
        Assert.DoesNotContain("Al's", m2);
        Assert.DoesNotContain(@"\Al\", m2);
        Assert.Contains("Alpha", m2);   // whole words only
    }
}
