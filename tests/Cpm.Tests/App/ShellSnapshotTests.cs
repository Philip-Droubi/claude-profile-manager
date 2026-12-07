// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class ShellSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> AllTabsThemesLangsWidths()
    {
        for (var tab = 0; tab < Tab.Count; tab++)
            foreach (var theme in new[] { "light", "dark" })
                foreach (var lang in new[] { "en", "ar" })
                    foreach (var width in new[] { 960, 1200 })
                        yield return new object[] { tab, theme, lang, width };
        for (var tab = 0; tab < Tab.Count; tab++)
            foreach (var lang in TestLangs.More) yield return new object[] { tab, "light", lang, 960 };
    }

    internal static MainWindow Shell(int tab, string theme, string lang, int width)
    {
        L.Init(lang, AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm) { Width = width, Height = 760 };
        vm.SelectTab(tab);
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return w;
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(AllTabsThemesLangsWidths))]
    public void Shell_has_no_cut_off_text(int tab, string theme, string lang, int width)
    {
        var w = Shell(tab, theme, lang, width);
        Assert.Empty(LayoutCheck.Run(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Layout_check_reports_text_that_does_not_fit()
    {
        // The checker itself must catch cut text, or the theory above proves nothing.
        var w = new Window
        {
            Width = 300, Height = 200,
            Content = new StackPanel
            {
                Children =
                {
                    new Border { Width = 60, Child = new TextBlock { Text = "A long line that cannot fit in sixty pixels" } },
                    new Border { Width = 60, Child = new TextBlock { Text = "Trimmed text here", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis } },
                    new TextBlock { Text = "Fits" },
                },
            },
        };
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var problems = LayoutCheck.Run(w);
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Contains("A long line") && p.Contains("does not fit"));
        Assert.Contains(problems, p => p.Contains("Trimmed text") && p.Contains("trimmed"));
        w.Close();
    }

    [AvaloniaFact]
    public void Arabic_sets_RightToLeft_on_root()
    {
        var w = Shell(0, "light", "ar", 1200);
        Assert.Equal(Avalonia.Media.FlowDirection.RightToLeft, w.FlowDirection);
        w.Close();
        var e = Shell(0, "light", "en", 1200);
        Assert.Equal(Avalonia.Media.FlowDirection.LeftToRight, e.FlowDirection);
        e.Close();
    }

    [AvaloniaFact]
    public void Every_interactive_control_has_an_automation_name()
    {
        var w = Shell(0, "light", "en", 1200);
        var unnamed = w.GetLogicalDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox)
            .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
            .Select(c => c.GetType().Name + " " + c.Name).ToList();
        Assert.Empty(unnamed);
        w.Close();
    }

    [AvaloniaFact]
    public void Ctrl_number_switches_tabs_and_F5_refreshes()
    {
        var w = Shell(0, "light", "en", 1200);
        var vm = (MainViewModel)w.DataContext!;
        var ctrl2 = w.KeyBindings.Single(k => k.Gesture.Equals(new KeyGesture(Key.D2, KeyModifiers.Control)));
        ctrl2.Command.Execute(ctrl2.CommandParameter);
        Assert.Equal(Tab.Sessions, vm.SelectedTab);
        var before = vm.RefreshCount;
        var f5 = w.KeyBindings.Single(k => k.Gesture.Equals(new KeyGesture(Key.F5)));
        f5.Command.Execute(f5.CommandParameter);
        Assert.Equal(before + 1, vm.RefreshCount);
        w.Close();
    }

    [AvaloniaFact]
    public void Make_icon_writes_ico_with_five_sizes_and_1024_png()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cpm-icon-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppIcon.Write(dir);
            var ico = File.ReadAllBytes(Path.Combine(dir, "app.ico"));
            Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
            Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
            Assert.Equal(5, BitConverter.ToUInt16(ico, 4));
            var widths = Enumerable.Range(0, 5).Select(i => ico[6 + i * 16] == 0 ? 256 : ico[6 + i * 16]).ToArray();
            Assert.Equal(new[] { 16, 24, 32, 48, 256 }, widths);
            var png = File.ReadAllBytes(Path.Combine(dir, "app-1024.png"));
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, png[..4]);
            Assert.Equal(1024, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
