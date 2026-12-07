// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class CleanupSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> LightDarkEnArWidths()
    {
        foreach (var theme in new[] { "light", "dark" })
            foreach (var lang in new[] { "en", "ar" })
                foreach (var width in new[] { 960, 1200 })
                    yield return new object[] { theme, lang, width };
        foreach (var lang in TestLangs.More) yield return new object[] { "light", lang, 960 };
    }

    private static List<string> Unnamed(Visual root) => root.GetLogicalDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox or ProgressBar)
        .Where(c => c.IsEffectivelyVisible && string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
        .Select(c => c.GetType().Name + " " + c.Name).ToList();

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(LightDarkEnArWidths))]
    public async Task Cleanup_tab_has_no_cut_off_text(string theme, string lang, int width)
    {
        var w = ShellSnapshotTests.Shell(Tab.Cleanup, theme, lang, width);
        var vm = (MainViewModel)w.DataContext!;
        await vm.Cleanup.Measuring;
        Assert.True(vm.Cleanup.IsMeasured);
        Assert.Contains(vm.Cleanup.Groups.SelectMany(g => g.Rows), r => r.IsGated);   // the demo has a row waiting for Claude
        vm.Cleanup.SelectedRow = vm.Cleanup.Groups.SelectMany(g => g.Rows).First(r => r.Item.Id == "desktop-caches");
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        Assert.Empty(Unnamed(w));
        w.Close();
    }
}
