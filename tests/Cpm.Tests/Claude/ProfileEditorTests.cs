// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class ProfileEditorTests : IDisposable
{
    private sealed class FakeIcons : IIconMaker
    {
        private readonly string _dir;
        public FakeIcons(string dir) => _dir = dir;
        public List<(string Id, string Name, string Color)> Made { get; } = new();

        public string Make(string id, string displayName, string colorHex)
        {
            Made.Add((id, displayName, colorHex));
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, id + ".ico");
            File.WriteAllText(path, displayName + colorHex);
            return path;
        }
    }

    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;
    private readonly ProfileRegistry reg;
    private readonly FakeIcons icons;
    private readonly string appExe;

    public ProfileEditorTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        reg = new ProfileRegistry(app.RegistryFile);
        icons = new FakeIcons(app.IconsDir);
        appExe = Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");
    }

    public void Dispose() => h.Dispose();

    private PathGuard Guard() =>
        PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, appExe, l => platform.ReadShortcut(l)?.Target);

    private Profile Omair() => new ProfileDiscovery(h.Roots, platform, reg).Discover().Profiles.Single(p => p.Id == "omair");

    private ProfileEditor Editor() => new(reg, platform, h.Roots, Guard(), icons, appExe);

    [Fact]
    public void Rename_renames_shortcuts_not_folders()
    {
        Shortcuts.Create(Omair(), appExe, Path.Combine(app.IconsDir, "omair.ico"), desktop: true, startMenu: true, h.Roots, platform, Guard());
        var omair = Omair();
        Assert.Equal(2, omair.Shortcuts.Count);

        Editor().Rename(omair, "Omair Work");

        Assert.False(File.Exists(Path.Combine(h.Roots.Desktop, "Claude omair.lnk")));
        var desk = platform.Shortcuts[Path.Combine(h.Roots.Desktop, "Claude Omair Work.lnk")];
        Assert.Equal("--launch omair", desk.Arguments);
        Assert.True(File.Exists(Path.Combine(h.Roots.StartMenuPrograms, "Claude Profiles", "Claude Omair Work.lnk")));
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
        Assert.True(Directory.Exists(h.ExtraConfig("omair")));
        Assert.Equal("Omair Work", reg.Find("omair")!.DisplayName);
        Assert.Equal("Omair Work", Omair().DisplayName);
        Assert.Contains(icons.Made, m => m.Name == "Omair Work");   // the initials change, so the icon is drawn again
    }

    [Fact]
    public void Rename_without_shortcuts_makes_none()
    {
        Editor().Rename(Omair(), "Omair Work");
        Assert.Empty(platform.Shortcuts);
        Assert.Equal("Omair Work", reg.Find("omair")!.DisplayName);
    }

    [Fact]
    public void Rename_refuses_bad_names()
    {
        Assert.Throws<ArgumentException>(() => Editor().Rename(Omair(), "bad/name"));
        Assert.Null(reg.Find("omair"));
    }

    [Fact]
    public void Colour_and_notes_go_to_the_registry_and_the_icon()
    {
        Shortcuts.Create(Omair(), appExe, Path.Combine(app.IconsDir, "omair.ico"), desktop: true, startMenu: false, h.Roots, platform, Guard());
        var e = Editor();
        e.SetColor(Omair(), "#15803D");
        e.SetNotes(Omair(), "client work only");
        var saved = reg.Find("omair")!;
        Assert.Equal("#15803D", saved.Color);
        Assert.Equal("client work only", saved.Notes);
        Assert.Contains(icons.Made, m => m.Color == "#15803D");
        Assert.True(File.Exists(Path.Combine(h.Roots.Desktop, "Claude omair.lnk")));
        Assert.Throws<ArgumentException>(() => e.SetColor(Omair(), "red"));
    }
}
