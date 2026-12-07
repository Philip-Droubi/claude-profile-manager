// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Cleanup;

public class CleanupEngineTests
{
    private static readonly IReadOnlyDictionary<string, int> NoDays = new Dictionary<string, int>();

    private static ItemMeasure For(IReadOnlyList<ItemMeasure> all, string id, string? profile = null) =>
        all.Single(m => m.Item.Id == id && m.ProfileId == profile);

    [Fact]
    public void Items_needing_closed_profile_are_gated()
    {
        using var scene = new CleanupScene();
        scene.Start(scene.H.ExtraDesktopData("omair"));
        var d = scene.Discover();
        var all = scene.Engine(d).Measure(CleanupCatalog.Items, d, NoDays, new CancelFlag());
        Assert.Equal(L.F("Close Claude ({0}) first", "omair"), For(all, "desktop-caches", "omair").GatedReason);
        Assert.Equal(L.F("Close Claude ({0}) first", "omair"), For(all, "partial-downloads", "omair").GatedReason);
        Assert.Equal(L.F("Close Claude ({0}) first", "omair"), For(all, "old-sessions", "omair").GatedReason);
        Assert.Null(For(all, "desktop-caches", "main").GatedReason);
        Assert.Null(For(all, "old-logs", "main").GatedReason);   // logs need nothing closed: files in use are skipped
        Assert.All(all.Where(m => m.Item.Group == CleanupGroup.OnlyShown), m => Assert.Null(m.GatedReason));
    }

    [Fact]
    public void Temp_claude_skipped_when_any_claude_process_runs()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("temp-claude") }, d, NoDays, new CancelFlag());
        Assert.Null(For(all, "temp-claude").GatedReason);
        // A Claude Code session started in a terminal (no profile of its own) after the measure.
        scene.Platform.Processes.Add(new Cpm.Core.Platform.ProcInfo(9200, 1, @"C:\Users\x\.local\bin\claude.exe", "claude", CleanupScene.Now));
        var r = engine.Clean(all, null, new CancelFlag(), new ArchiveTestBase.Sink());
        Assert.True(Directory.Exists(Path.Combine(scene.H.Roots.Temp, "claude", "old-run")));
        Assert.Contains(L.T("Close every Claude window and Claude Code session first"), r.Errors);
        Assert.Equal(L.T("Close every Claude window and Claude Code session first"),
            For(engine.Measure(new[] { CleanupCatalog.Get("temp-claude") }, d, NoDays, new CancelFlag()), "temp-claude").GatedReason);
    }

    [Fact]
    public void Old_sessions_are_archived_and_verified_before_quarantine()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        var r = engine.Clean(new[] { For(all, "old-sessions", "omair") }, "pw-old-1", new CancelFlag(), new ArchiveTestBase.Sink());
        Assert.Empty(r.Errors);

        var archive = Assert.Single(Directory.GetFiles(scene.BackupDir, "*.cpm"));
        using var reader = ArchiveReader.Open(archive, "pw-old-1");
        Assert.True(reader.Verify(new CancelFlag(), new ArchiveTestBase.Sink()).Ok);
        var entries = reader.Manifest.Files.Select(f => f.Path).ToList();
        Assert.Contains(entries, e => e.EndsWith("/local_old1.json", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.EndsWith("/c-old.jsonl", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.EndsWith("/c-old/subagents/agent-1.jsonl", StringComparison.Ordinal));   // the session's folder
        Assert.Contains(entries, e => e.Contains("/file-history/c-old/", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.Contains("/side-session-notes/local_old1/", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, e => e.Contains("c-new", StringComparison.Ordinal) || e.Contains("local_new1", StringComparison.Ordinal));
        Assert.Equal(new[] { "old1" }.Select(x => "local_" + x), reader.Manifest.Sessions.Select(s => s.Id));
    }

    [Fact]
    public void Old_sessions_move_record_notes_and_transcript_together()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        engine.Clean(new[] { For(all, "old-sessions", "omair") }, null, new CancelFlag(), new ArchiveTestBase.Sink());
        foreach (var path in scene.OldSessionPaths) Assert.False(File.Exists(path) || Directory.Exists(path), path);
        var moved = new Quarantine(scene.S.Paths, scene.S.Guard(d, scene.S.ShortcutTarget().Exe)).List().Select(e => e.OriginalPath).ToList();
        Assert.Equal(scene.OldSessionPaths.Select(Path.GetFullPath).OrderBy(x => x), moved.OrderBy(x => x), StringComparer.OrdinalIgnoreCase);
        Assert.True(File.Exists(scene.NewRecord));
        Assert.True(File.Exists(scene.NewTranscript));
    }

    [Fact]
    public void Failed_archive_removes_nothing()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var blocked = Path.Combine(scene.H.Roots.Home, "not-a-folder");
        File.WriteAllText(blocked, "a file where the backup folder should be");
        var engine = scene.Engine(d, backupFolder: blocked);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-sessions") }, d, NoDays, new CancelFlag());
        var r = engine.Clean(new[] { For(all, "old-sessions", "omair") }, null, new CancelFlag(), new ArchiveTestBase.Sink());
        foreach (var path in scene.OldSessionPaths) Assert.True(File.Exists(path) || Directory.Exists(path), path);
        Assert.Equal(0, r.Ok);
        Assert.Contains(r.Errors, e => e.StartsWith(L.F("The old sessions of {0} were not backed up, so nothing was removed: {1}", "omair", "").TrimEnd(), StringComparison.Ordinal));
    }

    [Fact]
    public void Clean_skips_item_if_profile_started_after_measure()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("desktop-caches") }, d, NoDays, new CancelFlag());
        Assert.Null(For(all, "desktop-caches", "omair").GatedReason);
        scene.Start(scene.H.ExtraDesktopData("omair"));
        var r = engine.Clean(all, null, new CancelFlag(), new ArchiveTestBase.Sink());
        Assert.True(Directory.Exists(Path.Combine(scene.H.ExtraDesktopData("omair"), "Cache")));
        Assert.False(Directory.Exists(Path.Combine(scene.H.ExtraDesktopData("philip"), "Cache")));   // the others were cleaned
        Assert.Contains(L.F("Close Claude ({0}) first", "omair"), r.Errors);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task App_start_purges_quarantine_older_than_seven_days_and_logs_it()
    {
        using var h = FakeHome.ThisPc();
        var now = CleanupScene.Now;
        var s = AppServices.Create(h.Roots, new FakePlatform(), () => now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        var d = new Cpm.Core.Claude.ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var g = s.Guard(d, s.ShortcutTarget().Exe);
        h.Write(Path.Combine(h.Roots.Desktop, "Claude-a-OldBackup-1", "x.txt"), "x");
        h.Write(Path.Combine(h.Roots.Desktop, "Claude-b-OldBackup-2", "x.txt"), "x");
        var old = new Quarantine(s.Paths, g, clock: () => now.AddDays(-10)).Move(Path.Combine(h.Roots.Desktop, "Claude-a-OldBackup-1"), "a", GuardIntent.Clean);
        var recent = new Quarantine(s.Paths, g, clock: () => now.AddDays(-1)).Move(Path.Combine(h.Roots.Desktop, "Claude-b-OldBackup-2"), "b", GuardIntent.Clean);

        var main = new MainViewModel(s);
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        Assert.False(Directory.Exists(Path.GetDirectoryName(old.StoredPath)));
        Assert.True(Directory.Exists(recent.StoredPath));
        Assert.Single(File.ReadAllLines(s.Paths.ActivityLogFile), l => l.Contains("purge quarantine", StringComparison.Ordinal));
    }

    [Fact, Trait("Windows", "1")]
    public void Locked_log_is_skipped_and_counted()
    {
        using var scene = new CleanupScene();
        var logs = Path.Combine(scene.H.LocalCache("Local"), "Claude", "logs");
        var locked = Path.Combine(logs, "renderer.log");
        File.WriteAllText(locked, "in use");
        CleanupScene.Old(locked, 10);
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(new[] { CleanupCatalog.Get("old-logs") }, d, NoDays, new CancelFlag());
        OpCounter r;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = engine.Clean(all, null, new CancelFlag(), new ArchiveTestBase.Sink());
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(Path.Combine(logs, "main.log")));
        Assert.Equal(1, r.Failed);
        Assert.Equal(1, r.Ok);
    }

    [Fact, Trait("Windows", "1")]
    public void Junction_canary_survives_every_item()
    {
        using var scene = new CleanupScene();
        var canary = Path.Combine(scene.H.Roots.Home, "canary");
        Directory.CreateDirectory(canary);
        File.WriteAllText(Path.Combine(canary, "keep.txt"), "keep");
        // A link inside every kind of place an item takes whole.
        Junction.Create(Path.Combine(scene.H.MainDesktopData, "Cache", "link"), canary);
        Junction.Create(Path.Combine(scene.H.Roots.Temp, "claude", "old-run", "link"), canary);
        CleanupScene.Old(Path.Combine(scene.H.Roots.Temp, "claude", "old-run"), 5);
        Junction.Create(Path.Combine(scene.OldFolder, "link"), canary);
        CleanupScene.Old(scene.OldFolder, 120);
        Junction.Create(Path.Combine(scene.H.Roots.Desktop, "Claude-omair-OldBackup-20250101", "link"), canary);
        Junction.Create(Path.Combine(scene.S.Paths.QuarantineDir, "20261120-000000-abc123", "link"), canary);
        Junction.Create(Path.Combine(scene.H.MainConfig, "file-history", "s-old", "link"), canary);
        CleanupScene.Old(Path.Combine(scene.H.MainConfig, "file-history", "s-old"), 40);
        Junction.Create(Path.Combine(scene.H.MainDesktopData, "claude-code", "2.1.300", "link"), canary);

        var d = scene.Discover();
        var engine = scene.Engine(d);
        var all = engine.Measure(CleanupCatalog.Items, d, NoDays, new CancelFlag());
        engine.Clean(all.Where(m => m.GatedReason == null).ToList(), null, new CancelFlag(), new ArchiveTestBase.Sink());
        // What went to quarantine is deleted for good later too: the link must not take the canary then either.
        new Quarantine(scene.S.Paths, scene.S.Guard(d, scene.S.ShortcutTarget().Exe), clock: () => CleanupScene.Now.AddDays(30)).PurgeOlderThan(TimeSpan.FromDays(7));
        Assert.True(File.Exists(Path.Combine(canary, "keep.txt")));
        // Every item with a link in it did run.
        foreach (var gone in new[]
        {
            Path.Combine(scene.H.MainDesktopData, "Cache"), Path.Combine(scene.H.Roots.Temp, "claude", "old-run"), scene.OldFolder,
            Path.Combine(scene.H.Roots.Desktop, "Claude-omair-OldBackup-20250101"), Path.Combine(scene.S.Paths.QuarantineDir, "20261120-000000-abc123"),
            Path.Combine(scene.H.MainConfig, "file-history", "s-old"), Path.Combine(scene.H.MainDesktopData, "claude-code", "2.1.300"),
        })
            Assert.False(Directory.Exists(gone), gone);
    }

    [Fact]
    public void Clean_writes_one_history_line_per_item()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        var items = new[] { CleanupCatalog.Get("desktop-caches"), CleanupCatalog.Get("temp-claude"), CleanupCatalog.Get("partial-downloads") };
        var all = engine.Measure(items, d, NoDays, new CancelFlag());
        Assert.Equal(3, all.Count(m => m.Item.Id == "desktop-caches"));   // main, omair, philip
        engine.Clean(all, null, new CancelFlag(), new ArchiveTestBase.Sink());
        var lines = File.ReadAllLines(scene.S.Paths.ActivityLogFile).Where(l => l.Contains("  clean  ", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Single(lines, l => l.Contains("desktop-caches (main, omair, philip)", StringComparison.Ordinal));
    }
}
