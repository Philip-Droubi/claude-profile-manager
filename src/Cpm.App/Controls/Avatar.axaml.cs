// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Cpm.App.Controls;

public partial class Avatar : UserControl
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<Avatar, string?>(nameof(Text));
    public static readonly StyledProperty<string?> ColorHexProperty = AvaloniaProperty.Register<Avatar, string?>(nameof(ColorHex));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Avatar, double>(nameof(Size), 44);

    public Avatar()
    {
        InitializeComponent();
        Apply();
    }

    /// <summary>The initials.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>The profile colour, "#RRGGBB".</summary>
    public string? ColorHex { get => GetValue(ColorHexProperty); set => SetValue(ColorHexProperty, value); }

    /// <summary>The outer diameter in pixels.</summary>
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == ColorHexProperty || change.Property == SizeProperty) Apply();
    }

    private void Apply()
    {
        var brush = new SolidColorBrush(Color.TryParse(ColorHex, out var c) ? c : Color.Parse("#2563EB"));
        Ring.Width = Ring.Height = Size;
        Ring.CornerRadius = new CornerRadius(Size / 2);
        Ring.BorderBrush = brush;
        Disc.CornerRadius = new CornerRadius(Size / 2);
        Disc.Background = brush;
        Letters.Text = Text;
        Letters.FontSize = Math.Round(Size * 0.36);
    }
}
