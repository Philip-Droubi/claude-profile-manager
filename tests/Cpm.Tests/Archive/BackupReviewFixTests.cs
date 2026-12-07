// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Text;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Xunit;

namespace Cpm.Tests.Archive;

/// <summary>Regression tests for the Task 19 review findings on the Core side.</summary>
public class BackupReviewFixTests : ArchiveTestBase
{
    private static readonly DateTime Now = new(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);

    private void PhilipHasAppData()
    {
        h.Write(Path.Combine(h.ExtraDesktopData("philip"), "claude-code-sessions", "a", "b", "local_p1.json"), "{\"sessionId\":\"local_p1\"}");
        h.Write(Path.Combine(h.ExtraDesktopData("philip"), "git-worktrees.json"), "{}");
    }

    [Fact]
    public void Leaving_out_one_profiles_app_data_keeps_the_others_and_says_so()
    {
        PhilipHasAppData();
        StartClaude("omair");
        var plan = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair", "philip") with { SkipDesktopFor = new[] { "omair" } });
        Assert.Empty(plan.Blockers);
        Assert.DoesNotContain(plan.Files, f => f.DesktopPart && f.ProfileId == "omair");
        Assert.Contains(plan.Files, f => f.DesktopPart && f.ProfileId == "philip");
        Assert.Contains(plan.Files, f => f.ProfileId == "omair" && f.Rel.EndsWith("c1.jsonl", StringComparison.Ordinal));
        var w = Assert.Single(plan.Warnings, x => x.Contains("omair", StringComparison.Ordinal));
        Assert.DoesNotContain("philip", w);

        // The old switch for every profile also says so now.
        var all = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair", "philip") with { SkipDesktopParts = true });
        Assert.Contains(all.Warnings, x => x.Contains("philip", StringComparison.Ordinal));
    }

    [Fact]
    public void Session_backup_takes_every_transcript_of_a_continued_session()
    {
        var folder = Path.Combine(h.ExtraDesktopData("omair"), "claude-code-sessions", Acct, Org);
        h.Write(Path.Combine(folder, "local_r2.json"),
            "{\"sessionId\":\"local_r2\",\"cliSessionId\":\"c3\",\"priorCliSessionIds\":[\"c2\"],\"cwd\":" + System.Text.Json.JsonSerializer.Serialize(projectDir)
            + ",\"title\":\"Continued\",\"lastActivityAt\":1763892000000}");
        h.AddTranscript(h.ExtraConfig("omair"), projectDir, "c2");
        h.AddTranscript(h.ExtraConfig("omair"), projectDir, "c3");
        var plan = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_r2" } });
        Assert.Contains(plan.Files, f => f.Rel.EndsWith("/c3.jsonl", StringComparison.Ordinal));
        Assert.Contains(plan.Files, f => f.Rel.EndsWith("/c2.jsonl", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.Files, f => f.Rel.EndsWith("/c1.jsonl", StringComparison.Ordinal));
    }

    [Fact]
    public void Session_backup_takes_only_the_chosen_cowork_session_and_its_notes()
    {
        var data = h.ExtraDesktopData("omair");
        var cowork = Path.Combine(data, "local-agent-mode-sessions", Acct, Org);
        h.Write(Path.Combine(cowork, "local_w1.json"), "{\"sessionId\":\"local_w1\",\"title\":\"Report\"}");
        h.Write(Path.Combine(cowork, "local_w1", "outputs", "a.txt"), "mine");
        h.Write(Path.Combine(cowork, "local_w2.json"), "{\"sessionId\":\"local_w2\",\"title\":\"Other\"}");
        h.Write(Path.Combine(cowork, "local_w2", "outputs", "b.txt"), "not mine");
        h.Write(Path.Combine(data, "side-session-notes", "local_r1", "n.md"), "notes of r1");
        h.Write(Path.Combine(data, "side-session-notes", "local_zz", "n.md"), "notes of another session");

        var w1 = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_w1" } });
        Assert.Contains(w1.Files, f => f.Rel.EndsWith("local_w1.json", StringComparison.Ordinal));
        Assert.Contains(w1.Files, f => f.Rel.EndsWith("local_w1/outputs/a.txt", StringComparison.Ordinal));
        Assert.DoesNotContain(w1.Files, f => f.Rel.Contains("local_w2", StringComparison.Ordinal));
        Assert.DoesNotContain(w1.Files, f => f.Rel.StartsWith("side-session-notes/", StringComparison.Ordinal));

        var r1 = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_r1" } });
        Assert.Contains(r1.Files, f => f.Rel == "side-session-notes/local_r1/n.md");
        Assert.DoesNotContain(r1.Files, f => f.Rel.Contains("local_zz", StringComparison.Ordinal));
        Assert.DoesNotContain(r1.Files, f => f.Rel.StartsWith("local-agent-mode-sessions/", StringComparison.Ordinal));
    }

    [Fact]
    public void Session_backup_does_not_mark_the_profile_backed_up_and_a_dropped_app_data_part_is_reported()
    {
        var one = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_r1" } });
        Assert.Null(reg.Find("omair")?.LastBackupUtc);
        Assert.False(one.DesktopDropped);

        var sink = new Sink();
        sink.On = p =>
        {
            if (p.Detail != null && p.Detail.Contains("claude-code-sessions") && platform.Processes.Count == 0) StartClaude("omair");
        };
        var dropped = Backup(Req(BackupPreset.SessionsAndSettings, "omair"), sink);
        Assert.True(dropped.DesktopDropped);
        Assert.NotNull(reg.Find("omair")?.LastBackupUtc);
    }

    [Fact]
    public void Network_folder_free_space_is_unknown_and_only_warns()
    {
        var fact = new DriveFacts().For(@"\\nas\Backups\Claude");
        Assert.True(fact.FreeBytes < 0);
        Assert.Equal(DriveType.Network, fact.Type);
        var unknown = new FakeDrives { Fact = new DriveFact(@"\\nas\Backups\", -1, DriveType.Network, "") };
        var (blockers, warnings) = DestinationCheck.Run(@"\\nas\Backups\Claude", 5L << 30, 1L << 20, unknown);
        Assert.Empty(blockers);
        Assert.Contains(warnings, w => w.Contains(@"\\nas\Backups", StringComparison.Ordinal));
    }

    private string Crafted(string name, string manifest)
    {
        var path = Path.Combine(dest, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("manifest.json").Open())
            s.Write(Encoding.UTF8.GetBytes(manifest));
        return path;
    }

    [Fact]
    public void Catalog_marks_odd_manifests_damaged_and_files_in_use_unreadable()
    {
        var good = Backup(Req(BackupPreset.SessionsAndSettings, "omair")).ArchivePath;
        var noVersion = Crafted("a.cpm", "{\"format\":\"cpm\",\"formatVersion\":null}");
        var noProfiles = Crafted("b.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"profiles\":null}");
        var nullProfile = Crafted("c.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"profiles\":[null]}");
        var copying = Crafted("d.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\"}");
        using var held = new FileStream(copying, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var list = BackupCatalog.List(dest, Array.Empty<string>());

        Assert.Equal(BackupCatalog.Ok, list.Single(e => e.Path == good).Status);
        foreach (var p in new[] { noVersion, noProfiles, nullProfile })
            Assert.Equal(BackupCatalog.Damaged, list.Single(e => e.Path == p).Status);
        Assert.Equal(BackupCatalog.Unreadable, list.Single(e => e.Path == copying).Status);
        Assert.Throws<DamagedArchiveException>(() => ArchiveReader.Open(noProfiles, null).Dispose());
    }

    [Fact]
    public void Checks_are_remembered_until_the_file_changes()
    {
        var a = Backup(Req(BackupPreset.SessionsAndSettings, "omair")).ArchivePath;
        var b = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { Password = "pw-1234" }).ArchivePath;
        var checks = new BackupChecks(Path.Combine(app.DataDir, "backup-checks.json"));
        checks.Record(a, ok: true, Now);
        checks.Record(b, ok: false, Now);

        var listed = new BackupChecks(Path.Combine(app.DataDir, "backup-checks.json")).Apply(BackupCatalog.List(dest, Array.Empty<string>()));
        Assert.Equal(BackupCatalog.Checked, listed.Single(e => e.Path == a).Status);
        Assert.Equal(BackupCatalog.Damaged, listed.Single(e => e.Path == b).Status);
        Assert.True(listed.Single(e => e.Path == b).Encrypted);

        File.AppendAllText(a, "x");
        var again = checks.Apply(BackupCatalog.List(dest, Array.Empty<string>()));
        Assert.NotEqual(BackupCatalog.Checked, again.Single(e => e.Path == a).Status);
    }

    [Fact]
    public void Half_written_backups_nobody_is_writing_are_removed_and_one_being_written_is_kept()
    {
        var stale = Path.Combine(dest, ".omair 2026-11-23 1000.abc123.cpm.partial");
        var recent = Path.Combine(dest, ".omair 2026-11-23 1130.def456.cpm.partial");
        var writing = Path.Combine(dest, ".omair 2026-11-23 1155.0a1b2c.cpm.partial");
        var other = Path.Combine(dest, "notes.partial");
        foreach (var f in new[] { stale, recent, writing, other }) File.WriteAllText(f, "half");
        File.SetLastWriteTimeUtc(stale, Now.AddHours(-3));
        File.SetLastWriteTimeUtc(recent, Now.AddMinutes(-5));   // left by a crash a moment ago
        File.SetLastWriteTimeUtc(other, Now.AddDays(-3));
        using (new FileStream(writing, FileMode.Open, FileAccess.ReadWrite, FileShare.None))   // as the writer holds it
        {
            Assert.Equal(2, BackupCatalog.RemoveStalePartials(dest, Now));
            Assert.True(File.Exists(writing));
        }
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(recent));
        Assert.True(File.Exists(other));
        Assert.Equal(0, BackupCatalog.RemoveStalePartials(Path.Combine(dest, "missing"), Now));
    }

    // ------------------------------------------------------------------ review round 2

    [Fact]
    public void App_data_counts_as_dropped_when_the_first_closed_check_fails_and_the_second_passes()
    {
        var req = Req(BackupPreset.SessionsAndSettings, "omair");
        var plan = Planner().Plan(req);
        var plain = plan.Files.Count(f => !f.DesktopPart);
        var reports = 0;
        var sink = new Sink();
        sink.On = _ =>
        {
            // After the last plain file: the next "is Claude closed?" query times out (Unknown), the one after answers Closed.
            if (++reports == plain) platform.TimeOuts.Enqueue(true);
        };
        var result = Writer().Write(req, plan, new Cpm.Core.Jobs.CancelFlag(), sink);
        Assert.True(result.DesktopDropped);
        Assert.Contains(result.Warnings, w => w.Contains("omair", StringComparison.Ordinal) && w.Contains("Could not check", StringComparison.Ordinal));
        using var r = ArchiveReader.Open(result.ArchivePath, null);
        Assert.DoesNotContain(r.Manifest.Files, f => f.Root == "desktopData");
        Assert.Equal("transcripts-only", r.Manifest.Consistency);
    }

    [Fact]
    public void Consistency_is_transcripts_only_when_an_open_profiles_app_data_is_left_out()
    {
        StartClaude("omair");
        var result = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { SkipDesktopFor = new[] { "omair" } });
        using var r = ArchiveReader.Open(result.ArchivePath, null);
        Assert.Equal("transcripts-only", r.Manifest.Consistency);
    }

    [Fact]
    public void A_newer_manifest_is_newer_not_damaged_and_more_missing_fields_are_damage()
    {
        var newer = Crafted("v2.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"2.0\",\"profiles\":[{\"name\":\"x\"}]}");
        var noRoots = Crafted("r.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"profiles\":[{\"id\":\"a\",\"displayName\":\"A\",\"roots\":null}]}");
        var noRel = Crafted("f.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"files\":[{\"path\":\"profiles/a/codeConfig/x\",\"root\":\"codeConfig\",\"rel\":null,\"sha256\":\"00\"}]}");
        var noFolder = Crafted("p.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"projects\":[{\"profile\":\"a\",\"cwd\":\"C:/x\",\"folder\":null}]}");
        var list = BackupCatalog.List(dest, Array.Empty<string>());
        Assert.Equal(BackupCatalog.Newer, list.Single(e => e.Path == newer).Status);
        foreach (var p in new[] { noRoots, noRel, noFolder })
            Assert.Equal(BackupCatalog.Damaged, list.Single(e => e.Path == p).Status);
    }

    [Fact]
    public void Read_failures_are_unreadable_and_content_errors_are_damage()
    {
        Assert.Equal(BackupCatalog.Unreadable, BackupCatalog.StatusOf(new IOException("The cloud file provider is not running.")));
        Assert.Equal(BackupCatalog.Unreadable, BackupCatalog.StatusOf(new UnauthorizedAccessException()));
        Assert.Equal(BackupCatalog.Damaged, BackupCatalog.StatusOf(new EndOfStreamException()));
        Assert.Equal(BackupCatalog.Damaged, BackupCatalog.StatusOf(new InvalidDataException()));
        Assert.Equal(BackupCatalog.Damaged, BackupCatalog.StatusOf(new DamagedArchiveException("x")));
        Assert.Equal(BackupCatalog.Damaged, BackupCatalog.StatusOf(new NullReferenceException()));
        Assert.Equal(BackupCatalog.Newer, BackupCatalog.StatusOf(new UnsupportedFormatException("x")));
        Assert.True(ArchiveReader.IsReadFailure(new IOException("network")));
        Assert.False(ArchiveReader.IsReadFailure(new EndOfStreamException()));
        Assert.False(ArchiveReader.IsReadFailure(new InvalidDataException()));
    }

    [Fact]
    public void Checks_stay_remembered_while_their_drive_is_away()
    {
        var a = Backup(Req(BackupPreset.SessionsAndSettings, "omair")).ArchivePath;
        var file = Path.Combine(app.DataDir, "backup-checks.json");
        new BackupChecks(file).Record(a, ok: true, Now);
        var away = dest + "-unplugged";
        Directory.Move(dest, away);
        var elsewhere = Path.Combine(h.Roots.Home, "Other");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "b.cpm"), "x");
        new BackupChecks(file).Record(Path.Combine(elsewhere, "b.cpm"), ok: false, Now);
        Directory.Move(away, dest);
        Assert.Equal(BackupCatalog.Checked, new BackupChecks(file).Apply(BackupCatalog.List(dest, Array.Empty<string>())).Single().Status);
    }

    [Fact]
    public void Device_paths_to_a_local_drive_are_local_and_unc_device_paths_are_network()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var local = new DriveFacts().For(@"\\?\" + system + "Backups");
        Assert.True(local.FreeBytes > 0);
        Assert.NotEqual(DriveType.Network, local.Type);
        var share = new DriveFacts().For(@"\\?\UNC\nas\Backups\Claude");
        Assert.True(share.FreeBytes < 0);
        Assert.Equal(DriveType.Network, share.Type);
    }

    // ------------------------------------------------------------------ review round 3

    [Fact]
    public void Session_backup_holds_only_the_chosen_session()
    {
        var data = h.ExtraDesktopData("omair");
        h.Write(Path.Combine(data, "claude_desktop_config.json"), "{\"mcpServers\":{}}");
        h.Write(Path.Combine(data, "claude-code-sessions", Acct, Org, "backlog", "tasks.json"), "[]");
        h.Write(Path.Combine(data, "claude-code-sessions", Acct, Org, "scheduled-tasks.json"), "[]");
        h.Write(Path.Combine(data, "side-session-notes", "local_r1", "n.md"), "notes");
        var plan = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_r1" } });
        var desktop = plan.Files.Where(f => f.Root == "desktopData").Select(f => f.Rel).ToList();
        Assert.Contains(desktop, r => r.EndsWith("local_r1.json", StringComparison.Ordinal));
        Assert.Contains("side-session-notes/local_r1/n.md", desktop);
        Assert.All(desktop, r => Assert.True(r.Contains("local_r1", StringComparison.Ordinal), r));
        Assert.DoesNotContain(plan.Files, f => f.Root == "codeGlobalState");   // every project's settings stay out
        Assert.Contains(plan.Files, f => f.Rel.EndsWith("c1.jsonl", StringComparison.Ordinal));
    }

    [Fact]
    public void A_session_that_is_gone_blocks_the_backup()
    {
        var plan = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "local_gone" } });
        Assert.Contains(plan.Blockers, b => b.Contains("not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_failures_wrapped_in_damage_errors_are_read_failures()
    {
        const int BadNetPath = unchecked((int)0x80070035);   // a Windows error: the network path was not found
        Assert.Equal(BackupCatalog.Unreadable, BackupCatalog.StatusOf(new DamagedArchiveException("x", new IOException("network", BadNetPath))));
        Assert.True(ArchiveReader.IsReadFailure(new InvalidDataException("Central Directory corrupt", new IOException("network", BadNetPath))));
        Assert.False(ArchiveReader.IsReadFailure(new InvalidDataException("Central Directory corrupt", new IOException("seek before the start"))));
        Assert.False(ArchiveReader.IsReadFailure(new InvalidDataException("bad", new EndOfStreamException())));
        Assert.Equal(BackupCatalog.Damaged, BackupCatalog.StatusOf(new DamagedArchiveException("x", new InvalidDataException())));
    }

    [Fact]
    public void A_checks_file_with_odd_values_reads_as_empty()
    {
        var a = Backup(Req(BackupPreset.SessionsAndSettings, "omair")).ArchivePath;
        var file = Path.Combine(app.DataDir, "backup-checks.json");
        File.WriteAllText(file, "{\"version\":1,\"checks\":[{\"path\":\"x\",\"size\":\"12\",\"mtimeUtc\":0,\"ok\":true,\"checkedUtc\":null}]}");
        var checks = new BackupChecks(file);
        Assert.Equal(BackupCatalog.Ok, checks.Apply(BackupCatalog.List(dest, Array.Empty<string>())).Single().Status);
        checks.Record(a, ok: true, Now);
        Assert.Equal(BackupCatalog.Checked, checks.Apply(BackupCatalog.List(dest, Array.Empty<string>())).Single().Status);
    }

    [Fact]
    public void A_manifest_without_backup_id_or_app_is_damaged()
    {
        var noId = Crafted("i.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"backupId\":null}");
        var noApp = Crafted("a2.cpm", "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"app\":null}");
        var list = BackupCatalog.List(dest, Array.Empty<string>());
        Assert.Equal(BackupCatalog.Damaged, list.Single(e => e.Path == noId).Status);
        Assert.Equal(BackupCatalog.Damaged, list.Single(e => e.Path == noApp).Status);
    }

    [Fact]
    public void Planning_stops_when_the_backup_is_cancelled()
    {
        var flag = new Cpm.Core.Jobs.CancelFlag();
        flag.Set();
        Assert.Throws<OperationCanceledException>(() => Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair"), flag));
    }

    [Fact]
    public void Only_folders_on_local_drives_are_swept()
    {
        Assert.False(BackupCatalog.IsLocalFolder(@"\\nas\Backups"));
        Assert.False(BackupCatalog.IsLocalFolder(@"\\?\UNC\nas\Backups"));
        Assert.True(BackupCatalog.IsLocalFolder(dest));
    }

    // ------------------------------------------------------------------ review round 4

    [Fact]
    public void A_drive_that_cannot_be_read_blocks_with_its_own_reason()
    {
        var gone = new FakeDrives { Fact = new DriveFact(@"E:\", 0, DriveType.Removable, "") };
        var (blockers, _) = DestinationCheck.Run(@"E:\Claude Backups", 1L << 20, 1L << 20, gone);
        var b = Assert.Single(blockers);
        Assert.Contains("cannot be read", b);
        Assert.DoesNotContain("not enough free space", b);
    }

    [Fact]
    public void Backups_stage_apart_from_restores_and_stale_staging_is_removed()
    {
        var seen = false;
        var sink = new Sink();
        sink.On = p =>
        {
            if (p.Detail == null || !p.Detail.StartsWith("claude-code-sessions", StringComparison.Ordinal)) return;
            seen = Directory.Exists(app.BackupStagingDir) && Directory.EnumerateDirectories(app.BackupStagingDir).Any()
                   && (!Directory.Exists(app.StagingDir) || !Directory.EnumerateDirectories(app.StagingDir).Any());
        };
        Backup(Req(BackupPreset.SessionsAndSettings, "omair"), sink);
        Assert.True(seen, "the desktop part was not staged under the backup staging folder");

        var stale = Path.Combine(app.BackupStagingDir, "old");
        var busy = Path.Combine(app.BackupStagingDir, "busy");
        h.Write(Path.Combine(stale, "omair", "a.json"), "{}");
        h.Write(Path.Combine(busy, "omair", "a.json"), "{}");
        h.Write(Path.Combine(busy, ArchiveWriter.StagingLockName), "");
        using (new FileStream(Path.Combine(busy, ArchiveWriter.StagingLockName), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(1, ArchiveWriter.RemoveStaleStaging(app));
        Assert.False(Directory.Exists(stale));
        Assert.True(Directory.Exists(busy));
    }

    // ------------------------------------------------------------------ review round 5

    [Fact]
    public void A_cowork_folder_holding_claude_data_blocks_and_sign_in_names_stay_out()
    {
        // Cowork pointed at the home folder: it holds .claude, .claude.json and the app data.
        h.Write(Path.Combine(h.MainDesktopData, "claude_desktop_config.json"), "{\"coworkUserFilesPath\":" + System.Text.Json.JsonSerializer.Serialize(h.Roots.Home) + "}");
        var home = Planner().Plan(Req(BackupPreset.Move, "main") with { IncludeCoworkFiles = true });
        Assert.Contains(home.Blockers, b => b.Contains("Cowork", StringComparison.Ordinal));

        // A Cowork folder of its own: documents go in, sign-in and identity files never.
        var cowork = Path.Combine(h.Roots.Home, "Cowork");
        h.Write(Path.Combine(h.MainDesktopData, "claude_desktop_config.json"), "{\"coworkUserFilesPath\":" + System.Text.Json.JsonSerializer.Serialize(cowork) + "}");
        h.Write(Path.Combine(cowork, "notes", "config.json"), "{\"theme\":\"dark\"}");
        h.Write(Path.Combine(cowork, "proj", ".claude", ".credentials.json"), "{}");
        h.Write(Path.Combine(cowork, "proj", ".claude.json"), "{}");
        h.Write(Path.Combine(cowork, "old", "ant-did"), "x");
        var plan = Planner().Plan(Req(BackupPreset.Move, "main") with { IncludeCoworkFiles = true });
        Assert.Empty(plan.Blockers);
        var rels = plan.Files.Where(f => f.Root == "coworkFiles").Select(f => f.Rel).ToList();
        Assert.Contains("notes/config.json", rels);
        Assert.DoesNotContain(rels, r => r.EndsWith(".credentials.json", StringComparison.Ordinal) || r.EndsWith(".claude.json", StringComparison.Ordinal)
                                         || r.EndsWith("ant-did", StringComparison.Ordinal));
    }

    [Fact]
    public void A_backup_folder_inside_the_cowork_folder_blocks()
    {
        var cowork = Path.Combine(h.Roots.Home, "Claude");
        h.Write(Path.Combine(cowork, "trip.md"), "plan");
        var plan = Planner().Plan(Req(BackupPreset.Move, "main") with { IncludeCoworkFiles = true, DestinationFolder = Path.Combine(cowork, "Backups") });
        Assert.Contains(plan.Blockers, b => b.Contains("Cowork", StringComparison.Ordinal));
    }

    [Fact]
    public void The_projects_map_is_read_while_claude_code_holds_the_file()
    {
        using var held = new FileStream(h.ExtraGlobalState("omair"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var result = Backup(Req(BackupPreset.SessionsAndSettings, "omair"));
        Assert.Contains(Entries(result.ArchivePath).Keys, e => e.EndsWith("/codeGlobalState/projects.json", StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_or_odd_hint_is_cut_and_cleaned()
    {
        using var ms = new MemoryStream();
        using (CpmCrypto.EncryptTo(ms, "pw", new string('a', 1000) + "\u202Eevil\u0007")) { }
        ms.Position = 0;
        var hint = CpmCrypto.ReadHint(ms)!;
        Assert.True(hint.Length <= 200, hint.Length.ToString());
        Assert.DoesNotContain(hint, c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
    }

    // ------------------------------------------------------------------ review round 6

    [Fact]
    public void The_projects_map_is_streamed_whatever_its_size()
    {
        // A tiny read buffer stands in for a file far bigger than the buffer: the map comes out whole, byte for byte.
        var big = new string('x', 300);
        var projects = "{\"C:/a\":{\"allowedTools\":[\"" + big + "\"],\"history\":[{\"display\":\"q\"}]},\"C:/b\":{}}";
        var json = "\uFEFF{\"oauthAccount\":{\"emailAddress\":\"a@b.c\"},\"userID\":\"u1\",\"projects\":" + projects + ",\"after\":1}";
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        using var input = new MemoryStream(bytes);
        using var output = new MemoryStream();
        ArchiveWriter.CopyProjectsMap(input, output, bufferSize: 16);
        Assert.Equal(projects, System.Text.Encoding.UTF8.GetString(output.ToArray()));

        using var none = new MemoryStream("{\"userID\":\"u1\"}"u8.ToArray());
        using var empty = new MemoryStream();
        ArchiveWriter.CopyProjectsMap(none, empty, bufferSize: 16);
        Assert.Equal("{}", System.Text.Encoding.UTF8.GetString(empty.ToArray()));
    }

    [Fact]
    public void A_cowork_folder_holding_any_profiles_data_or_the_apps_own_folder_blocks()
    {
        var cowork = Path.Combine(h.Roots.Home, "Data");
        h.Write(Path.Combine(h.ExtraDesktopData("omair"), "claude_desktop_config.json"), "{\"coworkUserFilesPath\":" + System.Text.Json.JsonSerializer.Serialize(cowork) + "}");
        h.Write(Path.Combine(cowork, "notes.md"), "n");
        var planner = new BackupPlanner(h.Roots, Run(), new Cpm.Core.Sessions.SessionIndex(h.Roots), drives)
        {
            OtherDataFolders = new[] { Path.Combine(cowork, ".claude-main") },   // a profile not being backed up
        };
        var plan = planner.Plan(Req(BackupPreset.Move, "omair") with { IncludeCoworkFiles = true });
        Assert.Contains(plan.Blockers, b => b.Contains("Cowork", StringComparison.Ordinal));
        var mine = new BackupPlanner(h.Roots, Run(), new Cpm.Core.Sessions.SessionIndex(h.Roots), drives) { OtherDataFolders = new[] { app.DataDir } };
        Assert.Empty(mine.Plan(Req(BackupPreset.Move, "omair") with { IncludeCoworkFiles = true }).Blockers);
    }

    [Fact]
    public void An_unknown_state_blocks_with_its_own_reason()
    {
        platform.ProcessesTimeOut = true;
        var plan = Plan(BackupPreset.SessionsAndSettings);
        var b = Assert.Single(plan.Blockers);
        Assert.Contains("Could not check", b);
    }

    [Fact]
    public void A_hint_keeps_joiners_and_never_splits_a_character()
    {
        using var ms = new MemoryStream();
        using (CpmCrypto.EncryptTo(ms, "pw", "a\u200Db\u200Cc" + new string('d', 195) + "\U0001F600tail")) { }
        ms.Position = 0;
        var hint = CpmCrypto.ReadHint(ms)!;
        Assert.StartsWith("a\u200Db\u200Cc", hint, StringComparison.Ordinal);
        Assert.True(hint.Length <= 200);
        Assert.False(char.IsHighSurrogate(hint[^1]));
    }
}
