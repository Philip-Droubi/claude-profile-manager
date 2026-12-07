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

public class BackupSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> StepsLightDarkEnAr()
    {
        for (var step = 0; step < 6; step++)
            foreach (var theme in new[] { "light", "dark" })
                foreach (var lang in new[] { "en", "ar" })
                    yield return new object[] { step, theme, lang };
        for (var step = 0; step < 6; step++)
            foreach (var lang in TestLangs.More) yield return new object[] { step, "light", lang };
    }

    private static List<string> Unnamed(Visual root) => root.GetLogicalDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox or ProgressBar)
        .Where(c => c.IsEffectivelyVisible && string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
        .Select(c => c.GetType().Name + " " + c.Name).ToList();

    // Voice control matches what is on screen: a button's name contains its visible text, in any case (WCAG 2.5.3). In
    // English it also starts with it; languages that put the verb last ("バックアップをキャンセル" for "Cancel the backup")
    // cannot.
    private static List<string> LabelNotInName(Visual root) => root.GetLogicalDescendants().OfType<ContentControl>()
        .Where(c => c is Button or ToggleButton && c.IsEffectivelyVisible && c.Content is string)
        .Where(c => !LabelInName(AutomationProperties.GetName(c) ?? "", ((string)c.Content!).TrimEnd('…')))
        .Select(c => c.Content + " / " + AutomationProperties.GetName(c)).ToList();

    private static bool LabelInName(string name, string label) =>
        L.Code == "en" ? name.StartsWith(label, StringComparison.Ordinal) : name.Contains(label, StringComparison.OrdinalIgnoreCase);

    /// <summary>The demo wizard taken to a step: a running profile and its blocker on Check, skipped files on Done.</summary>
    internal static async Task<BackupWizardViewModel> AtStep(int step)
    {
        var vm = new BackupWizardViewModel(DemoData.BackupBackend());
        await vm.Ready;
        vm.ShowCustomize = true;
        if (step >= 1) await vm.NextAsync();
        if (step >= 2) await vm.NextAsync();
        if (step == 2)
        {
            vm.Protect.Password = "pw";   // the mismatch error and the strength meter show
            vm.Protect.Confirm = "p";
        }
        if (step >= 3)
        {
            vm.Protect.Password = vm.Protect.Confirm = "correct horse battery";
            await vm.NextAsync();
        }
        if (step == 4) vm.ShowProgressForSnapshot();
        if (step == 5)
        {
            await vm.BackUpWithoutThemAsync();
            await vm.NextAsync();
        }
        Assert.Equal(step, vm.Step);
        return vm;
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(StepsLightDarkEnAr))]
    public async Task Wizard_steps_have_no_cut_off_text(int step, string theme, string lang)
    {
        L.Init(lang, AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var vm = await AtStep(step);
        var w = new BackupWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(L.IsRtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight, w.FlowDirection);
        Assert.Empty(LayoutCheck.Run(w));
        Assert.Empty(Unnamed(w));
        Assert.Empty(LabelNotInName(w));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Many_undoable_restores_leave_room_for_the_backups_list()
    {
        L.Init("en", AppLanguages.Open);
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm) { Width = 960, Height = 600 };
        vm.SelectTab(Tab.Backup);
        var first = vm.Backup.Undoable[0];
        for (var i = 0; i < 6; i++)
            vm.Backup.Undoable.Add(new UndoableRestoreViewModel(first.Restore with { JournalPath = "j" + i }, "Client – Lina", DateTime.UtcNow, _ => Task.CompletedTask, () => true));
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        // The whole tab scrolls as one: the backups stay reachable whatever the undo list and the task bar take.
        var gate = new TaskCompletionSource<Cpm.Core.Jobs.JobResult>();
        var job = vm.RunJobAsync(L.T("Backing up"), _ => gate.Task, () => { });
        Dispatcher.UIThread.RunJobs();
        var scroll = w.GetLogicalDescendants().OfType<BackupView>().Single().GetLogicalDescendants().OfType<ScrollViewer>()
            .Single(c => c.Name == "TabScroll");
        Assert.True(scroll.Viewport.Height >= 150, "the tab shows " + scroll.Viewport.Height + " px");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        var bar = w.GetLogicalDescendants().OfType<ProgressBar>().Single(p => p.Name == "TaskBarProgress");
        Assert.Equal(L.T("Backing up"), AutomationProperties.GetName(bar));
        gate.SetResult(new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Done, null));
        await job;
        w.Close();
    }

    [AvaloniaFact]
    public async Task Closing_the_window_while_a_task_runs_stops_it_first()
    {
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm);
        w.Show();
        var gate = new TaskCompletionSource<Cpm.Core.Jobs.JobResult>();
        var cancels = 0;
        var job = vm.RunJobAsync(L.T("Backing up"), _ => gate.Task, () =>
        {
            cancels++;
            gate.TrySetResult(new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Cancelled, null));
        });
        Assert.True(vm.IsJobRunning);
        w.Close();
        Assert.True(w.IsVisible);
        Assert.Equal(1, cancels);
        await job;
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);
    }

    [AvaloniaFact]
    public void Backup_tab_lists_the_demo_backups_with_named_buttons()
    {
        var w = ShellSnapshotTests.Shell(Tab.Backup, "light", "en", 1200);
        var vm = w.ViewModel.Backup;
        Assert.True(vm.Entries.Count >= 3);
        Assert.Contains(vm.Entries, e => e.IsLocked);
        Assert.Contains(vm.Entries, e => e.IsAutomatic && e.CanUndo);
        Assert.Single(vm.Undoable);
        Assert.Empty(Unnamed(w));
        Assert.Empty(LabelNotInName(w.GetLogicalDescendants().OfType<BackupView>().Single()));
        Assert.Contains(w.GetLogicalDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == L.T("Back up now"));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Changing_the_language_waits_while_a_task_runs()
    {
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm);
        var asked = 0;
        w.LanguageChosen += (_, _) => asked++;
        w.Show();
        var gate = new TaskCompletionSource<Cpm.Core.Jobs.JobResult>();
        var job = vm.RunJobAsync(L.T("Backing up"), _ => gate.Task, () => gate.TrySetResult(new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Cancelled, null)));
        w.ChooseLanguage("ar");
        Assert.Equal(0, asked);
        Assert.Contains(vm.Log, l => l.Contains(L.T("Wait until the running task finishes, then change the language."), StringComparison.Ordinal));
        gate.SetResult(new Cpm.Core.Jobs.JobResult(Cpm.Core.Jobs.JobOutcome.Done, null));
        await job;
        w.ChooseLanguage("ar");
        Assert.Equal(1, asked);
        w.Close();
    }

    [AvaloniaFact]
    public void Password_boxes_are_named_as_labelled()
    {
        var w = new Window { Content = new PasswordFields { DataContext = new PasswordFieldsViewModel(showHint: true) } };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var labels = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t != null).ToHashSet();
        var boxes = w.GetLogicalDescendants().OfType<TextBox>().ToList();
        Assert.Equal(3, boxes.Count);
        Assert.All(boxes, b => Assert.Contains(AutomationProperties.GetName(b), labels));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Closing_or_changing_the_language_waits_while_a_backup_is_being_prepared()
    {
        var vm = MainViewModel.CreateDemo();
        var b = new BackupWizardTests.FakeBackup { RunningGate = new TaskCompletionSource() };
        var backup = new BackupViewModel(vm, () => b);
        var w = new MainWindow(vm);
        var asked = 0;
        w.LanguageChosen += (_, _) => asked++;
        w.Show();
        var run = backup.BackUpAsync(new[] { "omair" }, null, null, "omair");   // waiting for "which profiles are open?"
        w.ChooseLanguage("ar");
        Assert.Equal(0, asked);
        w.Close();
        Assert.True(w.IsVisible);
        b.RunningGate.SetResult();
        var r = await run;
        Assert.False(r.Made);      // the close asked for it to stop
        Assert.Empty(b.Written);
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);
    }

    [AvaloniaFact]
    public void The_log_strip_shows_its_newest_line()
    {
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        for (var i = 0; i < 12; i++) vm.AddLog("line " + i);
        Dispatcher.UIThread.RunJobs();
        var log = w.GetLogicalDescendants().OfType<ListBox>().Single(l => l.Name == "LogList");
        Assert.NotNull(log.ContainerFromIndex(vm.Log.Count - 1));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Focus_goes_to_back_up_now_after_an_undo()
    {
        var vm = MainViewModel.CreateDemo();
        var w = new MainWindow(vm);
        vm.SelectTab(Tab.Backup);
        w.Show();
        vm.Dialogs = new BackupWizardTests.FakeDialogs();
        Dispatcher.UIThread.RunJobs();
        await vm.Backup.UndoAsync(vm.Backup.Undoable[0].Restore);
        Dispatcher.UIThread.RunJobs();
        var backUpNow = w.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "BackUpNowButton");
        Assert.True(backUpNow.IsFocused);
        w.Close();
    }
}
