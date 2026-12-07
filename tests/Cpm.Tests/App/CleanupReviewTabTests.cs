// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Tests.Archive;
using Cpm.Tests.Cleanup;
using Xunit;
using static Cpm.Tests.App.CleanupViewModelTests;

namespace Cpm.Tests.App;

/// <summary>Task 22's review round: what the reviewers confirmed in the Clean up tab.</summary>
public class CleanupReviewTabTests : IDisposable
{
    public CleanupReviewTabTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    private sealed class SlowPaths : ICleanupBackend
    {
        private readonly FakeCleanup _b = new();
        public TaskCompletionSource Gate { get; } = new();
        public IReadOnlyList<(string Id, string Name)> Profiles => _b.Profiles;
        public Task<JobResult> MeasureAsync(IReadOnlyList<CleanupItem> items, IReadOnlyDictionary<string, int> days, IProgressSink sink) => _b.MeasureAsync(items, days, sink);
        public Task<JobResult> CleanAsync(IReadOnlyList<ItemMeasure> selected, string? pw, IProgressSink sink) => _b.CleanAsync(selected, pw, sink);
        public void Cancel() { }
        public IReadOnlyList<string> PathsOf(ItemMeasure m)
        {
            Gate.Task.Wait();   // a slow disk: never on the UI thread
            return _b.PathsOf(m);
        }
        public void OpenLocation(string path) { }
        public Task<bool> CloseAsync(string profileId) => _b.CloseAsync(profileId);
        public string? OpenClaude(string profileId) => null;
        public int? SavedDays(string itemId) => null;
        public void SaveDays(string itemId, int days) { }
        public bool PasswordByDefault => false;
        public (long Desktop, long Code)? ProfileBytes => null;
    }

    private static async Task<(CleanupViewModel Vm, FakeCleanup B, BackupWizardTests.FakeDialogs D, MainViewModel Main)> Measured(FakeCleanup? backend = null)
    {
        var b = backend ?? new FakeCleanup();
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        var vm = new CleanupViewModel(main, () => b) { DaysDelay = TimeSpan.Zero };
        await vm.MeasureAsync();
        return (vm, b, dialogs, main);
    }

    private static CleanupItemViewModel Row(CleanupViewModel vm, string id, string? profile = "main") =>
        vm.Groups.SelectMany(g => g.Rows).Single(r => r.Item.Id == id && r.ProfileId == profile);

    // ------------------------------------------------------------------ important

    [Fact]
    public void The_engine_cleans_with_the_age_its_measure_used()
    {
        using var scene = new CleanupScene();
        var d = scene.Discover();
        var engine = scene.Engine(d);
        // Measured with 50 days: only omair's 120-day-old undo history, not the main one's 40-day-old.
        var fifty = engine.Measure(new[] { CleanupCatalog.Get("old-file-history") }, d, new Dictionary<string, int> { ["old-file-history"] = 50 }, new CancelFlag());
        engine.Measure(new[] { CleanupCatalog.Get("old-logs") }, d, new Dictionary<string, int>(), new CancelFlag());   // another measure meanwhile
        engine.Clean(fifty, null, new CancelFlag(), new ArchiveTestBase.Sink());
        Assert.True(Directory.Exists(Path.Combine(scene.H.MainConfig, "file-history", "s-old")));
        Assert.False(Directory.Exists(scene.OldHistory));
        Assert.All(fifty, m => Assert.Equal(50, m.OlderThanDays));
    }

    [Fact]
    public async Task A_row_whose_days_changed_waits_for_its_new_measure()
    {
        var (vm, b, _, _) = await Measured();
        vm.DaysDelay = TimeSpan.FromMinutes(5);   // the user is still typing
        var row = Row(vm, "old-file-history");
        row.IsChecked = true;
        row.DaysText = "60";
        Assert.False(row.IsChecked);   // its size is for 30 days: it cannot be cleaned until measured again
        Assert.False(row.IsSelectable);
        Assert.DoesNotContain(row, vm.Selected());
        vm.DaysDelay = TimeSpan.Zero;
        row.DaysText = "61";
        await vm.Measuring;
        Assert.Equal(61, b.Days["old-file-history"]);
        Assert.Equal(new[] { "old-file-history" }, b.Measured.Last());
        Assert.Equal(2, b.Measured.Count);   // one measure for the finished number, none for each key
        Assert.True(Row(vm, "old-file-history").IsSelectable);
    }

    [Fact]
    public async Task After_the_profiles_were_found_again_clean_measures_first()
    {
        var first = new FakeCleanup();
        var second = new FakeCleanup();
        ICleanupBackend current = first;
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        var vm = new CleanupViewModel(main, () => current);
        await vm.MeasureAsync();
        current = second;   // F5, a backup made, a profile added: a new discovery
        await vm.CleanAsync();
        Assert.Empty(first.Cleaned);
        Assert.Empty(second.Cleaned);
        Assert.Empty(dialogs.Prompts);   // nothing was asked: the rows were out of date
        Assert.Single(second.Measured);
        Assert.Equal(L.T("The profiles changed since the sizes were measured. They were measured again: check the selection, then clean."), vm.StatusText);
    }

    [AvaloniaFact]
    public async Task Choosing_a_row_finds_its_paths_off_the_ui_thread()
    {
        var b = new SlowPaths();
        var main = new MainViewModel { Dialogs = new BackupWizardTests.FakeDialogs() };
        var vm = new CleanupViewModel(main, () => b);
        await vm.MeasureAsync();
        vm.SelectedRow = Row(vm, "largest-sessions");   // returns at once although the disk is slow
        Assert.NotNull(vm.Details);
        Assert.True(vm.Details!.IsFinding);
        b.Gate.SetResult();
        await vm.DetailsTask;
        Assert.False(vm.Details!.IsFinding);
        Assert.Equal(2, vm.Details.Paths.Count);
    }

    // ------------------------------------------------------------------ minor

    [Fact]
    public async Task Rows_without_an_age_limit_show_no_days_error()
    {
        var (vm, _, _, _) = await Measured();
        Assert.All(vm.Groups.SelectMany(g => g.Rows).Where(r => !r.HasDays), r => Assert.Null(r.DaysError));
    }

    [Fact]
    public async Task A_failed_clean_is_said_and_logged_and_a_good_one_stays_said()
    {
        var b = new FakeCleanup();
        var (vm, _, _, main) = await Measured(b);
        await vm.CleanAsync();
        Assert.StartsWith(L.F("Freed or kept for undo: {0}.", "").TrimEnd('.', ' '), vm.StatusText, StringComparison.Ordinal);   // not replaced by the re-measure

        b.FailClean = "The disk is full.";
        await vm.CleanAsync();
        Assert.Equal("The disk is full.", vm.StatusText);
        Assert.Contains(main.Log, l => l.Contains("The disk is full.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Close_is_offered_only_for_a_wait_closing_claude_ends()
    {
        var b = new FakeCleanup { GateText = (i, p) => i.Id == "code-temp" && p == "omair" ? L.F("Close the Claude Code sessions of {0} first", "omair") : null };
        var (vm, _, _, _) = await Measured(b);
        var row = Row(vm, "code-temp", "omair");
        Assert.True(row.IsGated);
        Assert.False(row.ShowClose);
    }

    [Fact]
    public async Task The_delete_for_good_dialog_says_so_on_its_button()
    {
        var (vm, _, dialogs, _) = await Measured();
        foreach (var r in vm.Groups.SelectMany(g => g.Rows)) r.IsChecked = false;
        Row(vm, "quarantine", null).IsChecked = true;
        dialogs.OnPrompt = p =>
        {
            if (p.ShowInput) p.Text = "2";
            return true;
        };
        await vm.CleanAsync();
        Assert.Equal(L.T("Delete for good"), dialogs.Prompts[1].OkText);
    }

    [Fact]
    public async Task The_cowork_vm_row_offers_back_up_first_and_open_claude()
    {
        var (vm, b, dialogs, _) = await Measured();
        vm.SelectedRow = Row(vm, "cowork-vm");
        await vm.DetailsTask;
        Assert.True(vm.Details!.IsCoworkVm);
        await vm.BackUpFirstCommand.ExecuteAsync(null);
        Assert.Single(dialogs.Wizards);
        vm.OpenClaudeCommand.Execute(null);
        Assert.Equal(new[] { "main" }, b.OpenedClaude);
    }

    [AvaloniaFact]
    public async Task Choosing_a_row_in_another_group_keeps_it_chosen()
    {
        var (vm, _, _, _) = await Measured();
        var w = new Window { Width = 1200, Height = 800, Content = new CleanupView { DataContext = vm } };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var lists = w.GetVisualDescendants().OfType<ListBox>().ToList();
        Assert.True(lists.Count >= 2);
        lists[0].SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        lists[1].SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(vm.SelectedRow);
        Assert.Same(lists[1].Items[0], vm.SelectedRow);
        w.Close();
    }

    [Fact]
    public async Task Measured_total_leaves_out_rows_that_wait()
    {
        var (vm, _, _, _) = await Measured();
        var free = vm.Groups.Where(g => g.Group != CleanupGroup.OnlyShown).SelectMany(g => g.Rows).Where(r => !r.IsGated).Sum(r => r.Measure.Bytes);
        Assert.Contains(CleanupItemViewModel.Size(free), vm.StatusText);
    }
}
