// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using SkiaSharp;

namespace Cpm.App.Services;

/// <summary>
/// A profile's shortcut icon (16, 24, 32, 48 and 256 px): a ring in the profile colour around Claude's logo, read from
/// the user's own Claude install when readable, with an initials badge; without the logo, a disc in the profile colour
/// with the initials. The logo is only read from this PC, never shipped with the app.
/// </summary>
public sealed class ProfileIcons : IIconMaker
{
    private static readonly int[] Sizes = { 16, 24, 32, 48, 256 };
    private readonly string _dir;
    private readonly string? _logo;

    public ProfileIcons(string iconsDir, string? claudeLogoPng)
    {
        _dir = iconsDir;
        _logo = claudeLogoPng;
    }

    public string Make(string id, string displayName, string colorHex)
    {
        Directory.CreateDirectory(_dir);
        using var logo = LoadLogo(_logo);
        var initials = Initials.Of(displayName);
        var pngs = Sizes.Select(s => Render(s, initials, colorHex, logo)).ToArray();
        var path = PathFor(_dir, id);
        IcoFile.Write(path, Sizes, pngs);
        return path;
    }

    /// <summary>The Claude logo in the package's assets folder (the 256 px one when there is one), or null.</summary>
    public static string? FindClaudeLogo(string? packageInstallDir)
    {
        if (packageInstallDir == null) return null;
        try
        {
            var assets = Path.Combine(packageInstallDir, "assets");
            if (!Directory.Exists(assets)) return null;
            var files = Directory.GetFiles(assets, "Square44x44Logo*.png");
            return files.FirstOrDefault(f => f.Contains("targetsize-256_altform-unplated", StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(f => f.Contains("targetsize-256", StringComparison.OrdinalIgnoreCase))
                ?? files.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>One icon image as a PNG.</summary>
    public static byte[] Render(int size, string initials, string colorHex, SKBitmap? logo)
    {
        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        var colour = SKColor.TryParse(colorHex, out var parsed) ? parsed : SKColor.Parse("#2563EB");
        float s = size, cx = s / 2, cy = s / 2;
        var margin = Math.Max(0.5f, s * 0.01f);
        var ring = Math.Max(1.5f, s * 0.08f);
        var outer = s / 2 - margin;
        var inner = outer - ring - Math.Max(0.5f, s * 0.02f);

        if (logo != null)
        {
            using (var back = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#F5F4EF") })
                c.DrawCircle(cx, cy, inner, back);
            c.Save();
            using (var clip = new SKPath())
            {
                clip.AddCircle(cx, cy, inner);
                c.ClipPath(clip, SKClipOperation.Intersect, true);
            }
            var box = inner * 2.1f;   // the logo tile fills the circle; its corners are clipped away
            using (var img = SKImage.FromBitmap(logo))
                c.DrawImage(img, new SKRect(cx - box / 2, cy - box / 2, cx + box / 2, cy + box / 2), new SKSamplingOptions(SKCubicResampler.Mitchell));
            c.Restore();
        }
        else
        {
            using var disc = new SKPaint { IsAntialias = true, Color = colour };
            c.DrawCircle(cx, cy, inner, disc);
            if (size >= 16) Letters(c, initials, cx, cy, inner * (initials.Length > 1 ? 0.78f : 0.95f), SKColors.White);
        }

        using (var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = ring, Color = colour })
            c.DrawCircle(cx, cy, outer - ring / 2, p);

        // With the logo, the initials sit on a badge at the bottom right.
        if (logo != null && size >= 32)
        {
            var r = s * 0.24f;
            float bx = s - r - margin, by = s - r - margin;
            using (var edge = new SKPaint { IsAntialias = true, Color = SKColors.White })
                c.DrawCircle(bx, by, r + Math.Max(1f, s * 0.02f), edge);
            using (var badge = new SKPaint { IsAntialias = true, Color = colour })
                c.DrawCircle(bx, by, r, badge);
            Letters(c, initials, bx, by, r * (initials.Length > 1 ? 0.95f : 1.15f), SKColors.White);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Letters(SKCanvas c, string text, float cx, float cy, float height, SKColor colour)
    {
        var typeface = SKTypeface.FromFamilyName(OperatingSystem.IsWindows() ? "Segoe UI" : "Helvetica Neue", SKFontStyle.Bold);
        var cp = char.ConvertToUtf32(text, 0);
        if (typeface == null || !typeface.ContainsGlyph(cp))
            typeface = SKFontManager.Default.MatchCharacter(cp) ?? SKTypeface.Default;
        using var font = new SKFont(typeface, height);
        using var paint = new SKPaint { IsAntialias = true, Color = colour };
        font.MeasureText(text, out var bounds, paint);
        c.DrawText(text, cx - bounds.MidX, cy - bounds.MidY, font, paint);
    }

    private static SKBitmap? LoadLogo(string? path)
    {
        if (path == null) return null;
        try { return File.Exists(path) ? SKBitmap.Decode(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Where a profile's icon is kept.</summary>
    public static string PathFor(string iconsDir, string id) => Path.Combine(iconsDir, SafeName(id) + ".ico");

    private static string SafeName(string id)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(@"<>:""/\|?*").ToHashSet();
        var name = new string(id.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? "profile" : name;
    }
}
