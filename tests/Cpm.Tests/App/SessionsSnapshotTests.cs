// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;
using Cpm.Core.Sessions;
using Xunit;

namespace Cpm.Tests.App;

public class SessionsSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> LightDarkEnAr()
    {
        foreach (var theme in new[] { "light", "dark" })
            foreach (var lang in new[] { "en", "ar" })
                foreach (var width in new[] { 960, 1200 })
                    yield return new object[] { theme, lang, width };
        foreach (var lang in TestLangs.More) yield return new object[] { "light", lang, 960 };
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(LightDarkEnAr))]
    public void Sessions_tab_has_no_cut_off_text(string theme, string lang, int width)
    {
        var w = ShellSnapshotTests.Shell(Tab.Sessions, theme, lang, width);
        var vm = (MainViewModel)w.DataContext!;
        Assert.NotEmpty(vm.Sessions.Visible);
        vm.Sessions.Selected = vm.Sessions.Visible.First(r => r.Chips.Count > 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Five_thousand_rows_load_without_building_all_details()
    {
        L.Init("en", AppLanguages.Open);
        var now = DateTime.UtcNow;
        var rows = Enumerable.Range(0, 5000).Select(i => (SessionsViewModelTests.S("s" + i, "Session " + i, @"C:\React\p" + (i % 40), i * 1000L,
            i % 3 == 0 ? SessionKind.DesktopCode : SessionKind.Cli, deletes: i % 7 == 0 ? 3 : null), "omair")).ToList();
        var vm = new SessionsViewModel(null, new MainViewModel(), () => now);
        var built = SessionDetailsViewModel.BuiltCount;
        vm.SetSessions(rows);
        Assert.Equal(5000, vm.Visible.Count);

        var w = new Window { Width = 1200, Height = 760, Content = new SessionsView { DataContext = vm } };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var list = w.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SessionList");
        Assert.InRange(list.GetRealizedContainers().Count(), 1, 200);
        Assert.Equal(built, SessionDetailsViewModel.BuiltCount);   // no details until a row is selected
        vm.Selected = vm.Visible[10];
        Assert.Equal(built + 1, SessionDetailsViewModel.BuiltCount);
        w.Close();
    }
}
