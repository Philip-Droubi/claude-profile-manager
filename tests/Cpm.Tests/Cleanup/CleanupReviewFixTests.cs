// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Cleanup;

/// <summary>Task 21's review round: what the reviewers confirmed in the cleanup catalog and engine.</summary>
public class CleanupReviewFixTests
{
    private static readonly IReadOnlyDictionary<string, int> NoDays = new Dictionary<string, int>();

    private sealed class ActionSink(Action<JobProgress> on) : IProgressSink
    {
        public void Report(JobProgress p) => on(p);
    }

    private static ItemMeasure For(IReadOnlyList<ItemMeasure> all, string id, string? profile = null) =>
        all.Single(m => m.Item.Id == id && m.ProfileId == profile);

    // ------------------------------------------------------------------ important

    [Fact]
    public void Old_auto_backups_keep_what_a_restore_still_needs()
    {
        using var scene = new CleanupScene();
        var auto = scene.S.Paths.AutomaticBackupsDir;
        string Folder(string name)
        {
            scene.H.Write(Path.Combine(auto, name, "x.txt"), "x");
            return Path.Combine(auto, name);
        }
        var unfinished = Folder("20261102-093000-philip");   // a Replace that stopped halfway ("Later" at start)
        var recent = Folder("20261103-093000-work");         // finished 2 days ago: its undo needs it
        var expired = Folder("20261104-093000-old");         // finished 10 days ago: nothing needs it
        void Journal(string id, string to, DateTime? finished)
        {
            var j = new RestoreJournalData { Id = id, ProfileId = id, Target = RestoreTarget.Replace, Step = finished == null ? 5 : 9,
                StagingDir = Path.Combine(scene.S.Paths.StagingDir, id), CreatedUtc = CleanupScene.Now.AddDays(-20), FinishedUtc = finished };
            j.Moves.Add(new JournalMove { From = "x", To = to, Kind = "autobackup", Done = true });
            RestoreJournal.Save(scene.S.Paths.JournalDir, j);
        }
        Journal("j-unfinished", unfinished, null);
        Journal("j-recent", recent, CleanupScene.Now.AddDays(-2));
        Journal("j-expired", expired, CleanupScene.Now.AddDays(-10));

        var d = scene.Discover();
        var engine = scene.Engine(d);
        var found = engine.FindAll(CleanupCatalog.Get("old-auto-backups"), d);
        Assert.DoesNotContain(unfinished, found, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(recent, found, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(expired, found, StringComparer.OrdinalIgnoreCase);
        // A shorter age than the 7 days an undo is kept never applies.
        var day = engine.FindAll(CleanupCatalog.Get("old-auto-backups"), d, new Dictionary<string, int> { ["old-auto-backups"] = 1 });
        Assert.DoesNotContain(day, p => p.EndsWith("20261124-093000-omair", StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Windows", "1")]
    public void A_claude_folder_that_holds_more_than_logs_is_not_a_leftover()
    {
        using var scene = new CleanupScene();
        // An Explorer copy of the main profile: discovery reads it as a profile "Data - Copy" that is gone.
        var copy = Path.Combine(scene.H.Roots.LocalAppData, "Claude-Data - Copy");
        scene.H.Write(Path.Combine(copy, "claude_pzs8sxrjxfjjc", "Local State"), "{}");
        scene.H.Write(Path.Combine(copy, "claude_pzs8sxrjxfjjc", "claude-code-sessions", "a", "b", "local_1.json"), "{}");
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("leftovers"), d);
        Assert.DoesNotContain(copy, found, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(found, p => p.EndsWith("Claude-Work", StringComparison.OrdinalIgnoreCase));   // logs only: still offered
    }

    [Fact]
    public void Nothing_running_also_waits_for_a_claude_code_session_seen_only_by_its_session_file()
    {
        using var scene = new CleanupScene(liveSession: true);   // sessions\777.json of a live pid; no claude.exe (npm's node.exe)
        var d = scene.Discover();
        var all = scene.Engine(d).Measure(new[] { CleanupCatalog.Get("temp-claude") }, d, NoDays, new CancelFlag());
        Assert.Equal(L.T("Close every Claude window and Claude Code session first"), For(all, "temp-claude").GatedReason);
    }

    [Fact]
    public void Another_programs_crash_handler_is_not_claude()
    {
        using var scene = new CleanupScene();
        scene.Platform.Processes.Add(new ProcInfo(9300, 1, @"C:\Program Files\Google\Chrome\Application\crashpad_handler.exe",
            "crashpad_handler.exe --database=C:\\Users\\x\\AppData\\Local\\Google\\Chrome\\Crashpad", CleanupScene.Now));
        var d = scene.Discover();
        var all = scene.Engine(d).Measure(new[] { CleanupCatalog.Get("temp-claude") }, d, NoDays, new CancelFlag());
        Assert.Null(For(all, "temp-claude").GatedReason);
    }

    [Fact, Trait("Windows", "1")]
    public void Old_session_files_the_backup_could_not_read_stay_with_their_session()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        var locked = Path.Combine(scene.OldFolder, "subagents", "agent-1.jsonl");
        OpCounter r;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = engine.Clean(new[] { For(all, "old-sessions", "omair") }, null, new CancelFlag(), new ArchiveTestBase.Sink());
        foreach (var path in scene.OldSessionPaths) Assert.True(File.Exists(path) || Directory.Exists(path), path);
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public void Old_sessions_stay_when_claude_starts_during_their_backup()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        var started = false;
        var sink = new ActionSink(_ =>
        {
            if (started) return;
            started = true;
            scene.Start(scene.H.ExtraDesktopData("omair"));   // opened while the backup is written
        });
        var r = engine.Clean(new[] { For(all, "old-sessions", "omair") }, null, new CancelFlag(), sink);
        Assert.True(started);
        foreach (var path in scene.OldSessionPaths) Assert.True(File.Exists(path) || Directory.Exists(path), path);
        Assert.Contains(r.Errors, e => e.Contains(L.F("Close Claude ({0}) first", "omair"), StringComparison.Ordinal));
    }

    [Fact]
    public void A_session_continued_in_a_terminal_is_not_old()
    {
        using var scene = new CleanupScene();
        File.SetLastWriteTimeUtc(scene.OldTranscript, CleanupScene.Now.AddDays(-1));   // its record is 120 days old
        var d = scene.Discover();
        Assert.Empty(scene.Engine(d).FindAll(CleanupCatalog.Get("old-sessions"), d));
    }

    // ------------------------------------------------------------------ minor

    [Fact]
    public void A_temp_folder_with_a_recent_file_inside_is_not_old()
    {
        using var scene = new CleanupScene();
        var dir = Path.Combine(scene.H.Roots.Temp, "claude", "old-run");
        Directory.CreateDirectory(Path.Combine(dir, "deep"));
        CleanupScene.Old(dir, 5);
        File.WriteAllText(Path.Combine(dir, "deep", "now.txt"), "written today");   // the folder's own date stays 5 days old
        Directory.SetLastWriteTimeUtc(dir, CleanupScene.Now.AddDays(-5));
        var d = scene.Discover();
        Assert.Empty(scene.Engine(d).FindAll(CleanupCatalog.Get("temp-claude"), d));
    }

    [Fact]
    public void Claudes_own_package_folders_are_not_other_programs()
    {
        using var scene = new CleanupScene();
        scene.H.Write(Path.Combine(scene.H.LocalCache("Local"), "Microsoft", "Crypto", "key"), "k");
        scene.H.Write(Path.Combine(scene.H.LocalCache("Roaming"), ".user-data-ids"), "m");
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("package-other-apps"), d).Select(Path.GetFileName).ToList();
        Assert.Equal(new[] { "Electron", "Python" }, found.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void Old_sessions_on_another_drive_are_not_backed_up_or_split()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var omairCfg = scene.H.ExtraConfig("omair");
        var engine = scene.Engine(d, volumeOf: p => p.StartsWith(omairCfg, StringComparison.OrdinalIgnoreCase) ? "Z:" : "C:");
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        var r = engine.Clean(new[] { For(all, "old-sessions", "omair") }, null, new CancelFlag(), new ArchiveTestBase.Sink());
        foreach (var path in scene.OldSessionPaths) Assert.True(File.Exists(path) || Directory.Exists(path), path);
        Assert.False(Directory.Exists(scene.BackupDir) && Directory.GetFiles(scene.BackupDir, "*.cpm").Length > 0);
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public void A_stopped_clean_keeps_its_history_line_and_what_it_did()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var items = new[] { CleanupCatalog.Get("desktop-caches"), CleanupCatalog.Get("temp-claude") };
        var all = engine.Measure(items, d, NoDays, new CancelFlag());
        var flag = new CancelFlag();
        var reports = 0;
        var r = engine.Clean(all, null, flag, new ActionSink(_ => { if (++reports == 2) flag.Set(); }));   // stopped after the first profile
        Assert.True(r.Ok > 0);
        Assert.Contains(L.T("The clean was stopped."), r.Errors);
        Assert.Contains(File.ReadAllLines(scene.S.Paths.ActivityLogFile), l => l.Contains("  clean  ", StringComparison.Ordinal) && l.Contains("desktop-caches", StringComparison.Ordinal));
    }

    [Fact]
    public void Code_temp_waits_for_the_claude_code_sessions_of_its_folder()
    {
        using var scene = new CleanupScene(liveSession: true);   // the main Claude Code folder has a live session
        var d = scene.Discover();
        var all = scene.Engine(d).Measure(new[] { CleanupCatalog.Get("code-temp") }, d, NoDays, new CancelFlag());
        Assert.Equal(L.F("Close the Claude Code sessions of {0} first", "Main"), For(all, "code-temp", "main").GatedReason);
        Assert.Null(For(all, "code-temp", "omair").GatedReason);
    }

    [Fact]
    public void A_vbs_a_shortcut_still_starts_is_not_offered_even_with_our_shortcut()
    {
        using var scene = new CleanupScene();
        scene.Platform.CreateShortcut(new ShortcutSpec(Path.Combine(scene.H.Roots.StartMenuPrograms, "Claude Profiles", "Claude philip.lnk"),
            @"C:\Apps\ClaudeProfileManager.exe", "--launch philip", "", "Open Claude as philip", @"C:\Apps"));   // ours, beside the old one
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("replaced-launchers"), d);
        Assert.DoesNotContain(scene.PhilipVbs, found, StringComparer.OrdinalIgnoreCase);
    }
}
