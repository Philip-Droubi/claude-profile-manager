// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;
using Cpm.Core.Restore;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

public class InterruptedRestoreTests
{
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    public InterruptedRestoreTests() => L.Init("en", AppLanguages.Open);

    [AvaloniaFact]
    public async Task Unfinished_journal_shows_finish_or_undo_at_startup()
    {
        using var h = FakeHome.ThisPc();
        var s = AppServices.Create(h.Roots, new FakePlatform(), () => Now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        // A restore into omair that stopped after step 2 (the app was closed or the PC lost power).
        var staging = Path.Combine(s.Paths.StagingDir, "j1");
        Directory.CreateDirectory(staging);
        RestoreJournal.Save(s.Paths.JournalDir, new RestoreJournalData
        {
            Id = "j1", ProfileId = "omair", DisplayName = "omair", Target = RestoreTarget.AddTo, Step = 2, StagingDir = staging, CreatedUtc = Now.AddMinutes(-5),
        });
        var dialogs = new BackupWizardTests.FakeDialogs { InterruptedChoice = InterruptedChoice.Undo };
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.StartAsync();
        var asked = Assert.Single(dialogs.Interrupted);
        Assert.Contains("omair", asked.Message);
        Assert.Null(RestoreEngine.FindUnfinished(s.Paths.JournalDir));   // undone
        Assert.Contains(main.Log, l => l.Contains(L.F("The unfinished restore into {0} was undone.", "omair"), StringComparison.Ordinal));

        // The dialog itself: Finish and Undo, named, no cut-off text, Finish is the default.
        var w = new InterruptedRestoreDialog(new InterruptedRestoreViewModel("Work – Acme", 4));
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var buttons = w.GetLogicalDescendants().OfType<Button>().ToList();
        Assert.Contains(buttons, b => AutomationProperties.GetName(b) == L.T("Finish the restore") && b.IsDefault);
        Assert.Contains(buttons, b => AutomationProperties.GetName(b) == L.T("Undo the restore"));
        Assert.Empty(LayoutCheck.Run(w));
        w.Close();
    }
}
