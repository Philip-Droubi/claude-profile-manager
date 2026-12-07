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
using Cpm.App.Views;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class FirstRunTests : IDisposable
{
    public FirstRunTests() => L.Init("en", AppLanguages.Open);

    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> StepsLightDarkEnAr()
    {
        for (var step = 0; step < 5; step++)
            foreach (var theme in new[] { "light", "dark" })
                foreach (var lang in new[] { "en", "ar" })
                    yield return new object[] { step, theme, lang };
        for (var step = 0; step < 5; step++)
            foreach (var lang in TestLangs.More) yield return new object[] { step, "light", lang };
    }

    private static async Task<FirstRunViewModel> At(int step, DemoData.DemoFirstRun backend)
    {
        var vm = new FirstRunViewModel(backend);
        while (vm.Step < step)
        {
            var before = vm.Step;
            await vm.NextAsync();
            Assert.True(vm.Step > before, "step " + before + " did not move on");
        }
        return vm;
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(StepsLightDarkEnAr))]
    public async Task First_run_steps_have_no_cut_off_text(int step, string theme, string lang)
    {
        L.Init(lang, AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var vm = await At(step, new DemoData.DemoFirstRun());
        var w = new Window { Width = 960, Height = 640, Content = new FirstRunView { DataContext = vm } };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        var unnamed = w.GetLogicalDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox)
            .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
            .Select(c => c.GetType().Name + " " + c.Name).ToList();
        Assert.Empty(unnamed);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Going_through_first_run_imports_checked_rows_and_saves_choices()
    {
        var backend = new DemoData.DemoFirstRun();
        var vm = await At(2, backend);
        Assert.Equal(2, vm.Rows.Count);
        vm.Rows[1].IsChecked = false;          // keep "Client – Lina" out
        await vm.NextAsync();                  // Bring in
        Assert.Equal(new[] { "work-acme" }, backend.Imported.Select(r => r.Profile.Id));
        Assert.Equal(3, vm.Step);
        Assert.Equal(@"D:\Claude Backups", vm.BackupFolder);
        Assert.True(vm.UsePassword);
        Assert.True(vm.ReplaceOldLaunchers);
        Assert.All(vm.KeepLonger, k => Assert.False(k.IsEnabled));   // until Task 18
        await vm.NextAsync();
        Assert.Equal(4, vm.Step);
        Assert.True(vm.BackUpNowCommand.CanExecute(null));           // opens the back-up wizard after first run (Task 19)
        vm.FinishCommand.Execute(null);
        Assert.Equal("1", backend.Saved["firstRunDone"]);
        Assert.Equal(@"D:\Claude Backups", backend.Saved["backupFolder"]);
        Assert.Equal("1", backend.Saved["passwordByDefault"]);
        Assert.Equal("1", backend.Saved["replaceOldLaunchers"]);
        Assert.True(vm.IsFinished);
    }

    [AvaloniaFact]
    public async Task Checklist_shows_what_was_found()
    {
        var vm = await At(1, new DemoData.DemoFirstRun());
        Assert.Contains(vm.Checklist, c => c.Found && c.Text.Contains(L.T("Claude Desktop")));
        Assert.Contains(vm.Checklist, c => c.Text.Contains(L.T("Profiles made with the old scripts")) && c.Detail.Contains("Work – Acme"));
        Assert.False(vm.ShowReopen);
    }

    [AvaloniaFact]
    public async Task Inside_claude_view_shows_the_reopen_banner_and_does_not_import()
    {
        var backend = new DemoData.DemoFirstRun { Inside = true };
        var vm = await At(1, backend);
        Assert.True(vm.ShowReopen);
        Assert.False(vm.NextCommand.CanExecute(null));
    }
}
