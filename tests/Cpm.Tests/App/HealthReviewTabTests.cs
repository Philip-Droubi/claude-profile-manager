// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Headless.XUnit;
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.Core.Health;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>Task 23's review round: what the reviewers confirmed in the Health tab.</summary>
public class HealthReviewTabTests : IDisposable
{
    public HealthReviewTabTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    [AvaloniaFact]
    public async Task A_fix_waits_while_a_task_runs()
    {
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        await main.Health.LoadAsync();
        var row = main.Health.Rows.Single(r => r.Check.Id == "shortcut-missing");
        using (main.Preparing())   // a backup or restore is being prepared
            await row.FixCommand.ExecuteAsync(null);
        Assert.Empty(dialogs.Prompts);
        Assert.Contains(main.Log, l => l.Contains(JobRunner.BusyMessage, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_report_that_cannot_be_copied_is_said()
    {
        var main = new MainViewModel { Dialogs = new BackupWizardTests.FakeDialogs() };
        await main.Health.LoadAsync();
        main.Health.CopyToClipboard = _ => throw new InvalidOperationException("The clipboard is in use.");
        await main.Health.CopyReportCommand.ExecuteAsync(null);   // no crash
        Assert.Equal(L.F("The report could not be copied: {0}", "The clipboard is in use."), main.Health.StatusText);
    }

    [AvaloniaFact]
    public async Task After_a_shortcut_fix_the_check_sees_the_new_shortcuts()
    {
        using var h = FakeHome.ThisPc();
        var s = AppServices.Create(h.Roots, new FakePlatform(), () => new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc));
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        var dialogs = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Health.LoadAsync();
        var row = main.Health.Rows.Single(r => r.Check.Id == "shortcut-missing");
        Assert.True(row.HasFix);
        await row.FixCommand.ExecuteAsync(null);
        Assert.Equal(HealthStatus.Ok, main.Health.Rows.Single(r => r.Check.Id == "shortcut-missing").Check.Status);   // the profiles were found again
    }

    [Fact]
    public void Nothing_is_said_fine_before_the_checks_ran()
    {
        var main = new MainViewModel();
        Assert.Equal(L.T("Checking…"), main.Health.SummaryText);
    }
}
