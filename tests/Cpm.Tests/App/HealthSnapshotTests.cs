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

public class HealthSnapshotTests : IDisposable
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

    private static List<string> Unnamed(Visual root) => root.GetLogicalDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox or ProgressBar)
        .Where(c => c.IsEffectivelyVisible && string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
        .Select(c => c.GetType().Name + " " + c.Name).ToList();

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(LightDarkEnAr))]
    public void Health_tab_has_no_cut_off_text(string theme, string lang, int width)
    {
        var w = ShellSnapshotTests.Shell(Tab.Health, theme, lang, width);
        var vm = (MainViewModel)w.DataContext!;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Health.IsLoaded);
        Assert.Contains(vm.Health.Rows, r => r.HasFix);
        Assert.NotEmpty(vm.Health.DataMap);
        Assert.Empty(LayoutCheck.Run(w));
        Assert.Empty(Unnamed(w));
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_fix_asks_first_then_checks_again()
    {
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        await main.Health.LoadAsync();
        var row = main.Health.Rows.Single(r => r.Check.Id == "shortcut-missing");
        await row.FixCommand.ExecuteAsync(null);
        Assert.Single(dialogs.Prompts);   // "Make the shortcuts…?"
        Assert.Equal(Cpm.Core.Health.HealthStatus.Ok, main.Health.Rows.Single(r => r.Check.Id == "shortcut-missing").Check.Status);

        var retention = main.Health.Rows.Single(r => r.Check.Id == "retention");
        await retention.FixCommand.ExecuteAsync(null);
        Assert.Equal(L.F("Close Claude and Claude Code in {0} first, then try again.", "Work – Acme"), main.Health.StatusText);   // a refusal is said
    }
}
