// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Services;
using SkiaSharp;

namespace Cpm.App.TestHooks;

/// <summary>
/// The app icon, drawn in code: a rounded blue square with three overlapping profile avatars, the one in front in a warm
/// clay orange as a nod to Claude. Our own design: it never uses Claude's logo, which is Anthropic's trademark, so the
/// app never looks official. "--make-icon &lt;dir&gt;" writes app.ico (16, 24, 32, 48 and
/// 256 px, PNG entries), app.icns (the Mac icon, 16 to 1024 px) and app-1024.png (the website favicon's source).
/// </summary>
public static class AppIcon
{
    private static readonly int[] IcoSizes = { 16, 24, 32, 48, 256 };

    public static void Write(string dir)
    {
        Directory.CreateDirectory(dir);
        IcoFile.Write(Path.Combine(dir, "app.ico"), IcoSizes, IcoSizes.Select(Render).ToArray());
        File.WriteAllBytes(Path.Combine(dir, "app-1024.png"), Render(1024));
        IcnsFile.Write(Path.Combine(dir, "app.icns"), Render);   // the Mac app's icon
    }

    /// <summary>The icon as a PNG of the given side.</summary>
    public static byte[] Render(int size)
    {
        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        float s = size, m = Math.Max(0.5f, s * 0.03f), radius = s * 0.22f;

        using (var bg = new SKPaint { IsAntialias = true })
        {
            bg.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(s, s),
                new[] { SKColor.Parse("#3B82F6"), SKColor.Parse("#1D4ED8") }, SKShaderTileMode.Clamp);
            c.DrawRoundRect(new SKRect(m, m, s - m, s - m), radius, radius, bg);
        }

        // Three profiles side by side: white and green avatars behind, the clay orange one in front, each with a person.
        // The front one keeps its person down to 16 px, so the taskbar icon still reads as people.
        Avatar(c, s, 0.25f, 0.56f, 0.175f, "#FFFFFF", "#2563EB", 24);
        Avatar(c, s, 0.75f, 0.56f, 0.175f, "#34D399", "#FFFFFF", 24);
        Avatar(c, s, 0.50f, 0.50f, 0.225f, "#D97757", "#FFFFFF", 16);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // A filled circle with a head-and-shoulders figure, ringed in the background blue so overlaps stay readable.
    private static void Avatar(SKCanvas c, float s, float x, float y, float r, string fill, string figure, int figureFrom)
    {
        float cx = x * s, cy = y * s, rr = r * s;
        using (var edge = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#2A63E6") })
            c.DrawCircle(cx, cy, rr + Math.Max(0.6f, s * 0.025f), edge);
        using (var body = new SKPaint { IsAntialias = true, Color = SKColor.Parse(fill) })
            c.DrawCircle(cx, cy, rr, body);
        if (s < figureFrom) return;   // too small for the figure to read
        c.Save();
        using (var clip = new SKPath())
        {
            clip.AddCircle(cx, cy, rr);
            c.ClipPath(clip, SKClipOperation.Intersect, true);
        }
        using (var p = new SKPaint { IsAntialias = true, Color = SKColor.Parse(figure) })
        {
            c.DrawCircle(cx, cy - rr * 0.22f, rr * 0.30f, p);
            c.DrawOval(new SKRect(cx - rr * 0.58f, cy + rr * 0.22f, cx + rr * 0.58f, cy + rr * 1.15f), p);
        }
        c.Restore();
    }
}
