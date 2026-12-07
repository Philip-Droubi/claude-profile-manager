// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Safety;

public class QuarantineTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly AppPaths app;
    private readonly PathGuard g;
    private DateTime now = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

    public QuarantineTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        g = PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"));
    }

    public void Dispose() => h.Dispose();

    private Quarantine New(Func<string, string>? volumeOf = null) => new(app, g, volumeOf, () => now);

    private static string HashTree(string dir) => string.Join("|",
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => Path.GetRelativePath(dir, f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    [Fact]
    public void Quarantine_move_then_undo_is_byte_identical()
    {
        var dir = h.ExtraDesktopData("omair");
        var before = HashTree(dir);
        var q = New();
        var e = q.Move(dir, "omair desktop data", GuardIntent.DeleteProfile);
        Assert.False(Directory.Exists(dir));
        Assert.StartsWith(app.QuarantineDir, e.StoredPath);
        Assert.True(e.Bytes > 0);
        Assert.Single(New().List());
        q.Undo(e);
        Assert.Equal(before, HashTree(dir));
        Assert.Empty(New().List());
    }

    [Fact]
    public void User_backup_on_another_volume_can_be_restored()
    {
        var original = Path.Combine(h.Roots.Home, "backups", "test.cpm");
        h.Write(original, "archive");
        g.AllowForClean(Path.GetDirectoryName(original)!, new[] { "*.cpm" });
        var q = New(p => p == original ? "external" : "local");
        var entry = q.Move(original, "test", GuardIntent.Clean, allowBackupFileCopy: true);
        Assert.False(File.Exists(original));
        Assert.Equal("archive", File.ReadAllText(entry.StoredPath));
        q.Undo(entry);
        Assert.Equal("archive", File.ReadAllText(original));
    }

    [Fact]
    public void Purge_removes_only_entries_older_than_seven_days()
    {
        var q = New();
        var old = q.Move(h.ExtraDesktopData("philip"), "philip", GuardIntent.DeleteProfile);
        now = now.AddDays(5);
        var recent = q.Move(h.ExtraConfig("omair"), "omair config", GuardIntent.DeleteProfile);
        now = now.AddDays(3);   // old is 8 days old, recent is 3
        Assert.Equal(1, q.PurgeOlderThan(TimeSpan.FromDays(7)));
        Assert.False(Directory.Exists(old.StoredPath));
        Assert.True(Directory.Exists(recent.StoredPath));
        Assert.Equal(recent.Id, Assert.Single(q.List()).Id);
    }

    [Fact]
    public void Quarantine_refuses_a_path_the_guard_refuses()
    {
        Assert.Throws<GuardRefusedException>(() => New().Move(h.MainDesktopData, "main", GuardIntent.DeleteProfile));
        Assert.True(Directory.Exists(h.MainDesktopData));
    }

    [Fact]
    public void Quarantine_across_volumes_throws_volume_exception()
    {
        var src = h.ExtraDesktopData("omair");
        var q = New(p => p.StartsWith(src, StringComparison.OrdinalIgnoreCase) ? "X:\\" : Path.GetPathRoot(p)!);
        Assert.Throws<QuarantineVolumeException>(() => q.Move(src, "omair", GuardIntent.DeleteProfile));
        Assert.True(Directory.Exists(src));
    }
}
