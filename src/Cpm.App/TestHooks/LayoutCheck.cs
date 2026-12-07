// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;

namespace Cpm.App.TestHooks;

/// <summary>
/// Finds text that does not fit: a visible TextBlock whose text is trimmed, wider or taller than its own box, or cut
/// by a clipping parent (the window included). Inside a scroll area the text must still fit its own box, but the
/// scroll viewport may cut it, since it can be scrolled to. Used by the snapshot tests and "--snapshot … --layoutcheck".
/// </summary>
public static class LayoutCheck
{
    private const double Slack = 0.5;

    public static IReadOnlyList<string> Run(Visual root)
    {
        var problems = new List<string>();
        foreach (var tb in root.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!tb.IsEffectivelyVisible || string.IsNullOrEmpty(tb.Text)) continue;
            var layout = tb.TextLayout;
            var box = tb.Bounds.Size.Deflate(tb.Padding);
            if (layout.TextLines.Any(line => line.HasCollapsed))
                problems.Add(Describe(tb, "is trimmed", layout.Width, layout.Height, box));
            else if (layout.Width > box.Width + Slack || layout.Height > box.Height + Slack)
                problems.Add(Describe(tb, "does not fit its box", layout.Width, layout.Height, box));
            else if (ClippedBy(tb, root) is { } clip)
                problems.Add(Describe(tb, "is cut by " + clip, layout.Width, layout.Height, box));
        }
        return problems;
    }

    // The first parent that clips (ClipToBounds, or the root itself) and does not hold the whole text box. The walk
    // stops at a scroll viewport: what it cuts can be scrolled into view.
    private static string? ClippedBy(TextBlock tb, Visual root)
    {
        var rect = InRoot(tb, new Rect(tb.Bounds.Size), root);
        if (rect == null) return null;
        for (var p = tb.GetVisualParent(); p != null; p = p.GetVisualParent())
        {
            if (p is ScrollContentPresenter) return null;
            if (p != root && !p.ClipToBounds) continue;
            var outer = InRoot(p, new Rect(p.Bounds.Size), root);
            if (outer is { } o && !Holds(o, rect.Value)) return p == root ? "the window" : p.GetType().Name;
            if (p == root) break;
        }
        return null;
    }

    private static Rect? InRoot(Visual v, Rect r, Visual root)
    {
        var m = v.TransformToVisual(root);
        return m is { } matrix ? r.TransformToAABB(matrix) : null;
    }

    private static bool Holds(Rect outer, Rect inner) =>
        inner.X >= outer.X - Slack && inner.Y >= outer.Y - Slack &&
        inner.Right <= outer.Right + Slack && inner.Bottom <= outer.Bottom + Slack;

    private static string Describe(TextBlock tb, string what, double w, double h, Size box)
    {
        var text = tb.Text!.Replace("\n", " ");
        if (text.Length > 60) text = text[..57] + "...";
        var name = string.IsNullOrEmpty(tb.Name) ? "" : " " + tb.Name;
        return FormattableString.Invariant($"TextBlock{name} \"{text}\" {what}: text {w:F0}x{h:F0}, box {box.Width:F0}x{box.Height:F0}");
    }
}
