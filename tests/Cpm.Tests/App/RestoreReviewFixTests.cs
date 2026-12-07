// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.Services;
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Restore;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;
using static Cpm.Tests.App.RestoreWizardTests;

namespace Cpm.Tests.App;

/// <summary>Task 20's review round: what the reviewers confirmed in the restore and move wizards.</summary>
public class RestoreReviewFixTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private const string Shop = @"C:\Users\Alex\work\shop";

    public RestoreReviewFixTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    private static RestorePreview Plain(params string[] blockers) =>
        new(blockers, Array.Empty<(string, bool)>(), 0, Array.Empty<RunningSetting>(), Array.Empty<string>(), 0, false);

    private static async Task<RestoreWizardViewModel> AtRestoreAs(FakeRestore b)
    {
        var vm = new RestoreWizardViewModel(b, @"X:\Claude Backups\omair.cpm");
        await vm.Ready;
        await vm.NextAsync();
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.RestoreAs, vm.Step);
        return vm;
    }

    // ------------------------------------------------------------------ important

    [Fact]
    public async Task A_restore_that_kept_some_profiles_says_so_refreshes_and_finishes_them()
    {
        var b = new FakeRestore
        {
            Manifest = Sample(2),
            OnApply = _ => new JobResult(JobOutcome.Failed, "omair restored could not be put back.", new[] { "omair-restored" }),
        };
        b.Existing.Add(Shop);
        var vm = await AtFolders(b);
        await vm.NextAsync();   // review
        await vm.NextAsync();   // restore: stopped in the second profile, the first could not be put back
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);
        Assert.Equal("omair restored could not be put back.", vm.Error);
        Assert.True(vm.Restored);   // the cards and the lists are found again
        Assert.Equal(new[] { ("omair-restored", true) }, b.Finished);   // the kept new profile still gets its icon and shortcuts
    }

    [Fact]
    public async Task A_failure_in_the_second_profile_puts_the_first_one_back_too()
    {
        using var h = FakeHome.ThisPc();
        var project = Path.Combine(h.Roots.Home, "work", "shop");
        Directory.CreateDirectory(project);
        h.AddDesktopRecord(h.ExtraDesktopData("omair"), "omair-account-0001", "omair-org-0001", "r1", "c1", project, title: "Shop checkout");
        h.AddTranscript(h.ExtraConfig("omair"), project, "c1");
        h.AddTranscript(h.ExtraConfig("philip"), project, "c2");
        var s = AppServices.Create(h.Roots, new FakePlatform(), () => Now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var made = await new BackupBackend(s, d, null).WriteAsync(new BackupOptions(new[] { "omair", "philip" }, BackupPreset.Move, null,
            Path.Combine(h.Roots.Home, "Backups"), null, null, false, false, null), new ArchiveTestBase.Sink());
        Assert.Equal(JobOutcome.Done, made.Outcome);
        var archive = ((BackupResult)made.Value!).ArchivePath;
        Manifest m;
        using (var r = ArchiveReader.Open(archive, null)) m = r.Manifest;

        var backend = new RestoreBackend(s, d, null)
        {
            // The second profile fails while its files go live (a full disk, a file Claude opened meanwhile).
            EngineHookForTest = e => e.Probe = (ev, path) =>
            {
                if (ev == "moved" && path.Contains("philip-restored", StringComparison.OrdinalIgnoreCase)) throw new IOException("The disk is full (test).");
            },
        };
        var draft = new RestoreDraft
        {
            ArchivePath = archive,
            Manifest = m,
            Choices = new Dictionary<string, RestoreChoice>
            {
                ["omair"] = new(RestoreTarget.NewProfile, "omair-restored", "omair restored"),
                ["philip"] = new(RestoreTarget.NewProfile, "philip-restored", "philip restored"),
            },
            FolderChoices = new Dictionary<string, string>(),
            Allowed = Array.Empty<string>(),
        };
        var result = await backend.ApplyAsync(draft, new ArchiveTestBase.Sink());

        Assert.Equal(JobOutcome.Failed, result.Outcome);
        Assert.Null(s.Registry.Find("omair-restored"));   // all or nothing (SPEC R7): the finished one is put back too
        Assert.False(Directory.Exists(Path.Combine(h.Roots.RoamingAppData, "Claude-omair-restored")));
        Assert.False(Directory.Exists(Path.Combine(h.Roots.Home, ".claude-omair-restored")));
        Assert.DoesNotContain(RestoreEngine.ListUndoable(s.Paths.JournalDir, Now), f => f.ProfileId == "omair-restored");
        Assert.Null(RestoreEngine.FindUnfinished(s.Paths.JournalDir));
        Assert.True(result.Value is not IReadOnlyList<string> { Count: > 0 }, "nothing is left restored");
    }

    [Fact]
    public async Task B_opening_one_restored_profile_lists_it_on_the_others_sign_in_step()
    {
        var b = new FakeRestore { Manifest = Sample(2) };
        b.Existing.Add(Shop);
        var vm = await AtFolders(b);
        await vm.NextAsync();
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Done, vm.Step);
        var (first, second) = (vm.DoneProfiles[0], vm.DoneProfiles[1]);
        Assert.Empty(second.SignIn.RunningOthers);
        var wait = first.SignIn.OpenAndWaitAsync();   // Claude omair restored is open now
        Assert.Contains(second.SignIn.RunningOthers, r => r.Id == "omair-restored");
        b.SignIn.SetResult((SignInOutcome.SignedIn, new AccountInfo("alex@example.com", null, null, "acc-0", null, AccountSource.CodeConfig)));
        await wait;
        Assert.Single(second.SignIn.RunningOthers, r => r.Id == "omair-restored");   // listed once, however often it refreshes
    }

    // ------------------------------------------------------------------ minor

    [Fact]
    public async Task Review_blockers_can_be_checked_again()
    {
        var calls = 0;
        var b = new FakeRestore { OnPreview = _ => ++calls == 1 ? Plain("Close Claude (omair) first, then try again.") : Plain() };
        b.Existing.Add(Shop);
        var vm = await AtFolders(b);
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);
        Assert.True(vm.HasBlockers);
        Assert.Equal(L.T("Check again"), vm.NextText);
        Assert.True(vm.NextCommand.CanExecute(null));
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);
        Assert.False(vm.HasBlockers);
        Assert.Equal(L.T("Restore"), vm.NextText);
        Assert.Empty(b.Applied);
    }

    [Fact]
    public async Task Name_clashes_between_rows_are_checked_on_every_row()
    {
        var b = new FakeRestore { Manifest = Sample(2) };
        var vm = await AtRestoreAs(b);
        var (a, w) = (vm.Targets[0], vm.Targets[1]);
        a.NewName = "Work restored";
        Assert.NotNull(a.NameError);
        Assert.False(vm.NextCommand.CanExecute(null));
        w.NewName = "Work copy";
        Assert.Null(a.NameError);   // the clash went away with the other row's new name
        Assert.True(vm.NextCommand.CanExecute(null));

        w.IsIncluded = false;
        w.NewName = "Work restored";
        Assert.True(vm.NextCommand.CanExecute(null));   // an unticked row clashes with nothing
        w.IsIncluded = true;
        Assert.False(vm.NextCommand.CanExecute(null));   // ticked again, it does
    }

    [Fact]
    public async Task A_folder_that_cannot_be_used_says_so()
    {
        var b = new FakeRestore { OnMap = (_, cwd) => cwd };   // the mapping cannot hold the chosen folder (a network share)
        b.Existing.Add(@"\\server\share\shop");
        var vm = await AtFolders(b);
        vm.PickFolder = _ => Task.FromResult<string?>(@"\\server\share\shop");
        await vm.FolderRows[0].ChooseAsync();
        Assert.False(vm.FolderRows[0].Found);
        Assert.Equal(L.F("{0} cannot be used as a project folder. Choose a folder on a drive of this PC.", L.LtrPath(@"\\server\share\shop")), vm.Error);
        Assert.False(vm.Draft().FolderChoices.ContainsKey(Shop));
    }

    [Fact]
    public async Task Signing_in_as_the_backups_account_is_fine_even_when_another_profile_uses_it()
    {
        var b = new FakeRestore();
        var step = new SignInStepViewModel(b, "omair-restored", "omair restored", "acc-0", "alex@example.com");
        var wait = step.OpenAndWaitAsync();
        b.SignIn.SetResult((SignInOutcome.SameAccountAsOther, new AccountInfo("alex@example.com", null, null, "acc-0", null, AccountSource.CodeConfig)));
        await wait;
        Assert.True(step.IsSignedIn);
        Assert.False(step.HasWarning);
        Assert.Equal(L.F("Signed in as {0}", "alex@example.com"), step.SignInStatus);

        var b2 = new FakeRestore();
        var other = new SignInStepViewModel(b2, "omair-restored", "omair restored", "acc-0", "alex@example.com");
        var wait2 = other.OpenAndWaitAsync();
        b2.SignIn.SetResult((SignInOutcome.SameAccountAsOther, new AccountInfo("lina@example.com", null, null, "acc-9", null, AccountSource.CodeConfig)));
        await wait2;
        Assert.True(other.HasWarning);
        Assert.Equal(L.F("Claude shows these sessions only to {0}.", "alex@example.com"), other.SignInStatus);
    }

    [Fact]
    public async Task An_account_without_an_id_is_compared_by_email()
    {
        var b = new FakeRestore();
        var step = new SignInStepViewModel(b, "omair-restored", "omair restored", "acc-0", "alex@example.com");
        var wait = step.OpenAndWaitAsync();
        b.SignIn.SetResult((SignInOutcome.SignedIn, new AccountInfo("lina@example.com", null, null, null, null, AccountSource.CodeConfig)));
        await wait;
        Assert.True(step.HasWarning);
        Assert.Equal(L.F("Claude shows these sessions only to {0}.", "alex@example.com"), step.SignInStatus);
    }

    [Fact]
    public async Task Add_to_a_profile_asks_for_no_particular_account()
    {
        var b = new FakeRestore();
        b.Existing.Add(Shop);
        var vm = await AtRestoreAs(b);
        vm.Targets[0].IsAddTo = true;
        vm.Targets[0].SelectedExisting = b.Profiles.Single(p => p.Id == "omair");
        await vm.NextAsync();   // folders
        await vm.NextAsync();   // review
        await vm.NextAsync();   // restore
        Assert.Equal(RestoreWizardViewModel.Done, vm.Step);
        var done = Assert.Single(vm.DoneProfiles);
        Assert.Equal(L.F("Open Claude {0} to see the restored sessions. If it is not signed in yet, sign in as {1}.", "omair", "alex@example.com"), done.Text);
        // Signed in, its sessions were put under its own account: any account is right.
        var wait = done.SignIn.OpenAndWaitAsync();
        b.SignIn.SetResult((SignInOutcome.SignedIn, new AccountInfo("lina@example.com", null, null, "acc-9", null, AccountSource.CodeConfig)));
        await wait;
        Assert.False(done.SignIn.HasWarning);
        Assert.Empty(b.Finished);   // no icon or shortcuts for a profile that already has them
    }

    [Fact]
    public async Task Settings_rows_name_their_profile_and_keep_commands_readable_right_to_left()
    {
        L.Init("ar", AppLanguages.Open);
        var b = new FakeRestore
        {
            Manifest = Sample(2),
            Preview = new RestorePreview(Array.Empty<string>(), Array.Empty<(string, bool)>(), 0,
                new[] { new RunningSetting("hook1", "hook", "npm test") { Tick = "work/hook1#a1" } }, Array.Empty<string>(), 0, true),
        };
        b.Existing.Add(Shop);
        var vm = await AtFolders(b);
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Settings, vm.Step);
        var row = Assert.Single(vm.RunningSettings);
        Assert.Equal(L.F("{0}: {1}", "Work", L.T("hook")), row.Title);
        Assert.Equal(L.Ltr("npm test"), row.CommandText);
        Assert.NotEqual("npm test", row.CommandText);   // isolated, so it reads left to right in Arabic
    }

    [Fact]
    public async Task The_restores_cancel_button_is_named_for_the_restore()
    {
        var vm = new RestoreWizardViewModel(new FakeRestore(), @"X:\Claude Backups\omair.cpm");
        await vm.Ready;
        Assert.Equal(L.T("Cancel the restore"), vm.Job.CancelName);
        Assert.Equal(L.T("Cancel the backup"), new JobPanelViewModel(() => { }).CancelName);
    }

    [Fact]
    public async Task Back_waits_while_a_step_is_working()
    {
        var b = new FakeRestore { PreviewGate = new TaskCompletionSource() };
        b.Existing.Add(Shop);
        var vm = await AtFolders(b);
        var next = vm.NextAsync();   // the preview is being made
        Assert.False(vm.BackCommand.CanExecute(null));
        Assert.True(vm.IsBusy);
        b.PreviewGate.SetResult();
        await next;
        Assert.True(vm.BackCommand.CanExecute(null));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void An_undo_that_did_not_finish_is_offered_only_as_undo()
    {
        var vm = new InterruptedRestoreViewModel("omair", 5, undoing: true);
        Assert.False(vm.CanFinish);
        Assert.False(vm.FinishCommand.CanExecute(null));
        Assert.Contains("omair", vm.Message);
        Assert.Equal(L.F("An undo of the restore into {0} did not finish: the app was closed or the PC turned off while it ran.", "omair"), vm.Message);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task An_interrupted_undo_at_start_is_offered_as_undo_and_logged_as_undone()
    {
        using var h = FakeHome.ThisPc();
        var s = AppServices.Create(h.Roots, new FakePlatform(), () => Now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        var staging = Path.Combine(s.Paths.StagingDir, "j2");
        Directory.CreateDirectory(staging);
        var data = new RestoreJournalData
        {
            Id = "j2", ProfileId = "omair", DisplayName = "omair", Target = RestoreTarget.AddTo, Step = 5, StagingDir = staging, CreatedUtc = Now.AddMinutes(-5),
        };
        data.Data["undoing"] = "1";
        RestoreJournal.Save(s.Paths.JournalDir, data);
        var dialogs = new BackupWizardTests.FakeDialogs { InterruptedChoice = InterruptedChoice.Undo };
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.StartAsync();
        Assert.False(Assert.Single(dialogs.Interrupted).CanFinish);
        Assert.Contains(main.Log, l => l.Contains(L.F("The unfinished restore into {0} was undone.", "omair"), StringComparison.Ordinal));
    }
}
