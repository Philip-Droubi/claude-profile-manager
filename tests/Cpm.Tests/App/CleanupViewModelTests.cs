// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.Core.Cleanup;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;
using Xunit;

namespace Cpm.Tests.App;

public class CleanupViewModelTests : IDisposable
{
    private const long Mb = 1L << 20;

    public CleanupViewModelTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    internal sealed class FakeCleanup : ICleanupBackend
    {
        public List<IReadOnlyList<string>> Measured { get; } = new();
        public List<IReadOnlyList<ItemMeasure>> Cleaned { get; } = new();
        public List<string> Closed { get; } = new();
        public Dictionary<string, int> Days { get; } = new();
        public string? Gated { get; set; } = "omair";
        public Func<CleanupItem, string?, string?>? GateText { get; set; }
        public string? FailClean { get; set; }
        public List<string> OpenedClaude { get; } = new();
        public string? OpenClaude(string profileId)
        {
            OpenedClaude.Add(profileId);
            return null;
        }
        public Func<CleanupItem, string?, long> SizeOf { get; set; } = (i, p) => (i.Id.Length + (p?.Length ?? 0)) * Mb;

        public IReadOnlyList<(string Id, string Name)> Profiles { get; } = new[] { ("main", "Main"), ("omair", "omair") };

        public Task<JobResult> MeasureAsync(IReadOnlyList<CleanupItem> items, IReadOnlyDictionary<string, int> days, IProgressSink sink)
        {
            Measured.Add(items.Select(i => i.Id).ToList());
            var list = new List<ItemMeasure>();
            foreach (var i in items)
                foreach (var p in i.Scope == CleanupScope.Global ? new string?[] { null } : new string?[] { "main", "omair" })
                {
                    var gate = GateText != null ? GateText(i, p)
                        : p != null && p == Gated && i.NeedsProfileClosed ? L.F("Close Claude ({0}) first", "omair") : null;
                    list.Add(new ItemMeasure(i, p, SizeOf(i, p), 3, gate, days.TryGetValue(i.Id, out var n) ? n : i.DefaultDays));
                }
            return Task.FromResult(new JobResult(JobOutcome.Done, null, (IReadOnlyList<ItemMeasure>)list));
        }

        public Task<JobResult> CleanAsync(IReadOnlyList<ItemMeasure> selected, string? archivePassword, IProgressSink sink)
        {
            if (FailClean != null) return Task.FromResult(new JobResult(JobOutcome.Failed, FailClean));
            Cleaned.Add(selected);
            return Task.FromResult(new JobResult(JobOutcome.Done, null, new OpCounter { Ok = selected.Count, Bytes = selected.Sum(m => m.Bytes) }));
        }

        public void Cancel() { }
        public IReadOnlyList<string> PathsOf(ItemMeasure m) => new[] { @"C:\x\" + m.Item.Id, @"C:\x\" + m.Item.Id + "-2" };
        public void OpenLocation(string path) { }

        public Task<bool> CloseAsync(string profileId)
        {
            Closed.Add(profileId);
            Gated = null;   // closed now
            return Task.FromResult(true);
        }

        public int? SavedDays(string itemId) => Days.TryGetValue(itemId, out var d) ? d : null;
        public void SaveDays(string itemId, int days) => Days[itemId] = days;
        public bool PasswordByDefault => false;
        public (long Desktop, long Code)? ProfileBytes => (40 * 1024 * Mb, 4 * 1024 * Mb);
    }

    private static async Task<(CleanupViewModel Vm, FakeCleanup B, BackupWizardTests.FakeDialogs D)> Measured()
    {
        var b = new FakeCleanup();
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        var vm = new CleanupViewModel(main, () => b);
        await vm.MeasureAsync();
        return (vm, b, dialogs);
    }

    private static CleanupGroupViewModel Group(CleanupViewModel vm, CleanupGroup g) => vm.Groups.Single(x => x.Group == g);

    [Fact]
    public async Task Selecting_safe_items_sums_total()
    {
        var (vm, _, _) = await Measured();
        var safe = Group(vm, CleanupGroup.Safe);
        Assert.All(safe.Rows.Where(r => r.IsSelectable), r => Assert.True(r.IsChecked));   // Safe rows are ticked after a measure
        Assert.All(Group(vm, CleanupGroup.YourCall).Rows, r => Assert.False(r.IsChecked));   // Your call only by the user
        var expected = safe.Rows.Where(r => r.IsChecked).Sum(r => r.Measure.Bytes);
        Assert.Equal(CleanupItemViewModel.Size(expected), vm.TotalText);
        Assert.Equal(L.F("✓ {0} selected", safe.Rows.Count(r => r.IsChecked)), safe.SelectedText);

        var first = safe.Rows.First(r => r.IsChecked);
        first.IsChecked = false;
        Assert.Equal(CleanupItemViewModel.Size(expected - first.Measure.Bytes), vm.TotalText);
        Assert.Equal(L.F("Clean selected ({0})", vm.TotalText), vm.CleanText);
    }

    [Fact]
    public async Task Clean_disabled_when_nothing_selected()
    {
        var (vm, _, _) = await Measured();
        Assert.True(vm.CleanCommand.CanExecute(null));
        foreach (var r in vm.Groups.SelectMany(g => g.Rows)) r.IsChecked = false;
        Assert.False(vm.CleanCommand.CanExecute(null));
        Assert.Equal("", vm.TotalText);
        Assert.Equal(L.T("Clean selected"), vm.CleanText);
    }

    [Fact]
    public async Task Gated_item_shows_close_button_and_is_not_selectable()
    {
        var (vm, b, _) = await Measured();
        var row = Group(vm, CleanupGroup.Safe).Rows.Single(r => r.Item.Id == "desktop-caches" && r.ProfileId == "omair");
        Assert.True(row.IsGated);
        Assert.True(row.ShowClose);
        Assert.False(row.IsSelectable);
        Assert.False(row.IsChecked);
        row.IsChecked = true;
        Assert.False(row.IsChecked);   // cannot be ticked while it waits
        await row.CloseCommand.ExecuteAsync(null);
        await vm.Measuring;
        Assert.Equal(new[] { "omair" }, b.Closed);
        var again = Group(vm, CleanupGroup.Safe).Rows.Single(r => r.Item.Id == "desktop-caches" && r.ProfileId == "omair");
        Assert.False(again.IsGated);   // measured again once Claude closed
    }

    [Fact]
    public async Task After_clean_sizes_are_measured_again()
    {
        var (vm, b, dialogs) = await Measured();
        Assert.Single(b.Measured);
        await vm.CleanAsync();
        var asked = Assert.Single(dialogs.Prompts);
        Assert.Contains(vm.Groups.SelectMany(g => g.Rows).Count(r => r.IsChecked).ToString(System.Globalization.CultureInfo.CurrentCulture), asked.Message);
        Assert.Single(b.Cleaned);
        Assert.All(b.Cleaned[0], m => Assert.Equal(CleanupGroup.Safe, m.Item.Group));
        Assert.Equal(2, b.Measured.Count);   // what is left now
        Assert.Equal(CleanupCatalog.Items.Count, b.Measured[1].Count);
    }

    [Fact]
    public async Task Your_call_items_say_where_things_go_and_emptying_the_quarantine_needs_the_count_typed()
    {
        var (vm, b, dialogs) = await Measured();
        foreach (var r in vm.Groups.SelectMany(g => g.Rows)) r.IsChecked = false;
        Group(vm, CleanupGroup.YourCall).Rows.Single(r => r.Item.Id == "old-backup-folders").IsChecked = true;
        Group(vm, CleanupGroup.YourCall).Rows.Single(r => r.Item.Id == "quarantine").IsChecked = true;
        dialogs.OnPrompt = p =>
        {
            if (p.ShowInput) p.Text = "2";   // the user types the number of items
            return true;
        };
        await vm.CleanAsync();
        Assert.Equal(2, dialogs.Prompts.Count);
        Assert.Contains(L.F("{0}: {1}.", CleanupCatalog.Get("old-backup-folders").Title, L.T("Kept 7 days for undo")), dialogs.Prompts[0].Message);
        Assert.Contains(L.T("Items that go to quarantine free their space after 7 days, or now with 'Deleted items kept for undo'."), dialogs.Prompts[0].Message);
        var typed = dialogs.Prompts[1];
        typed.Text = "3";
        Assert.False(typed.OkCommand.CanExecute(null));   // the number of items (2 here), nothing else
        Assert.Single(b.Cleaned);   // the fake dialog answered "2"
    }

    [Fact]
    public async Task Changing_the_days_saves_them_and_measures_that_item_again()
    {
        var (vm, b, _) = await Measured();
        var row = Group(vm, CleanupGroup.YourCall).Rows.First(r => r.Item.Id == "old-file-history");
        Assert.True(row.HasDays);
        Assert.Equal("30", row.DaysText);
        row.DaysText = "45";
        await vm.Measuring;
        Assert.Equal(45, b.Days["old-file-history"]);
        Assert.Equal(new[] { "old-file-history" }, b.Measured.Last());
        row.DaysText = "x";
        Assert.NotNull(row.DaysError);
    }

    [Fact]
    public async Task Overlapping_items_say_up_to()
    {
        var (vm, _, _) = await Measured();
        foreach (var r in vm.Groups.SelectMany(g => g.Rows)) r.IsChecked = false;
        Group(vm, CleanupGroup.Safe).Rows.Single(r => r.Item.Id == "partial-downloads" && r.ProfileId == "main").IsChecked = true;
        Group(vm, CleanupGroup.YourCall).Rows.Single(r => r.Item.Id == "old-claude-code" && r.ProfileId == "main").IsChecked = true;
        Assert.StartsWith(L.F("up to {0}", "").TrimEnd(), vm.TotalText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_profile_filter_shows_one_profiles_rows_and_the_pcs()
    {
        var (vm, _, _) = await Measured();
        vm.ProfileFilter = vm.ProfileChoices.Single(c => c.Id == "main");
        Assert.All(vm.Groups.SelectMany(g => g.Rows), r => Assert.True(r.ProfileId is null or "main"));
        Assert.Contains(vm.Groups.SelectMany(g => g.Rows), r => r.ProfileId == null);
    }
}
