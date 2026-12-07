// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Services;
using Cpm.App.TestHooks;
using Cpm.Core.Claude;
using Xunit;

namespace Cpm.Tests.App;

public class ProfileIconsTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "cpm-picons-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    private static int[] Widths(byte[] ico) =>
        Enumerable.Range(0, BitConverter.ToUInt16(ico, 4)).Select(i => ico[6 + i * 16] == 0 ? 256 : ico[6 + i * 16]).ToArray();

    [Fact]
    public void Icon_has_five_sizes_and_initials()
    {
        var icons = new ProfileIcons(dir, claudeLogoPng: null);
        var path = icons.Make("omair", "omair", "#7C3AED");
        Assert.Equal(Path.Combine(dir, "omair.ico"), path);
        var ico = File.ReadAllBytes(path);
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        Assert.Equal(new[] { 16, 24, 32, 48, 256 }, Widths(ico));
        Assert.Equal("O", Initials.Of("omair"));
        Assert.Equal("LK", Initials.Of("Lina Khoury"));
        Assert.Equal("أ", Initials.Of("أحمد"));

        // The plain circle is the profile colour; the corner stays transparent.
        var png = ProfileIcons.Render(256, "LK", "#7C3AED", logo: null);
        using var bmp = SkiaSharp.SKBitmap.Decode(png);
        Assert.Equal(0, bmp.GetPixel(2, 2).Alpha);
        var centreRing = bmp.GetPixel(128, 6);
        Assert.Equal(SkiaSharp.SKColor.Parse("#7C3AED"), centreRing.WithAlpha(255));
    }

    [Fact]
    public void Icon_uses_the_claude_logo_when_it_can_read_it()
    {
        Directory.CreateDirectory(dir);
        var logo = Path.Combine(dir, "Square44x44Logo.targetsize-256.png");
        File.WriteAllBytes(logo, AppIcon.Render(256));
        var withLogo = new ProfileIcons(dir, logo).Make("work", "Work", "#15803D");
        var without = new ProfileIcons(Path.Combine(dir, "plain"), null).Make("work", "Work", "#15803D");
        Assert.NotEqual(File.ReadAllBytes(withLogo), File.ReadAllBytes(without));

        // An unreadable logo falls back to the plain circle instead of failing.
        File.WriteAllText(logo, "not a png");
        var fallback = new ProfileIcons(Path.Combine(dir, "fb"), logo).Make("work", "Work", "#15803D");
        Assert.Equal(File.ReadAllBytes(without), File.ReadAllBytes(fallback));
    }

    [Fact]
    public void Icon_file_name_is_safe_for_any_id()
    {
        var icons = new ProfileIcons(dir, null);
        var path = icons.Make("أحمد", "أحمد", "#2563EB");
        Assert.True(File.Exists(path));
        Assert.Equal(dir, Path.GetDirectoryName(path));
    }

    [Fact]
    public void Finds_the_claude_logo_in_the_package_assets()
    {
        var pkg = Path.Combine(dir, "pkg");
        Directory.CreateDirectory(Path.Combine(pkg, "assets"));
        File.WriteAllBytes(Path.Combine(pkg, "assets", "Square44x44Logo.scale-100.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(pkg, "assets", "Square44x44Logo.targetsize-256.png"), new byte[] { 1, 2, 3 });
        Assert.EndsWith("Square44x44Logo.targetsize-256.png", ProfileIcons.FindClaudeLogo(pkg));
        Assert.Null(ProfileIcons.FindClaudeLogo(Path.Combine(dir, "missing")));
        Assert.Null(ProfileIcons.FindClaudeLogo(null));
    }
}
