// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Cleanup;
using Cpm.Core.Localization;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Cleanup;

/// <summary>This PC (FakeHome.ThisPc) plus one thing for each cleanup item to find, and one it must leave.</summary>
internal sealed class CleanupScene : IDisposable
{
    public static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    public CleanupScene(bool liveSession = false)
    {
        L.Init("en", AppLanguages.Open);
        H = FakeHome.ThisPc();
        var h = H;
        S = AppServices.Create(h.Roots, Platform, () => Now);
        BackupDir = Path.Combine(h.Roots.Home, "Backups");
        Project = Path.Combine(h.Roots.Home, "work", "shop");
        Directory.CreateDirectory(Project);

        // old-logs: the main profile's log is old, omair's is new.
        Old(Path.Combine(h.LocalCache("Local"), "Claude", "logs", "main.log"), 10);

        // code-temp: what the main Claude Code folder holds besides ThisPc's snapshot, telemetry and dead session.
        Directory.CreateDirectory(Path.Combine(h.MainConfig, "session-env", "empty-1"));
        h.Write(Path.Combine(h.MainConfig, "session-env", "busy", "env"), "x");
        h.Write(Path.Combine(h.MainConfig, "cache", "model-catalog", "models.json"), "{}");
        h.Write(Path.Combine(h.MainConfig, "plugins", "plugin-directory-cache-v2.json"), "{}");
        h.Write(Path.Combine(h.MainConfig, "plugins", "store", "installed.json"), "{}");
        h.Write(Path.Combine(h.MainConfig, "mcp-needs-auth-cache.json"), "{}");
        if (liveSession)
        {
            h.Write(Path.Combine(h.MainConfig, "sessions", "777.json"), "{\"pid\":777}");
            h.Write(Path.Combine(h.MainConfig, "sessions", "777.beef.key"), "k");
            Platform.AlivePids.Add(777);
        }

        // temp-claude and cli-nodejs-cache: one old entry and one new each.
        h.Write(Path.Combine(h.Roots.Temp, "claude", "old-run", "a.txt"), "a");
        Old(Path.Combine(h.Roots.Temp, "claude", "old-run"), 5);
        h.Write(Path.Combine(h.Roots.Temp, "claude", "new.txt"), "n");
        h.Write(Path.Combine(h.LocalCache("Local"), "claude-cli-nodejs", "Cache", "C--old", "mcp-logs-x", "1.jsonl"), "{}");
        Old(Path.Combine(h.LocalCache("Local"), "claude-cli-nodejs", "Cache", "C--old"), 10);
        h.Write(Path.Combine(h.LocalCache("Local"), "claude-cli-nodejs", "Cache", "C--new", "1.jsonl"), "{}");

        // replaced-launchers: omair has our shortcut; philip's shortcut still starts its old script.
        Platform.CreateShortcut(new ShortcutSpec(Path.Combine(h.Roots.Desktop, "Claude omair.lnk"), @"C:\Apps\ClaudeProfileManager.exe",
            "--launch omair", "", "Open Claude as omair", @"C:\Apps"));
        PhilipVbs = Path.Combine(h.Roots.LocalAppData, "ClaudeProfileShortcuts", "Launch-Claude-philip.vbs");
        Platform.CreateShortcut(new ShortcutSpec(Path.Combine(h.Roots.Desktop, "Claude philip.lnk"), @"C:\Windows\System32\wscript.exe",
            "\"" + PhilipVbs + "\"", "", "Claude philip", @"C:\Windows\System32"));

        // state-copies: five copies of the main .claude.json (the newest three stay).
        foreach (var ms in new[] { 1763700010000L, 1763700020000L, 1763700030000L, 1763700040000L })
            h.Write(Path.Combine(h.MainConfig, "backups", ".claude.json.backup." + ms), "{}");

        // old-claude-code: the main profile has 2.1.326 (current), 2.1.300 (old) and 2.1.200 (old, pinned by a session).
        foreach (var v in new[] { "2.1.300", "2.1.200" })
        {
            h.Write(Path.Combine(h.MainDesktopData, "claude-code", v, "h" + v, "claude.exe"), new string('e', 512));
            h.Write(Path.Combine(h.MainDesktopData, "claude-code", v, "h" + v, ".verified"), "ok");
        }
        h.Write(Path.Combine(h.MainDesktopData, "claude-code-sessions", "main-account-0001", "main-org-0001", "local_pin.json"),
            "{\"sessionId\":\"local_pin\",\"cliSessionId\":\"c-pin\",\"cliBinaryPin\":\"2.1.200\",\"lastActivityAt\":" + Ms(Now.AddDays(-1)) + "}");

        // old-file-history in the main Claude Code folder.
        h.Write(Path.Combine(h.MainConfig, "file-history", "s-old", "f@v1"), "x");
        Old(Path.Combine(h.MainConfig, "file-history", "s-old"), 40);
        h.Write(Path.Combine(h.MainConfig, "file-history", "s-new", "f@v1"), "x");

        // old-sessions: an old Code-tab session of omair with everything that belongs to it, and a recent one.
        var omairData = h.ExtraDesktopData("omair");
        var omairCfg = h.ExtraConfig("omair");
        OldRecord = h.AddDesktopRecord(omairData, "omair-account-0001", "omair-org-0001", "old1", "c-old", Project, "Old shop work", Now.AddDays(-120));
        OldTranscript = h.AddTranscript(omairCfg, Project, "c-old");
        OldFolder = Path.Combine(Path.GetDirectoryName(OldTranscript)!, "c-old");
        h.Write(Path.Combine(OldFolder, "subagents", "agent-1.jsonl"), "{}");
        OldHistory = Path.Combine(omairCfg, "file-history", "c-old");
        h.Write(Path.Combine(OldHistory, "abc@v1"), "x");
        OldNotes = Path.Combine(omairData, "side-session-notes", "local_old1");
        h.Write(Path.Combine(OldNotes, "notes.md"), "notes");
        foreach (var p in new[] { OldRecord, OldTranscript, OldFolder, OldHistory, OldNotes }) Old(p, 120);
        NewRecord = h.AddDesktopRecord(omairData, "omair-account-0001", "omair-org-0001", "new1", "c-new", Project, "New work", Now.AddDays(-1));
        NewTranscript = h.AddTranscript(omairCfg, Project, "c-new");

        // the app's own folders and the desktop.
        h.Write(Path.Combine(S.Paths.AutomaticBackupsDir, "20261101-093000-omair", "x.txt"), "x");
        h.Write(Path.Combine(S.Paths.AutomaticBackupsDir, "20261124-093000-omair", "x.txt"), "x");
        h.Write(Path.Combine(S.Paths.QuarantineDir, "20261120-000000-abc123", "thing.txt"), "t");
        h.Write(Path.Combine(h.Roots.Desktop, "Claude-omair-OldBackup-20250101", "x.txt"), "x");
        h.Write(Path.Combine(h.Roots.Desktop, "Claude-notes", "x.txt"), "x");

        // package-other-apps: two programs' data next to Claude's own.
        h.Write(Path.Combine(h.LocalCache("Roaming"), "Electron", "x.txt"), "x");
        h.Write(Path.Combine(h.LocalCache("Local"), "Python", "x.txt"), "x");
    }

    public FakeHome H { get; }
    public FakePlatform Platform { get; } = new();
    public AppServices S { get; }
    public string BackupDir { get; }
    public string Project { get; }
    public string PhilipVbs { get; }
    public string OldRecord { get; }
    public string OldTranscript { get; }
    public string OldFolder { get; }
    public string OldHistory { get; }
    public string OldNotes { get; }
    public string NewRecord { get; }
    public string NewTranscript { get; }

    public IReadOnlyList<string> OldSessionPaths => new[] { OldRecord, OldNotes, OldTranscript, OldFolder, OldHistory };

    public DiscoveryResult Discover() => new ProfileDiscovery(S.Roots, S.Platform, S.Registry).Discover();

    public CleanupEngine Engine(DiscoveryResult d, string? backupFolder = null, Func<string, string>? volumeOf = null)
    {
        var (exe, _) = S.ShortcutTarget();
        var g = S.Guard(d, exe);
        var run = new RunningDetector(Platform, d.Layout.MainDesktopData);
        var writer = new ArchiveWriter(S.Registry, Platform, run, S.Paths) { MemorySource = () => (8000, 100) };
        return new CleanupEngine(H.Roots, g, new Quarantine(S.Paths, g, volumeOf, () => Now), run,
            new BackupPlanner(H.Roots, run, new SessionIndex(H.Roots, () => Now), new ArchiveTestBase.FakeDrives()),
            writer, new ActivityLog(S.Paths.ActivityLogFile, H.Roots), backupFolder ?? BackupDir)
        { Clock = () => Now, App = S.Paths, Platform = Platform };
    }

    /// <summary>A Claude window of the profile (its --user-data-dir), so it counts as running.</summary>
    public void Start(string desktopData, int pid = 9100) =>
        Platform.Processes.Add(new ProcInfo(pid, 1, @"C:\Program Files\WindowsApps\Claude\claude.exe", "claude.exe --user-data-dir=\"" + desktopData + "\"", Now));

    /// <summary>Makes a file, or a folder with everything in it (links left alone), <paramref name="days"/> old.</summary>
    public static void Old(string path, int days)
    {
        var at = Now.AddDays(-days);
        if (!Directory.Exists(path))
        {
            File.SetLastWriteTimeUtc(path, at);
            return;
        }
        var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in Directory.EnumerateFiles(path, "*", opts)) File.SetLastWriteTimeUtc(f, at);
        foreach (var d in Directory.EnumerateDirectories(path, "*", opts).Reverse()) Directory.SetLastWriteTimeUtc(d, at);
        Directory.SetLastWriteTimeUtc(path, at);
    }

    private static string Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Tokens in expected paths: {main} {omair} {philip} the desktop data folders, {cfg} {cfg:omair} the Claude
    /// Code folders, {home} {local} {lcl} {lcr} {temp} {desk} {auto} {quar} {proj}.</summary>
    public string Resolve(string token) => Path.GetFullPath(token
        .Replace("{main}", H.MainDesktopData).Replace("{omair}", H.ExtraDesktopData("omair")).Replace("{philip}", H.ExtraDesktopData("philip"))
        .Replace("{cfg:omair}", H.ExtraConfig("omair")).Replace("{cfg}", H.MainConfig).Replace("{home}", H.Roots.Home)
        .Replace("{lcl}", H.LocalCache("Local")).Replace("{lcr}", H.LocalCache("Roaming")).Replace("{local}", H.Roots.LocalAppData)
        .Replace("{temp}", H.Roots.Temp).Replace("{desk}", H.Roots.Desktop).Replace("{auto}", S.Paths.AutomaticBackupsDir)
        .Replace("{quar}", S.Paths.QuarantineDir).Replace("{proj}", FakeHome.EncodeFolder(Project)).Replace('/', Path.DirectorySeparatorChar));

    public void Dispose() => H.Dispose();
}

public class FindersTests
{
    public static IEnumerable<object[]> EachItemWithThisPcExpectation() => new[]
    {
        Row("desktop-caches", "{main}/Cache", "{main}/Code Cache", "{main}/GPUCache", "{main}/Crashpad",
            "{omair}/Cache", "{omair}/Code Cache", "{omair}/GPUCache", "{omair}/Crashpad",
            "{philip}/Cache", "{philip}/Code Cache", "{philip}/GPUCache", "{philip}/Crashpad"),
        Row("old-logs", "{lcl}/Claude/logs/main.log"),
        Row("code-temp", "{cfg}/shell-snapshots", "{cfg}/session-env/empty-1", "{cfg}/telemetry/1p_failed_events.json", "{cfg}/cache/model-catalog",
            "{cfg}/plugins/plugin-directory-cache-v2.json", "{cfg}/mcp-needs-auth-cache.json", "{cfg}/sessions/4242.json", "{cfg}/sessions/4242.abcdef.key",
            "{cfg:omair}/shell-snapshots", "{cfg:omair}/telemetry/1p_failed_events.json", "{cfg:omair}/sessions/4242.json", "{cfg:omair}/sessions/4242.abcdef.key"),
        Row("temp-claude", "{temp}/claude/old-run"),
        Row("cli-nodejs-cache", "{lcl}/claude-cli-nodejs/Cache/C--old"),
        Row("leftovers", "{lcl}/Claude-Work", "{local}/ClaudeShortcuts/Claude-Work.vbs"),
        Row("replaced-launchers", "{local}/ClaudeProfileShortcuts/Launch-Claude-omair.vbs"),
        Row("state-copies", "{home}/.claude.json.tmp.1816.1c60d9e903e1", "{cfg}/backups/.claude.json.backup.1763700010000", "{cfg}/backups/.claude.json.backup.1763700000000"),
        Row("partial-downloads", "{omair}/claude-code/2.1.321/download.d0e23af87588.zst.partial"),
        Row("old-claude-code", "{main}/claude-code/2.1.300"),
        Row("old-file-history", "{cfg}/file-history/s-old", "{cfg:omair}/file-history/c-old"),
        Row("old-sessions", "{omair}/claude-code-sessions/omair-account-0001/omair-org-0001/local_old1.json", "{omair}/side-session-notes/local_old1",
            "{cfg:omair}/projects/{proj}/c-old.jsonl", "{cfg:omair}/projects/{proj}/c-old", "{cfg:omair}/file-history/c-old"),
        Row("old-auto-backups", "{auto}/20261101-093000-omair"),
        Row("quarantine", "{quar}/20261120-000000-abc123"),
        Row("old-backup-folders", "{desk}/Claude-omair-OldBackup-20250101"),
        Row("cowork-vm", "{main}/vm_bundles"),
        Row("claude-code-current", "{main}/claude-code/2.1.326", "{omair}/claude-code/2.1.309", "{philip}/claude-code/2.1.326"),
        Row("package-other-apps", "{lcr}/Electron", "{lcl}/Python"),
        Row("largest-sessions", "{cfg:omair}/projects/{proj}/c-old.jsonl", "{cfg:omair}/projects/{proj}/c-new.jsonl"),
    };

    private static object[] Row(string id, params string[] expected) => new object[] { id, expected };

    [Fact]
    public void Every_catalog_item_has_an_expectation()
    {
        var covered = EachItemWithThisPcExpectation().Select(r => (string)r[0]).ToHashSet();
        Assert.All(CleanupCatalog.Items, i => Assert.Contains(i.Id, covered));
        Assert.Equal(19, CleanupCatalog.Items.Count);
    }

    [Theory, Trait("Windows", "1")]
    [MemberData(nameof(EachItemWithThisPcExpectation))]
    public void Finder_finds_exactly_expected_paths(string itemId, string[] expected)
    {
        using var scene = new CleanupScene(liveSession: true);
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get(itemId), d).Select(Path.GetFullPath).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var want = expected.Select(scene.Resolve).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(want.SequenceEqual(found, StringComparer.OrdinalIgnoreCase),
            "expected: " + string.Join(" | ", want) + " || found: " + string.Join(" | ", found));
    }

    [Fact, Trait("Windows", "1")]
    public void No_finder_returns_deny_list_paths()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var claudeData = Path.GetFullPath(Path.GetDirectoryName(scene.H.MainDesktopData)!);
        var deny = new[] { "sessiondata.vhdx", "rootfs.vhdx", "Local State", ".credentials.json" };
        foreach (var item in CleanupCatalog.Items)
            foreach (var path in engine.FindRaw(item, d).Select(Path.GetFullPath))
            {
                Assert.DoesNotContain(Path.GetFileName(path), deny);
                Assert.DoesNotContain("Network", path.Split(Path.DirectorySeparatorChar));
                Assert.NotEqual(claudeData, path.TrimEnd(Path.DirectorySeparatorChar), StringComparer.OrdinalIgnoreCase);
                Assert.NotEqual(Path.GetFullPath(scene.H.MainDesktopData), path, StringComparer.OrdinalIgnoreCase);
            }
    }

    [Fact]
    public void Old_claude_code_keeps_current_complete_copy_and_pinned()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("old-claude-code"), d).Select(Path.GetFileName).ToList();
        Assert.Equal(new[] { "2.1.300" }, found);   // not 2.1.326 (current), not 2.1.200 (a session is pinned to it)
    }

    [Fact]
    public void Old_claude_code_never_offers_omairs_only_complete_binary()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("old-claude-code"), d);
        // ThisPc: omair has 2.1.309 complete and 2.1.321 with only a partial download.
        Assert.DoesNotContain(found, p => p.StartsWith(scene.H.ExtraDesktopData("omair"), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Old_backup_folders_are_never_in_the_safe_group()
    {
        var item = CleanupCatalog.Get("old-backup-folders");
        Assert.NotEqual(CleanupGroup.Safe, item.Group);
        Assert.Equal(CleanupMode.Quarantine, item.Mode);   // it may be the only copy of a deleted profile: undo for 7 days
    }

    [Fact]
    public void Replaced_launchers_lists_only_vbs_whose_profile_has_our_shortcut()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var found = scene.Engine(d).FindAll(CleanupCatalog.Get("replaced-launchers"), d);
        var omair = Path.Combine(scene.H.Roots.LocalAppData, "ClaudeProfileShortcuts", "Launch-Claude-omair.vbs");
        Assert.Equal(new[] { omair }, found, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(scene.PhilipVbs, found, StringComparer.OrdinalIgnoreCase);   // a shortcut still starts it
    }

    [Fact]
    public void Each_item_uses_its_own_days_value()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        // Defaults: undo history 30 days (s-old is 40, omair's c-old 120), temporary files 2 (old-run is 5), MCP logs 7 (C--old is 10).
        Assert.Equal(2, engine.FindAll(CleanupCatalog.Get("old-file-history"), d).Count);
        var days = new Dictionary<string, int> { ["old-file-history"] = 50, ["temp-claude"] = 6 };
        Assert.EndsWith("c-old", Assert.Single(engine.FindAll(CleanupCatalog.Get("old-file-history"), d, days)));
        Assert.Empty(engine.FindAll(CleanupCatalog.Get("temp-claude"), d, days));
        Assert.Single(engine.FindAll(CleanupCatalog.Get("cli-nodejs-cache"), d, days));   // not set: its own 7 days
        Assert.Single(engine.FindAll(CleanupCatalog.Get("old-logs"), d, days));
    }
}
