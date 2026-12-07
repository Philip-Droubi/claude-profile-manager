// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Cpm.App.ViewModels;

namespace Cpm.App.Controls;

/// <summary>The usage bar: one coloured part per kind, each as wide as its share; parts of 0 bytes are left out.</summary>
public partial class UsageBar : UserControl
{
    public static readonly StyledProperty<IEnumerable?> PartsProperty = AvaloniaProperty.Register<UsageBar, IEnumerable?>(nameof(Parts));

    public UsageBar()
    {
        InitializeComponent();
    }

    /// <summary>The parts (UsagePartViewModel), in order.</summary>
    public IEnumerable? Parts { get => GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PartsProperty) return;
        if (change.OldValue is INotifyCollectionChanged old) old.CollectionChanged -= OnChanged;
        if (change.NewValue is INotifyCollectionChanged now) now.CollectionChanged += OnChanged;
        Rebuild();
    }

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        Bar.Children.Clear();
        Bar.ColumnDefinitions.Clear();
        Legend.Children.Clear();
        var parts = Parts?.OfType<UsagePartViewModel>().Where(p => p.Bytes > 0).ToList() ?? new List<UsagePartViewModel>();
        var i = 0;
        foreach (var p in parts)
        {
            Bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(p.Bytes, GridUnitType.Star)));
            var piece = new Border();
            piece.Bind(Border.BackgroundProperty, piece.GetResourceObservable(p.ColorKey));
            Grid.SetColumn(piece, i++);
            Bar.Children.Add(piece);

            var dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            dot.Bind(Shape.FillProperty, dot.GetResourceObservable(p.ColorKey));
            var text = new TextBlock { Text = p.Text, VerticalAlignment = VerticalAlignment.Center };
            text.Classes.Add("muted");
            Legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 2), Children = { dot, text } });
        }
    }
}
