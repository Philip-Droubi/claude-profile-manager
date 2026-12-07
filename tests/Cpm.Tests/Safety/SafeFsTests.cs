// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Safety;

public class SafeFsTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly PathGuard g;
    private readonly string canaryDir;
    private readonly string canaryFile;

    public SafeFsTests()
    {
        var app = new AppPaths(h.Roots, OsKind.Windows);
        g = PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"));
        canaryDir = Path.Combine(h.Roots.Temp, "canary");
        canaryFile = Path.Combine(canaryDir, "keep-me.txt");
        Directory.CreateDirectory(canaryDir);
        File.WriteAllText(canaryFile, new string('k', 10_000));
    }

    public void Dispose() => h.Dispose();

    [Fact, Trait("Windows", "1")]
    public void Remove_tree_deletes_junction_as_link_only()
    {
        var profileDir = h.ExtraDesktopData("omair");
        Junction.Create(Path.Combine(profileDir, "linked"), canaryDir);
        var result = SafeFs.RemoveTree(profileDir, g, GuardIntent.DeleteProfile);
        Assert.Equal(0, result.Failed);
        Assert.False(Directory.Exists(profileDir));
        Assert.True(File.Exists(canaryFile));
    }

    [Fact, Trait("Windows", "1")]
    public void Size_of_does_not_follow_junctions()
    {
        var dir = Path.Combine(h.Roots.Temp, "sized");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.bin"), new string('a', 1000));
        Junction.Create(Path.Combine(dir, "link"), canaryDir);
        Assert.Equal(1000, SafeFs.SizeOf(dir, new CancelFlag()));
    }

    [Fact]
    public void Remove_tree_clears_read_only()
    {
        var profileDir = h.ExtraDesktopData("philip");
        var ro = Path.Combine(profileDir, "readonly.txt");
        File.WriteAllText(ro, "x");
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        var result = SafeFs.RemoveTree(profileDir, g, GuardIntent.DeleteProfile);
        Assert.Equal(0, result.Failed);
        Assert.False(Directory.Exists(profileDir));
    }

    [Fact]
    public void Remove_tree_refused_by_guard_changes_nothing()
    {
        var result = SafeFs.RemoveTree(h.MainDesktopData, g, GuardIntent.DeleteProfile);
        Assert.Equal(1, result.Failed);
        Assert.True(File.Exists(Path.Combine(h.MainDesktopData, "Local State")));
    }

    [Fact]
    public void Open_shared_lets_another_writer_append_and_rename()
    {
        var file = Path.Combine(h.Roots.Temp, "live.jsonl");
        File.WriteAllText(file, "{\"a\":1}\n");
        using (var reader = SafeFs.OpenShared(file))
        {
            using (var writer = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                writer.Write("{\"b\":2}\n"u8);
            var renamed = file + ".moved";
            File.Move(file, renamed);
            Assert.True(File.Exists(renamed));
            Assert.Equal((byte)'{', (byte)reader.ReadByte());
        }
    }
}
