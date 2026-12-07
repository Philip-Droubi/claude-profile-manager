// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json.Nodes;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Xunit;

namespace Cpm.Tests.Restore;

/// <summary>Task 18 part 3: index-file merges, keep both, and undo of a finished restore.</summary>
public class RestoreUndoAndMergeTests : RestoreTestBase
{

    private JobResult Add(string archive, string target = "omair", ConflictPolicy conflicts = ConflictPolicy.KeepBoth, RetentionFix retention = RetentionFix.None) =>
        Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, target, null), conflicts: conflicts, retention: retention), new CancelFlag(), new Sink());

    private JobResult Restore(string archive, RestoreChoice choice) => Engine().Apply(Request(archive, "omair", choice), new CancelFlag(), new Sink());

    [Fact]
    public void Claude_json_projects_merged_identity_keys_untouched()
    {
        AddProjectKey(projectDir.Replace('\\', '/'), new JsonObject { ["hasTrustDialogAccepted"] = true });
        AddProjectKey("C:/React/raf-project", new JsonObject { ["hasTrustDialogAccepted"] = false, ["fromBackup"] = 1 });
        var archive = BackupOf("omair");
        var before = Obj(h.MainGlobalState);

        Assert.Equal(JobOutcome.Done, Add(archive, "main").Outcome);
        var after = Obj(h.MainGlobalState);
        var projects = after["projects"]!.AsObject();
        Assert.True(projects.ContainsKey(projectDir.Replace('\\', '/')));
        Assert.True(JsonNode.DeepEquals(before["projects"]!["C:/React/raf-project"], projects["C:/React/raf-project"]));   // this PC wins
        foreach (var key in new[] { "oauthAccount", "userID", "machineID", "primaryApiKey" })
            Assert.True(JsonNode.DeepEquals(before[key], after[key]), key);
    }

    [Fact]
    public void Add_into_profile_with_existing_index_files_merges_them()
    {
        var idx = Path.Combine(Records, "archived-sessions.idx");
        var tasks = Path.Combine(Records, "scheduled-tasks.json");
        var backlog = Path.Combine(Records, "backlog", "tasks.json");
        var worktrees = Path.Combine(OmairData, "git-worktrees.json");
        h.Write(idx, "{\"v\":1,\"archived\":[\"local_a\",\"local_b\"]}");
        h.Write(tasks, "{\"scheduledTasks\":[{\"id\":\"t1\",\"name\":\"backup\"},{\"id\":\"t2\"}],\"recordedSkips\":{\"x\":1}}");
        h.Write(backlog, "{\"version\":1,\"items\":[{\"id\":\"b1\",\"title\":\"backup\"},{\"id\":\"b2\"}]}");
        h.Write(worktrees, "{\"schemaVersion\":1,\"worktrees\":{\"w1\":{\"name\":\"w1\",\"branch\":\"backup\"},\"w2\":{\"name\":\"w2\"}},\"originUrls\":{\"C:\\\\a\":{\"url\":\"u\"}}}");
        var archive = BackupOf("omair");
        // This PC moved on: an entry changed, one is gone, one is new.
        h.Write(idx, "{\"v\":1,\"archived\":[\"local_a\",\"local_c\"]}");
        h.Write(tasks, "{\"scheduledTasks\":[{\"id\":\"t1\",\"name\":\"here\"},{\"id\":\"t3\"}],\"recordedSkips\":{\"y\":2}}");
        h.Write(backlog, "{\"version\":1,\"items\":[{\"id\":\"b1\",\"title\":\"here\"},{\"id\":\"b3\"}]}");
        h.Write(worktrees, "{\"schemaVersion\":1,\"worktrees\":{\"w1\":{\"name\":\"w1\",\"branch\":\"here\"},\"w3\":{\"name\":\"w3\"}}}");

        Assert.Equal(JobOutcome.Done, Add(archive).Outcome);
        Assert.Equal(new[] { "local_a", "local_c", "local_b" }, Obj(idx)["archived"]!.AsArray().Select(x => x!.GetValue<string>()));
        var t = Obj(tasks);
        Assert.Equal(new[] { "t1", "t3", "t2" }, t["scheduledTasks"]!.AsArray().Select(x => x!["id"]!.GetValue<string>()));
        Assert.Equal("here", t["scheduledTasks"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(2, t["recordedSkips"]!["y"]!.GetValue<int>());
        var b = Obj(backlog)["items"]!.AsArray();
        Assert.Equal(new[] { "b1", "b3", "b2" }, b.Select(x => x!["id"]!.GetValue<string>()));
        Assert.Equal("here", b[0]!["title"]!.GetValue<string>());
        var w = Obj(worktrees);
        Assert.Equal(new[] { "w1", "w3", "w2" }, w["worktrees"]!.AsObject().Select(kv => kv.Key));
        Assert.Equal("here", w["worktrees"]!["w1"]!["branch"]!.GetValue<string>());
        Assert.Equal("u", w["originUrls"]!["C:\\a"]!["url"]!.GetValue<string>());
    }

    [Fact]
    public void Memory_conflict_goes_beside_as_a_dated_copy()
    {
        var archive = BackupOf("omair");
        var memory = Path.Combine(ProjectFolder, "memory", "MEMORY.md");
        File.WriteAllText(memory, "# other notes from this PC");
        Assert.Equal(JobOutcome.Done, Add(archive).Outcome);
        Assert.Equal("# other notes from this PC", File.ReadAllText(memory));
        Assert.Equal("# memory", File.ReadAllText(Path.Combine(ProjectFolder, "memory", "MEMORY.restored-2026-11-21.md")));
    }

    [Fact]
    public void Keep_both_rewrites_session_id_consistently()
    {
        var archive = BackupOf("omair");
        var mine = "{\"type\":\"user\",\"sessionId\":\"c1\",\"n\":\"this PC only\"}\n";
        File.WriteAllText(Path.Combine(ProjectFolder, "c1.jsonl"), mine);
        Assert.Equal(JobOutcome.Done, Add(archive).Outcome);

        Assert.Equal(mine, File.ReadAllText(Path.Combine(ProjectFolder, "c1.jsonl")));
        var copy = Directory.GetFiles(ProjectFolder, "*.jsonl").Single(f => Path.GetFileName(f) != "c1.jsonl");
        var newId = Path.GetFileNameWithoutExtension(copy);
        Assert.True(Guid.TryParse(newId, out _));
        var text = File.ReadAllText(copy);
        Assert.Contains("\"sessionId\":\"" + newId + "\"", text);
        Assert.DoesNotContain("\"sessionId\":\"c1\"", text);
        Assert.Contains("Hello", text);
        Assert.True(File.Exists(Path.Combine(ProjectFolder, newId, "subagents", "agent-0123456789abcdef0.jsonl")));
        Assert.True(File.Exists(Path.Combine(ProjectFolder, "c1", "subagents", "agent-0123456789abcdef0.jsonl")));

        // The restored record points at the copy; this PC's record still points at c1.
        var records = Directory.GetFiles(Records, "local_*.json").Select(f => (Name: Path.GetFileNameWithoutExtension(f), Doc: Obj(f))).ToList();
        Assert.Equal(2, records.Count);
        Assert.Equal("c1", records.Single(r => r.Name == "local_r1").Doc["cliSessionId"]!.GetValue<string>());
        var restored = records.Single(r => r.Name != "local_r1");
        Assert.Equal(newId, restored.Doc["cliSessionId"]!.GetValue<string>());
        Assert.Equal(restored.Name, restored.Doc["sessionId"]!.GetValue<string>());
    }

    [Fact]
    public void Keep_both_gives_the_record_a_new_local_id_and_never_overwrites_this_pcs_record()
    {
        h.Write(Path.Combine(OmairData, "side-session-notes", "local_r1", "notes.md"), "notes from the backup");
        h.Write(Path.Combine(Records, "archived-sessions.idx"), "{\"v\":1,\"archived\":[\"local_r1\"]}");
        var archive = BackupOf("omair");
        var record = Path.Combine(Records, "local_r1.json");
        var mine = Obj(record);
        mine["title"] = "Renamed on this PC";
        File.WriteAllText(record, mine.ToJsonString());
        var mineText = File.ReadAllText(record);
        File.WriteAllText(Path.Combine(OmairData, "side-session-notes", "local_r1", "notes.md"), "notes from this PC");

        Assert.Equal(JobOutcome.Done, Add(archive).Outcome);
        Assert.Equal(mineText, File.ReadAllText(record));
        var restored = Directory.GetFiles(Records, "local_*.json").Single(f => f != record);
        var id = Path.GetFileNameWithoutExtension(restored);
        var doc = Obj(restored);
        Assert.Equal(id, doc["sessionId"]!.GetValue<string>());
        Assert.Equal("Shop checkout", doc["title"]!.GetValue<string>());
        Assert.Equal("c1", doc["cliSessionId"]!.GetValue<string>());   // its transcript did not differ
        Assert.Equal("notes from the backup", File.ReadAllText(Path.Combine(OmairData, "side-session-notes", id, "notes.md")));
        Assert.Equal("notes from this PC", File.ReadAllText(Path.Combine(OmairData, "side-session-notes", "local_r1", "notes.md")));
        var archived = Obj(Path.Combine(Records, "archived-sessions.idx"))["archived"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        Assert.Contains("local_r1", archived);
        Assert.Contains(id, archived);   // archived in the backup, so its copy is archived too
    }

    [Fact]
    public void Add_keeps_before_copies_and_undo_completed_restores_them()
    {
        var archive = BackupOf("omair");
        File.WriteAllText(Path.Combine(ProjectFolder, "c1.jsonl"), "{\"type\":\"user\",\"n\":\"this PC only\"}\n");
        File.Delete(Path.Combine(OmairConfig, "history.jsonl"));
        Snapshot(out var dataBefore, out var configBefore);
        Assert.Equal(JobOutcome.Done, Add(archive, conflicts: ConflictPolicy.UseBackup).Outcome);
        Assert.True(File.Exists(Path.Combine(OmairConfig, "history.jsonl")));
        Assert.Contains("Hello", File.ReadAllText(Path.Combine(ProjectFolder, "c1.jsonl")));

        var f = RestoreEngine.ListUndoable(app.JournalDir, Now).Single();
        Assert.Equal(Path.GetFileName(archive), f.ArchiveName);
        Assert.Equal("omair", f.SourceLabel);
        Assert.Equal("omair", f.ProfileId);
        Assert.Equal(RestoreTarget.AddTo, f.Target);
        Assert.Empty(f.ChangedSince);
        Engine().UndoCompleted(f, new CancelFlag());
        Snapshot(out var dataAfter, out var configAfter);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(configBefore, configAfter);
        Assert.Empty(RestoreEngine.ListUndoable(app.JournalDir, Now));
        Assert.Single(new Quarantine(app, Guard()).List());   // the added files, kept 7 days
    }

    [Fact]
    public void Deleted_restored_file_leaves_no_empty_add_to_undo()
    {
        var file = Path.Combine(OmairConfig, "restored.jsonl");
        var journal = new RestoreJournalData { Id = "test", ProfileId = "omair", Target = RestoreTarget.AddTo, FinishedUtc = Now };
        File.WriteAllText(file, "session");
        journal.Moves.Add(new JournalMove { Kind = "in", To = file, Done = true, Size = 7, MtimeUtc = File.GetLastWriteTimeUtc(file) });
        RestoreJournal.Save(app.JournalDir, journal);
        Assert.Equal(1, Assert.Single(RestoreEngine.ListUndoable(app.JournalDir, Now)).RemainingFiles);
        File.Delete(file);
        Assert.Empty(RestoreEngine.ListUndoable(app.JournalDir, Now));
        journal.Moves.Add(new JournalMove { Kind = "before", To = Path.Combine(OmairConfig, "history.jsonl"), Done = true });
        RestoreJournal.Save(app.JournalDir, journal);
        var remaining = Assert.Single(RestoreEngine.ListUndoable(app.JournalDir, Now));
        Assert.Equal(1, remaining.PutBack);
        Assert.Equal(0, remaining.RemainingFiles);
        Assert.Empty(remaining.ChangedSince);
    }

    [Fact]
    public void Undo_after_finished_replace_is_byte_identical()
    {
        var archive = BackupOf("omair");
        h.Write(Path.Combine(OmairConfig, "after-backup.txt"), "made later");
        Snapshot(out var dataBefore, out var configBefore);
        Assert.Equal(JobOutcome.Done, Restore(archive, new RestoreChoice(RestoreTarget.Replace, "omair", null)).Outcome);
        Engine().UndoCompleted(RestoreEngine.ListUndoable(app.JournalDir, Now).Single(), new CancelFlag());
        Snapshot(out var dataAfter, out var configAfter);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(configBefore, configAfter);
        Assert.False(Directory.Exists(app.AutomaticBackupsDir) && Directory.EnumerateFileSystemEntries(app.AutomaticBackupsDir).Any());
        Assert.Equal(2, new Quarantine(app, Guard()).List().Count);   // the restored folders, kept 7 days
    }

    [Fact]
    public void Undo_after_finished_new_profile_quarantines_it()
    {
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Restore(archive, new RestoreChoice(RestoreTarget.NewProfile, "omair-new", "Omair new")).Outcome);
        Engine().UndoCompleted(RestoreEngine.ListUndoable(app.JournalDir, Now).Single(), new CancelFlag());
        Assert.False(Directory.Exists(h.ExtraDesktopData("omair-new")));
        Assert.False(Directory.Exists(h.ExtraConfig("omair-new")));
        Assert.Null(reg.Find("omair-new"));
        Assert.DoesNotContain(new ProfileDiscovery(h.Roots, platform, reg).Discover().Profiles, p => p.Id == "omair-new");
        Assert.Equal(2, new Quarantine(app, Guard()).List().Count);
    }

    [Fact]
    public void Undo_completed_keeps_what_claude_added_to_merged_files_since()
    {
        AddProjectKey(projectDir.Replace('\\', '/'), new JsonObject { ["hasTrustDialogAccepted"] = true });
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Add(archive, "main").Outcome);
        // Claude runs afterwards and writes its own changes.
        var main = Obj(h.MainGlobalState);
        Assert.True(main["projects"]!.AsObject().ContainsKey(projectDir.Replace('\\', '/')));
        main["projects"]!["C:/Later/project"] = new JsonObject { ["hasTrustDialogAccepted"] = true };
        main["numStartups"] = 7;
        File.WriteAllText(h.MainGlobalState, main.ToJsonString());

        Engine().UndoCompleted(RestoreEngine.ListUndoable(app.JournalDir, Now).Single(), new CancelFlag());
        var after = Obj(h.MainGlobalState);
        Assert.False(after["projects"]!.AsObject().ContainsKey(projectDir.Replace('\\', '/')));   // what the restore added is gone
        Assert.True(after["projects"]!.AsObject().ContainsKey("C:/Later/project"));                // what Claude added stays
        Assert.True(after["projects"]!.AsObject().ContainsKey("C:/React/raf-project"));
        Assert.Equal(7, after["numStartups"]!.GetValue<int>());
        Assert.NotNull(after["oauthAccount"]);
    }

    [Fact]
    public void Changed_since_lists_restored_files_edited_after_the_restore()
    {
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Restore(archive, new RestoreChoice(RestoreTarget.NewProfile, "omair-ch", "Ch")).Outcome);
        var transcript = Path.Combine(h.ExtraConfig("omair-ch"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl");
        File.AppendAllText(transcript, "{\"type\":\"user\",\"n\":\"later\"}\n");
        var f = RestoreEngine.ListUndoable(app.JournalDir, Now).Single();
        Assert.Equal(new[] { transcript }, f.ChangedSince);
    }

    [Fact]
    public void Finished_restores_can_be_undone_for_seven_days_then_are_purged()
    {
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Restore(archive, new RestoreChoice(RestoreTarget.Replace, "omair", null)).Outcome);
        Assert.Single(RestoreEngine.ListUndoable(app.JournalDir, Now.AddDays(6)));
        Assert.Empty(RestoreEngine.ListUndoable(app.JournalDir, Now.AddDays(8)));

        Assert.Equal(0, EngineAt(Now.AddDays(6)).PurgeExpired());
        Assert.NotEmpty(Directory.GetFiles(app.JournalDir, "*.json"));
        Assert.True(EngineAt(Now.AddDays(8)).PurgeExpired() >= 2);   // the journal and the automatic backup
        Assert.Empty(Directory.GetFiles(app.JournalDir, "*.json"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(app.AutomaticBackupsDir));
    }

    [Fact]
    public void Undo_completed_puts_retention_back_when_unchanged()
    {
        var settings = Path.Combine(OmairConfig, "settings.json");
        h.Write(settings, "{\"cleanupPeriodDays\":30,\"model\":\"opus\"}");
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Add(archive, retention: RetentionFix.KeepLonger).Outcome);
        Assert.True(Obj(settings)["cleanupPeriodDays"]!.GetValue<int>() > 30);

        Engine().UndoCompleted(RestoreEngine.ListUndoable(app.JournalDir, Now).Single(), new CancelFlag());
        var after = Obj(settings);
        Assert.Equal(30, after["cleanupPeriodDays"]!.GetValue<int>());
        Assert.Equal("opus", after["model"]!.GetValue<string>());
    }

    [Fact]
    public void Undo_completed_is_refused_while_the_profile_runs()
    {
        var archive = BackupOf("omair");
        Assert.Equal(JobOutcome.Done, Add(archive, conflicts: ConflictPolicy.UseBackup).Outcome);
        StartClaude("omair");
        Assert.Throws<InvalidOperationException>(() => Engine().UndoCompleted(RestoreEngine.ListUndoable(app.JournalDir, Now).Single(), new CancelFlag()));
        Assert.Single(RestoreEngine.ListUndoable(app.JournalDir, Now));
    }

    [Fact]
    public void Keep_longer_from_first_run_is_applied_once_the_profile_is_closed()
    {
        var settings = new AppSettings(app.SettingsFile);
        settings.Write("keepLonger.omair", "1");
        StartClaude("omair");
        Assert.Empty(PendingKeepLonger.Apply(settings, new[] { P("omair") }, _ => 100, Run(), Guard()));
        Assert.Equal("1", settings.Read("keepLonger.omair"));

        platform.Processes.Clear();
        Assert.Equal(new[] { "omair" }, PendingKeepLonger.Apply(settings, new[] { P("omair") }, _ => 100, Run(), Guard()));
        Assert.Equal(130, RetentionSettings.Read(OmairConfig).CleanupPeriodDays);
        Assert.Equal("done", settings.Read("keepLonger.omair"));
        Assert.Empty(PendingKeepLonger.Apply(settings, new[] { P("omair") }, _ => 100, Run(), Guard()));   // only once
    }
}
