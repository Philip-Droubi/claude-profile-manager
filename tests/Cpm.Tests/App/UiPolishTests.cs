// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cpm.App;
using Cpm.App.Controls;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>The owner's review of the first build: the hand cursor, the header buttons, the cards, the first window.</summary>
public sealed class UiPolishTests : IDisposable
{
    public UiPolishTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    [AvaloniaFact]
    public void Clickable_controls_show_the_hand_cursor()
    {
        var button = new Button { Content = "Go" };
        var check = new CheckBox { Content = "Tick" };
        var combo = new ComboBox();
        var text = new TextBlock { Text = "plain" };
        var w = new Window { Content = new StackPanel { Children = { button, check, combo, text } } };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(button.Cursor);
        Assert.NotNull(check.Cursor);
        Assert.NotNull(combo.Cursor);
        Assert.Null(text.Cursor);
        w.Close();
    }

    private static MainWindow Shell(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var w = new MainWindow(MainViewModel.CreateDemo()) { Width = 1200, Height = 760 };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Header_buttons_keep_the_header_colour_on_hover(string theme)
    {
        var w = Shell(theme);
        foreach (var name in new[] { "LangButton", "ThemeButton" })
        {
            var b = w.FindControl<Button>(name)!;
            ((IPseudoClasses)b.Classes).Set(":pointerover", true);
            Dispatcher.UIThread.RunJobs();
            var presenter = b.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
            Assert.Equal(Color.Parse("#334155"), ((ISolidColorBrush)presenter.Background!).Color);   // HeaderTileHover, both themes
        }
        w.Close();
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    [AvaloniaFact]
    public void Language_and_theme_buttons_are_the_same_size()
    {
        foreach (var lang in new[] { "en", "de", "ar" })
        {
            L.Init(lang, AppLanguages.Open);
            var w = Shell("light");
            var a = w.FindControl<Button>("LangButton")!.Bounds;
            var b = w.FindControl<Button>("ThemeButton")!.Bounds;
            Assert.Equal(a.Width, b.Width, 1);
            Assert.Equal(a.Height, b.Height, 1);
            w.Close();
        }
    }

    [AvaloniaFact]
    public void Cards_share_each_row_evenly()
    {
        var panel = new CardsPanel { MinItemWidth = 280, Spacing = 12 };
        for (var i = 0; i < 4; i++) panel.Children.Add(new Border { MinHeight = 100 + i * 10 });
        void Layout(double width)
        {
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        }

        Layout(1294);   // maximized on a 1366 px screen: all four in one row, filling it
        var widths = panel.Children.Select(c => c.Bounds.Width).Distinct().ToList();
        Assert.Single(widths);
        Assert.InRange(widths[0], (1294 - 3 * 12) / 4.0 - 1, (1294 - 3 * 12) / 4.0 + 1);   // layout rounding
        Assert.All(panel.Children, c => Assert.Equal(130, c.Bounds.Height, 1));   // one row, as tall as its tallest card

        Layout(910);    // the smallest window: three in a row, then one
        Assert.InRange(panel.Children[0].Bounds.Width, (910 - 2 * 12) / 3.0 - 1, (910 - 2 * 12) / 3.0 + 1);
        Assert.Equal(0, panel.Children[3].Bounds.X, 1);
        Assert.True(panel.Children[3].Bounds.Y > panel.Children[0].Bounds.Bottom);
    }

    [AvaloniaTheory]
    [InlineData(1366, 700)]
    [InlineData(960, 600)]   // short enough for the details to scroll
    public void Session_actions_are_one_width_and_clear_of_the_scroll_bar(int width, int height)
    {
        var w = ShellSnapshotTests.Shell(Tab.Sessions, "light", "en", width);
        w.Height = height;
        var vm = (MainViewModel)w.DataContext!;
        vm.Sessions.Selected = vm.Sessions.Visible.First();
        Dispatcher.UIThread.RunJobs();
        var actions = w.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("actions"));
        var buttons = actions.Children.OfType<Button>().Where(b => b.IsVisible).ToList();
        Assert.True(buttons.Count >= 4);
        Assert.Single(buttons.Select(b => Math.Round(b.Bounds.Width)).Distinct());   // one width
        var scroll = actions.GetVisualAncestors().OfType<ScrollViewer>().First();
        var right = actions.TranslatePoint(new Point(actions.Bounds.Width, 0), scroll)!.Value.X;
        Assert.True(scroll.Bounds.Width - right >= 12, "the buttons end " + (scroll.Bounds.Width - right) + " px from the scroll bar's edge");
        if (width == 1366)
        {
            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "snapshots"));
            using var frame = w.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "snapshots", "sessions-details.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        w.Close();
    }

    [Fact]
    public void The_default_organisation_name_is_not_repeated_on_a_card()
    {
        var personal = new AccountInfo("alex@example.com", "Alex", "alex@example.com's Organization", "a", "o", AccountSource.DesktopConfig);
        Assert.Equal(("alex@example.com", (string?)null), ProfilesViewModel.AccountText(personal));
        var team = personal with { OrgName = "Acme" };
        Assert.Equal(("alex@example.com", (string?)"Acme"), ProfilesViewModel.AccountText(team));
        var none = personal with { Email = null, OrgName = null };
        Assert.Equal((L.T("Not signed in"), (string?)null), ProfilesViewModel.AccountText(none));
    }

    [Fact]
    public void The_first_window_fits_a_small_screen_when_restored()
    {
        // A 1366 x 768 screen with the taskbar: 1366 x 728 to work in.
        var s = MainWindow.FitToScreen(new Size(1200, 760), new Size(1366, 728));
        Assert.Equal(1200, s.Width);
        Assert.True(s.Height <= 728 - 40, "height " + s.Height);
        Assert.Equal(new Size(1200, 760), MainWindow.FitToScreen(new Size(1200, 760), new Size(1920, 1040)));
    }
}
