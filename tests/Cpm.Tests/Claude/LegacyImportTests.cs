// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class LegacyImportTests : IDisposable
{
    private sealed class FakeIcons : IIconMaker
    {
        private readonly string _dir;
        public FakeIcons(string dir) => _dir = dir;

        public string Make(string id, string displayName, string colorHex)
        {
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, id + ".ico");
            File.WriteAllText(path, "icon");
            return path;
        }
    }

    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;
    private readonly ProfileRegistry reg;
    private readonly string appExe;

    public LegacyImportTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        reg = new ProfileRegistry(app.RegistryFile);
        appExe = Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");
    }

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() => new ProfileDiscovery(h.Roots, platform, reg).Discover();

    private PathGuard Guard() =>
        PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, appExe, l => platform.ReadShortcut(l)?.Target);

    [Fact]
    public void ThisPc_plan_lists_omair_and_philip_with_launcher_found_and_shortcut_missing()
    {
        var rows = LegacyImport.Plan(Discover());
        Assert.Equal(new[] { "omair", "philip" }, rows.Select(r => r.Profile.Id));
        foreach (var r in rows)
        {
            Assert.True(r.DesktopFound);
            Assert.True(r.ConfigFound);
            Assert.NotNull(r.OldLauncher);
            Assert.Equal(LauncherKind.OldVbs, r.OldLauncher!.Kind);
            Assert.True(r.ShortcutMissing);
            Assert.True(r.MakeShortcut);
        }
    }

    [Fact]
    public void Registered_profiles_are_not_planned_again()
    {
        reg.Upsert(new RegisteredProfile("omair", "omair", null, null, DateTime.UtcNow, null, null, null));
        Assert.Equal(new[] { "philip" }, LegacyImport.Plan(Discover()).Select(r => r.Profile.Id));
    }

    [Fact]
    public void Apply_registers_and_creates_shortcuts_without_touching_data()
    {
        var root = Path.GetDirectoryName(h.Roots.Home)!;
        bool IsProfileData(KeyValuePair<string, string> kv) =>
            !kv.Key.StartsWith(Path.GetRelativePath(root, app.DataDir), StringComparison.OrdinalIgnoreCase) &&
            !kv.Key.StartsWith(Path.GetRelativePath(root, h.Roots.Desktop), StringComparison.OrdinalIgnoreCase) &&
            !kv.Key.StartsWith(Path.GetRelativePath(root, h.Roots.StartMenuPrograms), StringComparison.OrdinalIgnoreCase);
        var before = HashTree(root).Where(IsProfileData).ToList();

        var rows = LegacyImport.Plan(Discover());
        LegacyImport.Apply(rows, appExe, h.Roots, platform, reg, new FakeIcons(app.IconsDir), Guard());

        Assert.Equal(before, HashTree(root).Where(IsProfileData).ToList());
        Assert.NotNull(reg.Find("omair"));
        Assert.NotNull(reg.Find("philip"));
        Assert.Equal(ProfileColors.Default("omair"), reg.Find("omair")!.Color);
        Assert.Equal("--launch omair", platform.Shortcuts[Path.Combine(h.Roots.Desktop, "Claude omair.lnk")].Arguments);
        Assert.Equal("--launch philip", platform.Shortcuts[Path.Combine(h.Roots.StartMenuPrograms, "Claude Profiles", "Claude philip.lnk")].Arguments);
        // The old launchers stay until the user removes them in Clean up.
        Assert.All(rows, r => Assert.True(File.Exists(r.OldLauncher!.Path)));
    }

    [Fact]
    public void Apply_without_shortcut_only_registers()
    {
        var rows = LegacyImport.Plan(Discover()).Select(r => r with { MakeShortcut = false }).ToList();
        LegacyImport.Apply(rows, appExe, h.Roots, platform, reg, new FakeIcons(app.IconsDir), Guard());
        Assert.Empty(platform.Shortcuts);
        Assert.NotNull(reg.Find("omair"));
    }

    [Fact]
    public void Apply_leaves_an_old_shortcut_with_the_same_name_alone()
    {
        var old = Path.Combine(h.Roots.Desktop, "Claude omair.lnk");
        platform.CreateShortcut(new ShortcutSpec(old, @"C:\Windows\System32\wscript.exe", "\"x.vbs\"", "", "", ""));
        var rows = LegacyImport.Plan(Discover());
        LegacyImport.Apply(rows, appExe, h.Roots, platform, reg, new FakeIcons(app.IconsDir), Guard());
        Assert.Equal(@"C:\Windows\System32\wscript.exe", platform.Shortcuts[old].Target);
        Assert.Equal("--launch omair", platform.Shortcuts[Path.Combine(h.Roots.StartMenuPrograms, "Claude Profiles", "Claude omair.lnk")].Arguments);
    }

    [Fact]
    public void Broken_old_launchers_are_not_imported_as_profiles()
    {
        var d = Discover();
        Assert.Contains(d.Profiles.SelectMany(p => p.Launchers).Concat(d.OrphanLaunchers), l => l.Broken);
        var rows = LegacyImport.Plan(d);
        Assert.DoesNotContain(rows, r => r.Profile.Id.Equals("work", StringComparison.OrdinalIgnoreCase));
        Assert.All(rows, r => Assert.False(r.OldLauncher?.Broken ?? false));
    }

    [Fact]
    public void Backup_folder_suggests_largest_non_system_drive()
    {
        var drives = new[]
        {
            new DriveFact(@"C:\", 50L << 30, DriveType.Fixed, "NTFS"),
            new DriveFact(@"D:\", 200L << 30, DriveType.Fixed, "NTFS"),
            new DriveFact(@"E:\", 900L << 30, DriveType.Removable, "exFAT"),
            new DriveFact(@"F:\", 100L << 30, DriveType.Fixed, "NTFS"),
            new DriveFact(@"Z:\", 4000L << 30, DriveType.Network, "NTFS"),
        };
        Assert.Equal(@"D:\Claude Backups", BackupFolderSuggestion.Suggest(drives, @"C:\"));
        Assert.Equal(@"C:\Claude Backups", BackupFolderSuggestion.Suggest(new[] { drives[0] }, @"C:\"));
        // A nearly full second drive is not suggested.
        Assert.Equal(@"C:\Claude Backups",
            BackupFolderSuggestion.Suggest(new[] { drives[0], new DriveFact(@"D:\", 1L << 30, DriveType.Fixed, "NTFS") }, @"C:\"));
    }

    private static Dictionary<string, string> HashTree(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToDictionary(f => Path.GetRelativePath(root, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
}
