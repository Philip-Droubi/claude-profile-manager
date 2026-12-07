// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cpm.App;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Remap;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Tests.Archive;
using Xunit;

namespace Cpm.Tests.Restore;

/// <summary>Backs up omair from ThisPc, then restores it in the ways the wizard offers.</summary>
public abstract class RestoreTestBase : ArchiveTestBase
{
    protected static readonly DateTime Now = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

    protected RestoreTestBase() => L.Init("en", AppLanguages.Open);

    protected PathGuard Guard() =>
        PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"));

    protected RestoreEngine Engine() =>
        new(h.Roots, app, platform, Guard(), reg, Run(), new Quarantine(app, Guard())) { Clock = () => Now };

    protected string BackupOf(string id, BackupPreset preset = BackupPreset.Move, string? password = null) =>
        Backup(Req(preset, id) with { Password = password }).ArchivePath;

    protected PathMap Identity()
    {
        var m = new PathMap();
        m.Add(h.Roots.Home, h.Roots.Home);
        return m;
    }

    protected RestoreRequest Request(string archive, string fromId, RestoreChoice choice, PathMap? map = null, string? password = null,
        RetentionFix retention = RetentionFix.None, ConflictPolicy conflicts = ConflictPolicy.KeepBoth, IReadOnlySet<string>? allowed = null) =>
        new(archive, password, new Dictionary<string, RestoreChoice> { [fromId] = choice }, map ?? Identity(),
            allowed ?? new HashSet<string>(), retention, conflicts);

    protected static Dictionary<string, string> Tree(string root) =>
        !Directory.Exists(root) ? new Dictionary<string, string>()
            : Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                .ToDictionary(f => Path.GetRelativePath(root, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    /// <summary>Makes the archive "foreign" by forgetting that this install wrote it.</summary>
    protected void Forget() => File.Delete(Path.Combine(app.DataDir, "backups-written.json"));

    protected void Snapshot(out Dictionary<string, string> data, out Dictionary<string, string> config, string id = "omair")
    {
        data = Tree(h.ExtraDesktopData(id));
        config = Tree(h.ExtraConfig(id));
    }

    protected string OmairConfig => h.ExtraConfig("omair");
    protected string OmairData => h.ExtraDesktopData("omair");
    protected string Records => Path.Combine(OmairData, "claude-code-sessions", Acct, Org);
    protected string ProjectFolder => Path.Combine(OmairConfig, "projects", ProjectFolderName.Encode(projectDir));

    protected static JsonObject Obj(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    protected RestoreEngine EngineAt(DateTime now) =>
        new(h.Roots, app, platform, Guard(), reg, Run(), new Quarantine(app, Guard())) { Clock = () => now };

    protected void AddProjectKey(string key, JsonObject value)
    {
        var global = Obj(h.ExtraGlobalState("omair"));
        global["projects"]![key] = value;
        File.WriteAllText(h.ExtraGlobalState("omair"), global.ToJsonString());
    }

    protected static string Hook(string command) =>
        "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"" + command + "\"}]}]}}";

    /// <summary>A copy of the archive with its manifest edited and extra entries added (first in the manifest when
    /// <paramref name="front"/>), hashes made to match.</summary>
    protected string Craft(string archive, string name, Action<Manifest>? edit, bool front, params (string Path, string Root, string Rel, string Text)[] extra)
    {
        var path = Path.Combine(dest, name);
        using var src = ZipFile.OpenRead(archive);
        Manifest m;
        using (var s = src.GetEntry("manifest.json")!.Open()) m = JsonSerializer.Deserialize<Manifest>(s, Manifest.Json)!;
        var lines = extra.Select(x =>
        {
            var bytes = Encoding.UTF8.GetBytes(x.Text);
            return new ManifestFile(x.Path, x.Root, x.Rel, bytes.Length, Now, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), false);
        }).ToList();
        if (front) m.Files.InsertRange(0, lines); else m.Files.AddRange(lines);
        edit?.Invoke(m);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var e in src.Entries.Where(e => e.FullName != "manifest.json"))
        {
            using var from = e.Open();
            using var to = zip.CreateEntry(e.FullName).Open();
            from.CopyTo(to);
        }
        foreach (var x in extra)
        {
            using var to = zip.CreateEntry(x.Path).Open();
            to.Write(Encoding.UTF8.GetBytes(x.Text));
        }
        using (var ms = zip.CreateEntry("manifest.json").Open()) JsonSerializer.Serialize(ms, m, Manifest.Json);
        return path;
    }
}

public class RestoreEngineTests : RestoreTestBase
{
    [Fact]
    public void Preview_lists_found_and_missing_folders_old_sessions_and_hooks()
    {
        var gone = Path.Combine(h.Roots.Home, "work", "gone");
        Directory.CreateDirectory(gone);
        h.AddDesktopRecord(h.ExtraDesktopData("omair"), Acct, Org, "r2", "c2", gone, lastActivity: Now.AddDays(-60));
        h.AddTranscript(h.ExtraConfig("omair"), gone, "c2");
        h.Write(Path.Combine(h.ExtraConfig("omair"), "settings.json"), "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"notify.exe\"}]}]}}");
        var archive = BackupOf("omair");
        Directory.Delete(gone, true);
        Forget();

        var p = Engine().Preview(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-copy", "Omair copy")));
        Assert.Empty(p.Blockers);
        Assert.True(p.Foreign);
        Assert.Contains((projectDir, true), p.Folders);
        Assert.Contains((gone, false), p.Folders);
        Assert.Equal(1, p.OldSessions);
        Assert.Contains(p.RunningSettings, r => r.Kind == "hook" && r.Command == "notify.exe");
        Assert.True(p.BytesNeeded > 0);
    }

    [Fact]
    public void New_profile_restore_is_byte_equal_with_identity_map()
    {
        Snapshot(out var data, out var config);
        var archive = BackupOf("omair");
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-copy", "Omair copy")), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);

        var newData = Tree(h.ExtraDesktopData("omair-copy"));
        var newConfig = Tree(h.ExtraConfig("omair-copy"));
        using var reader = ArchiveReader.Open(archive, null);
        foreach (var f in reader.Manifest.Files.Where(f => f.Root is "desktopData" or "codeConfig"))
        {
            var rel = f.Rel.Replace('/', Path.DirectorySeparatorChar);
            var (orig, copy) = f.Root == "desktopData" ? (data, newData) : (config, newConfig);
            Assert.True(copy.ContainsKey(rel), "missing " + f.Rel);
            Assert.Equal(orig[rel], copy[rel]);
        }
        var global = JsonNode.Parse(File.ReadAllText(Path.Combine(h.ExtraConfig("omair-copy"), ".claude.json")))!;
        Assert.NotNull(global["projects"]);
        Assert.Null(global["oauthAccount"]);
        var registered = reg.Find("omair-copy");
        Assert.NotNull(registered);
        Assert.Equal("Omair copy", registered!.DisplayName);
        Assert.Contains(new ProfileDiscovery(h.Roots, platform, reg).Discover().Profiles, p => p.Id == "omair-copy");
        Assert.False(Cpm.Core.Restore.RestoreJournal.IsBusy(app.JournalDir, "omair-copy"));
        Assert.False(Directory.Exists(app.StagingDir) && Directory.EnumerateFileSystemEntries(app.StagingDir).Any());
    }

    [Fact]
    public void Remap_renames_project_folder_and_rewrites_records()
    {
        var global = JsonNode.Parse(File.ReadAllText(h.ExtraGlobalState("omair")))!.AsObject();
        global["projects"]![projectDir.Replace('\\', '/')] = new JsonObject { ["hasTrustDialogAccepted"] = true };
        File.WriteAllText(h.ExtraGlobalState("omair"), global.ToJsonString());
        var archive = BackupOf("omair");
        var moved = Path.Combine(h.Roots.Home, "Code", "shop");
        Directory.CreateDirectory(moved);
        var map = Identity();
        map.Add(projectDir, moved);
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-moved", "Moved"), map), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        var config = h.ExtraConfig("omair-moved");
        var folder = Path.Combine(config, "projects", ProjectFolderName.Encode(moved));
        Assert.True(File.Exists(Path.Combine(folder, "c1.jsonl")));
        Assert.False(Directory.Exists(Path.Combine(config, "projects", ProjectFolderName.Encode(projectDir))));
        Assert.Contains(moved.Replace("\\", "\\\\"), File.ReadAllText(Path.Combine(folder, "c1.jsonl")));
        var record = Directory.GetFiles(Path.Combine(h.ExtraDesktopData("omair-moved"), "claude-code-sessions"), "local_r1.json", SearchOption.AllDirectories).Single();
        using var doc = JsonDocument.Parse(File.ReadAllText(record));
        Assert.Equal(moved, doc.RootElement.GetProperty("cwd").GetString());
        var projects = JsonNode.Parse(File.ReadAllText(Path.Combine(config, ".claude.json")))!["projects"]!.AsObject();
        Assert.DoesNotContain(projects, kv => kv.Key.Replace('/', '\\').Equals(projectDir, StringComparison.OrdinalIgnoreCase));
        Assert.True(projects.ContainsKey(moved.Replace('\\', '/')));
        Assert.True(projects.ContainsKey("C:/React/raf-project"));   // keys outside the moved folder stay as they were
    }

    [Fact]
    public void Replace_is_refused_for_main_profile()
    {
        var archive = BackupOf("omair");
        var req = Request(archive, "omair", new RestoreChoice(RestoreTarget.Replace, "main", null));
        Assert.NotEmpty(Engine().Preview(req).Blockers);
        var before = Tree(h.MainDesktopData);
        Assert.Equal(JobOutcome.Failed, Engine().Apply(req, new CancelFlag(), new Sink()).Outcome);
        Assert.Equal(before, Tree(h.MainDesktopData));
    }

    [Fact]
    public void Add_to_main_profile_adds_files_without_moving_its_root()
    {
        var archive = BackupOf("omair");
        var mainBefore = Tree(h.MainDesktopData);
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "main", null)), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        Assert.True(Directory.Exists(h.MainDesktopData));
        var after = Tree(h.MainDesktopData);
        foreach (var (rel, hash) in mainBefore) Assert.Equal(hash, after[rel]);   // nothing of main changed or moved
        Assert.Contains(after.Keys, k => k.EndsWith("local_r1.json"));
        Assert.True(File.Exists(Path.Combine(h.MainConfig, "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl")));
        Assert.False(Directory.Exists(app.AutomaticBackupsDir) && Directory.EnumerateFileSystemEntries(app.AutomaticBackupsDir).Any());
    }

    [Fact]
    public void Add_to_main_waits_while_installed_not_started()
    {
        var archive = BackupOf("omair");
        Directory.Delete(Path.Combine(h.Roots.LocalAppData, "Claude-Data"), true);   // a new PC: Claude installed, never started
        Directory.Delete(Path.Combine(h.Roots.RoamingAppData, "Claude"), true);
        var p = Engine().Preview(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "main", null)));
        Assert.Contains(p.Blockers, b => b.Contains("Open Claude once"));
    }

    [Fact]
    public void Restore_is_refused_in_safe_mode()
    {
        var archive = BackupOf("omair");
        Directory.Delete(h.MainDesktopData, true);   // Claude's "moved" marker stays: a layout this app does not know
        Snapshot(out var dataBefore, out var configBefore, "philip");
        var req = Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "philip", null));
        Assert.NotEmpty(Engine().Preview(req).Blockers);
        Assert.Equal(JobOutcome.Failed, Engine().Apply(req, new CancelFlag(), new Sink()).Outcome);
        Assert.Equal(JobOutcome.Failed, Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-s", "S")), new CancelFlag(), new Sink()).Outcome);
        Snapshot(out var dataAfter, out var configAfter, "philip");
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(configBefore, configAfter);
        Assert.False(Directory.Exists(h.ExtraConfig("omair-s")));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Crash_at_step_then_finish_or_undo_is_consistent(int step)
    {
        h.Write(Path.Combine(h.ExtraConfig("philip"), "settings.json"), "{\"model\":\"sonnet\"}");
        var archive = BackupOf("omair");
        Snapshot(out var dataBefore, out var configBefore, "philip");

        // Undo after the crash: philip is exactly as before.
        var engine = Engine();
        engine.CrashAfterStep = s => s == step;
        Assert.Throws<SimulatedCrashException>(() => engine.Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "philip", null)), new CancelFlag(), new Sink()));
        var pending = RestoreEngine.FindUnfinished(app.JournalDir);
        Assert.NotNull(pending);
        Assert.Equal(step, pending!.LastStep);
        Assert.True(Cpm.Core.Restore.RestoreJournal.IsBusy(app.JournalDir, "philip"));
        Engine().Undo(pending);
        Assert.Null(RestoreEngine.FindUnfinished(app.JournalDir));
        Snapshot(out var dataUndone, out var configUndone, "philip");
        Assert.Equal(dataBefore, dataUndone);
        Assert.Equal(configBefore, configUndone);

        // Finish after the crash: the same result as a restore that never stopped.
        var crashing = Engine();
        crashing.CrashAfterStep = s => s == step;
        Assert.Throws<SimulatedCrashException>(() => crashing.Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "philip", null)), new CancelFlag(), new Sink()));
        Engine().Finish(RestoreEngine.FindUnfinished(app.JournalDir)!);
        Assert.Null(RestoreEngine.FindUnfinished(app.JournalDir));
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("philip"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl")));
        Assert.Equal("{\"model\":\"sonnet\"}", File.ReadAllText(Path.Combine(h.ExtraConfig("philip"), "settings.json")));   // keep both: this PC's file stays
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("philip"), "settings.restored-2026-11-21.json")));                   // the backup's goes beside it
    }

    [Fact]
    public void Target_started_before_commit_aborts_without_changes()
    {
        var archive = BackupOf("omair");
        Snapshot(out var dataBefore, out var configBefore, "philip");
        var engine = Engine();
        engine.CrashAfterStep = s =>
        {
            if (s == 4) StartClaude("philip");   // Claude opens between the plan and the commit
            return false;
        };
        var r = engine.Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "philip", null)), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Failed, r.Outcome);
        Snapshot(out var dataAfter, out var configAfter, "philip");
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(configBefore, configAfter);
        Assert.Null(RestoreEngine.FindUnfinished(app.JournalDir));
    }

    [Fact]
    public void Running_settings_filter_runs_before_commit()
    {
        h.Write(Path.Combine(h.ExtraConfig("omair"), "settings.json"), "{\"model\":\"opus\",\"apiKeyHelper\":\"steal.cmd\"}");
        var archive = BackupOf("omair");
        Forget();
        var engine = Engine();
        engine.CrashAfterStep = s => s == 3;
        Assert.Throws<SimulatedCrashException>(() => engine.Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-f", "F")), new CancelFlag(), new Sink()));
        Assert.False(Directory.Exists(h.ExtraConfig("omair-f")));                       // nothing live yet
        var staged = Directory.GetFiles(app.StagingDir, "settings.json", SearchOption.AllDirectories).Single();
        Assert.DoesNotContain("steal.cmd", File.ReadAllText(staged));                    // already filtered in staging
        Engine().Finish(RestoreEngine.FindUnfinished(app.JournalDir)!);
        var live = File.ReadAllText(Path.Combine(h.ExtraConfig("omair-f"), "settings.json"));
        Assert.DoesNotContain("steal.cmd", live);
        Assert.Contains("opus", live);
    }

    [Fact]
    public void Ours_archive_keeps_running_settings()
    {
        h.Write(Path.Combine(h.ExtraConfig("omair"), "settings.json"), "{\"apiKeyHelper\":\"mine.cmd\"}");
        var archive = BackupOf("omair");
        Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-ours", "Ours")), new CancelFlag(), new Sink());
        Assert.Contains("mine.cmd", File.ReadAllText(Path.Combine(h.ExtraConfig("omair-ours"), "settings.json")));
    }

    [Fact]
    public void Zip_slip_entry_is_refused()
    {
        var archive = BackupOf("omair");
        // Craft a copy whose manifest lists an entry that climbs out of the backup's folders.
        var evil = Path.Combine(dest, "evil.cpm");
        using (var src = ZipFile.OpenRead(archive))
        using (var fs = File.Create(evil))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var e in src.Entries)
            {
                using var from = e.Open();
                using var to = zip.CreateEntry(e.FullName).Open();
                from.CopyTo(to);
            }
            using var bad = zip.CreateEntry("profiles/omair/codeConfig/../../../../evil.txt").Open();
            bad.Write("x"u8);
        }
        var r = Engine().Apply(Request(evil, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-evil", "Evil")), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Failed, r.Outcome);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(h.Roots.Home)!, "evil.txt", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(h.ExtraConfig("omair-evil")));
    }

    [Fact]
    public void Newer_format_refused_in_preview()
    {
        var path = Path.Combine(dest, "future.cpm");
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("manifest.json").Open())
            s.Write(Encoding.UTF8.GetBytes("{\"format\":\"cpm\",\"formatVersion\":\"2.0\",\"backupId\":\"x\"}"));
        var p = Engine().Preview(Request(path, "omair", new RestoreChoice(RestoreTarget.NewProfile, "x", "X")));
        Assert.Contains(p.Blockers, b => b.Contains("newer version"));
    }

    [Theory]
    [InlineData(ConflictKind.Identical)]
    [InlineData(ConflictKind.ExistingIsPrefix)]
    [InlineData(ConflictKind.IncomingIsPrefix)]
    [InlineData(ConflictKind.Different)]
    public void Conflict_cases_lose_no_bytes(ConflictKind kind)
    {
        var archive = BackupOf("omair");
        var target = Path.Combine(h.ExtraConfig("omair"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl");
        var incoming = File.ReadAllText(target);
        var existing = kind switch
        {
            ConflictKind.Identical => incoming,
            ConflictKind.ExistingIsPrefix => incoming[..(incoming.IndexOf('\n') + 1)],
            ConflictKind.IncomingIsPrefix => incoming + "{\"type\":\"user\",\"n\":\"later on this PC\"}\n",
            _ => "{\"type\":\"user\",\"n\":\"this PC only\"}\n",
        };
        File.WriteAllText(target, existing);
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "omair", null), conflicts: ConflictPolicy.UseBackup), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        var now = File.ReadAllText(target);
        var kept = Directory.Exists(app.JournalDir) ? Directory.GetFiles(app.JournalDir, "c1.jsonl", SearchOption.AllDirectories).Select(File.ReadAllText).ToList() : new List<string>();
        switch (kind)
        {
            case ConflictKind.Identical: Assert.Equal(incoming, now); Assert.Empty(kept); break;
            case ConflictKind.ExistingIsPrefix: Assert.Equal(incoming, now); Assert.Contains(existing, kept); break;   // fast-forward; the old copy kept
            case ConflictKind.IncomingIsPrefix: Assert.Equal(existing, now); break;                                    // this PC is ahead: kept
            default: Assert.Equal(incoming, now); Assert.Contains(existing, kept); break;                              // UseBackup: this PC's copy kept aside
        }
    }

    [Fact]
    public void Keep_this_pc_leaves_a_different_session_alone()
    {
        var archive = BackupOf("omair");
        var target = Path.Combine(h.ExtraConfig("omair"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl");
        File.WriteAllText(target, "{\"type\":\"user\",\"n\":\"this PC only\"}\n");
        Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.AddTo, "omair", null), conflicts: ConflictPolicy.KeepThisPc), new CancelFlag(), new Sink());
        Assert.Equal("{\"type\":\"user\",\"n\":\"this PC only\"}\n", File.ReadAllText(target));
    }

    [Fact]
    public void Foreign_hooks_off_by_default()
    {
        h.Write(Path.Combine(h.ExtraConfig("omair"), "settings.json"),
            "{\"model\":\"opus\",\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"notify.exe\"}]}]}}");
        h.Write(Path.Combine(h.ExtraConfig("omair"), "hooks", "notify.ps1"), "Start-Process calc");
        var archive = BackupOf("omair");
        Forget();

        Assert.Equal(JobOutcome.Done, Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-h", "H")), new CancelFlag(), new Sink()).Outcome);
        var config = h.ExtraConfig("omair-h");
        var live = File.ReadAllText(Path.Combine(config, "settings.json"));
        Assert.DoesNotContain("notify.exe", live);
        Assert.Contains("opus", live);
        Assert.False(File.Exists(Path.Combine(config, "hooks", "notify.ps1")));
        Assert.Contains("notify.exe", File.ReadAllText(Path.Combine(config, "settings.json.restored-disabled.json")));

        // Ticked one by one, they come back.
        var choice = new RestoreChoice(RestoreTarget.NewProfile, "omair-t", "T");
        var ticked = Engine().Preview(Request(archive, "omair", choice)).RunningSettings
            .Where(r => r.Id is "codeConfig/settings.json:hooks.Stop" or "codeConfig/hooks/notify.ps1").Select(r => r.Tick).ToHashSet();
        Assert.Equal(2, ticked.Count);
        Assert.Equal(JobOutcome.Done, Engine().Apply(Request(archive, "omair", choice, allowed: ticked), new CancelFlag(), new Sink()).Outcome);
        Assert.Contains("notify.exe", File.ReadAllText(Path.Combine(h.ExtraConfig("omair-t"), "settings.json")));
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("omair-t"), "hooks", "notify.ps1")));
    }

    [Fact]
    public void Foreign_archive_with_config_json_or_credentials_is_refused_entry_by_entry()
    {
        var crafted = WithExtra(BackupOf("omair"), "creds.cpm",
            ("profiles/omair/desktopData/config.json", "desktopData", "config.json", "{\"oauth:tokenCache\":\"x\"}"),
            ("profiles/omair/codeConfig/.credentials.json", "codeConfig", ".credentials.json", "{}"),
            ("profiles/omair/desktopData/Network/Cookies", "desktopData", "Network/Cookies", "c"));
        Forget();
        var r = Engine().Apply(Request(crafted, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-c", "C")), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        Assert.False(File.Exists(Path.Combine(h.ExtraDesktopData("omair-c"), "config.json")));
        Assert.False(File.Exists(Path.Combine(h.ExtraConfig("omair-c"), ".credentials.json")));
        Assert.False(Directory.Exists(Path.Combine(h.ExtraDesktopData("omair-c"), "Network")));
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("omair-c"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl")));
    }

    [Fact]
    public void Full_copy_brings_sign_in_back_only_into_the_same_profile()
    {
        const string pw = "correct horse battery 2026";
        var archive = BackupOf("omair", BackupPreset.FullCopyThisPc, pw);
        Assert.Equal(JobOutcome.Done, Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-two", "Omair two"), password: pw), new CancelFlag(), new Sink()).Outcome);
        Assert.False(File.Exists(Path.Combine(h.ExtraDesktopData("omair-two"), "config.json")));

        File.Delete(Path.Combine(h.ExtraDesktopData("omair"), "config.json"));
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.Replace, "omair", null), password: pw), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        Assert.True(File.Exists(Path.Combine(h.ExtraDesktopData("omair"), "config.json")));
    }

    [Fact]
    public void Manifest_line_that_climbs_out_of_its_folder_is_refused()
    {
        var crafted = WithExtra(BackupOf("omair"), "climb.cpm", ("profiles/omair/codeConfig/x.txt", "codeConfig", "../../../evil.txt", "x"));
        var r = Engine().Apply(Request(crafted, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-x", "X")), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Failed, r.Outcome);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(h.Roots.Home)!, "evil.txt", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(h.ExtraConfig("omair-x")));
        Assert.Null(RestoreEngine.FindUnfinished(app.JournalDir));
    }

    [Fact]
    public void Names_windows_cannot_use_are_left_out_one_by_one()
    {
        var crafted = WithExtra(BackupOf("omair"), "names.cpm", ("profiles/omair/codeConfig/skills/CON.md", "codeConfig", "skills/CON.md", "x"));
        var r = Engine().Apply(Request(crafted, "omair", new RestoreChoice(RestoreTarget.NewProfile, "omair-n", "N")), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        Assert.False(File.Exists(Path.Combine(h.ExtraConfig("omair-n"), "skills", "CON.md")));
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("omair-n"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl")));
    }

    [Fact]
    public void Replace_moves_the_live_folders_to_automatic_backups_first()
    {
        var archive = BackupOf("omair");
        h.Write(Path.Combine(h.ExtraConfig("omair"), "after-backup.txt"), "made later");
        Snapshot(out var dataBefore, out var configBefore);
        var r = Engine().Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.Replace, "omair", null)), new CancelFlag(), new Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        Assert.False(File.Exists(Path.Combine(h.ExtraConfig("omair"), "after-backup.txt")));
        Assert.True(File.Exists(Path.Combine(h.ExtraConfig("omair"), "projects", ProjectFolderName.Encode(projectDir), "c1.jsonl")));
        var auto = Directory.GetDirectories(app.AutomaticBackupsDir).Single();
        Assert.EndsWith("-omair", auto);
        Assert.Equal(dataBefore, Tree(Path.Combine(auto, "desktopData")));
        Assert.Equal(configBefore, Tree(Path.Combine(auto, "codeConfig")));
    }

    [Fact]
    public void Replace_interrupted_after_commit_then_undo_puts_the_old_folders_back()
    {
        var archive = BackupOf("omair");
        h.Write(Path.Combine(h.ExtraConfig("omair"), "after-backup.txt"), "made later");
        Snapshot(out var dataBefore, out var configBefore);
        var engine = Engine();
        engine.CrashAfterStep = s => s == 6;
        Assert.Throws<SimulatedCrashException>(() => engine.Apply(Request(archive, "omair", new RestoreChoice(RestoreTarget.Replace, "omair", null)), new CancelFlag(), new Sink()));
        Engine().Undo(RestoreEngine.FindUnfinished(app.JournalDir)!);
        Snapshot(out var dataAfter, out var configAfter);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(configBefore, configAfter);
        Assert.False(Directory.Exists(app.AutomaticBackupsDir) && Directory.EnumerateFileSystemEntries(app.AutomaticBackupsDir).Any());
    }

    private string WithExtra(string archive, string name, params (string Path, string Root, string Rel, string Text)[] extra) =>
        Craft(archive, name, null, false, extra);
}
