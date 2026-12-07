// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;

namespace Cpm.App.Controls;

/// <summary>
/// Cards in rows that fill the width: as many columns as fit at <see cref="MinItemWidth"/>, all the same width, and each
/// row as tall as its tallest card. Four profile cards share a maximized window's row; at 960 px three fit.
/// </summary>
public sealed class CardsPanel : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty = AvaloniaProperty.Register<CardsPanel, double>(nameof(MinItemWidth), 280);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<CardsPanel, double>(nameof(Spacing), 12);

    static CardsPanel() => AffectsMeasure<CardsPanel>(MinItemWidthProperty, SpacingProperty);

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private List<Control> Visible() => Children.Where(c => c.IsVisible).ToList();

    private int Columns(double width, int count) =>
        double.IsInfinity(width) ? Math.Max(1, count) : Math.Max(1, (int)((width + Spacing) / (MinItemWidth + Spacing)));

    private double ItemWidth(double width, int columns) =>
        double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - Spacing * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size available)
    {
        var items = Visible();
        var columns = Columns(available.Width, items.Count);
        var w = ItemWidth(available.Width, columns);
        double height = 0;
        for (var start = 0; start < items.Count; start += columns)
        {
            double row = 0;
            foreach (var c in items.Skip(start).Take(columns))
            {
                c.Measure(new Size(w, double.PositiveInfinity));
                row = Math.Max(row, c.DesiredSize.Height);
            }
            height += (start > 0 ? Spacing : 0) + row;
        }
        var width = double.IsInfinity(available.Width) ? columns * w + (columns - 1) * Spacing : available.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = Visible();
        var columns = Columns(finalSize.Width, items.Count);
        var w = ItemWidth(finalSize.Width, columns);
        double y = 0;
        for (var start = 0; start < items.Count; start += columns)
        {
            var row = items.Skip(start).Take(columns).ToList();
            var h = row.Max(c => c.DesiredSize.Height);
            for (var k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (w + Spacing), y, w, h));
            y += h + Spacing;
        }
        return finalSize;
    }
}
