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

public class RestoreSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> StepsLightDarkEnAr()
    {
        for (var step = 0; step < 10; step++)
            foreach (var theme in new[] { "light", "dark" })
                foreach (var lang in new[] { "en", "ar" })
                    yield return new object[] { step, theme, lang };
        for (var step = 0; step < 10; step++)
            foreach (var lang in TestLangs.More) yield return new object[] { step, "light", lang };
    }

    private static List<string> Unnamed(Visual root) => root.GetLogicalDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox or ProgressBar)
        .Where(c => c.IsEffectivelyVisible && string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
        .Select(c => c.GetType().Name + " " + c.Name).ToList();

    /// <summary>The demo restore taken to a step (the demo backup is foreign, with settings and conflicts, so every step shows).</summary>
    internal static async Task<RestoreWizardViewModel> AtStep(int step)
    {
        var vm = new RestoreWizardViewModel(DemoData.RestoreBackend(), DemoData.DemoBackupPath);
        await vm.Ready;
        var until = step == RestoreWizardViewModel.Progress ? RestoreWizardViewModel.Review : step;
        for (var tries = 0; vm.Step < until; tries++)
        {
            Assert.True(tries < 20, "The wizard does not move on from step " + vm.Step + ": " + vm.Error);
            if (vm.Step == RestoreWizardViewModel.Password) vm.PasswordText = "pw";
            await vm.NextAsync();
        }
        if (step == RestoreWizardViewModel.Progress) vm.ShowProgressForSnapshot();
        Assert.Equal(step, vm.Step);
        return vm;
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(StepsLightDarkEnAr))]
    public async Task Restore_steps_have_no_cut_off_text(int step, string theme, string lang)
    {
        L.Init(lang, AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var vm = await AtStep(step);
        var w = new RestoreWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(L.IsRtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight, w.FlowDirection);
        Assert.Empty(LayoutCheck.Run(w));
        Assert.Empty(Unnamed(w));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Move_page_tells_the_steps_and_opens_pack_and_unpack()
    {
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        var move = new MoveViewModel(main);
        Assert.Contains(move.Steps, s => s.Text == L.T("Install Claude, open it once, then close it."));
        Assert.Equal(6, move.Steps.Count);
        Assert.Equal(L.T("Moving Cowork sessions is not tested yet."), move.CoworkNote);
        await move.PackAsync();
        var pack = Assert.Single(dialogs.Wizards);
        Assert.Equal(Cpm.Core.Archive.BackupPreset.Move, pack.Preset);
        Assert.False(pack.Protect.NoPassword);   // a password is strongly recommended for a file that travels
        await move.UnpackAsync();
        Assert.Single(dialogs.Restores);

        var w = new MovePage(move);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        Assert.Empty(Unnamed(w));
        w.Close();
    }
}
