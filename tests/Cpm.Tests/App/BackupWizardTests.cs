// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cpm.App;
using Cpm.App.Services;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Tests.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

public class BackupWizardTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The wizard's backend without any files: plans are made up, DestinationCheck is the real one.</summary>
    internal sealed class FakeBackup : IBackupBackend
    {
        public List<BackupOptions> Planned { get; } = new();
        public List<BackupOptions> Written { get; } = new();
        public Func<BackupOptions, Task>? PlanGate { get; set; }
        private int _active;
        public int MaxActivePlans { get; private set; }
        public TaskCompletionSource<JobResult>? WriteGate { get; set; }
        public JobResult? WriteResult { get; set; }
        public TaskCompletionSource<JobResult>? CheckGate { get; set; }
        public int Cancels { get; private set; }
        public Dictionary<string, string> Hints { get; } = new();
        public List<Exclusion> Excluded { get; } = new();
        public IDriveFacts? DrivesOverride { get; set; }
        public string Folder { get; set; } = @"X:\Claude Backups";
        public JobResult? CheckResult { get; set; }
        public long? LowMemory { get; set; }
        public TaskCompletionSource<IReadOnlyList<BackupEntry>>? ListGate { get; set; }
        public TaskCompletionSource? RunningGate { get; set; }
        public HashSet<string> ExistingFolders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ManualResetEventSlim? SlowDisk { get; set; }
        public List<string> Closed { get; } = new();
        public List<FinishedRestore> Undone { get; } = new();
        public List<BackupProfileChoice> Running { get; set; } = new();
        public long Largest { get; set; } = 1L << 20;
        public ArchiveTestBase.FakeDrives FakeDrives { get; } = new();
        public List<BackupEntry> Entries { get; set; } = new();
        public List<FinishedRestore> Restores { get; set; } = new();
        public Dictionary<string, FinishedRestore> RestoreByFolder { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<BackupProfileChoice> Profiles { get; } = new[] { new BackupProfileChoice("main", "Main"), new BackupProfileChoice("omair", "omair") };
        public string BackupFolder => Folder;
        public bool PasswordByDefault => true;
        public IDriveFacts Drives => DrivesOverride ?? FakeDrives;
        public string ClaudeDriveRoot => @"C:\";
        public IReadOnlyList<string> FolderSuggestions => new[] { @"X:\Claude Backups", @"Y:\Claude Backups" };
        public void SaveFolder(string folder) { }

        public List<CancelFlag?> PlanFlags { get; } = new();

        public async Task<BackupPlan> PlanAsync(BackupOptions o, CancelFlag? c = null)
        {
            Planned.Add(o);
            PlanFlags.Add(c);
            MaxActivePlans = Math.Max(MaxActivePlans, Interlocked.Increment(ref _active));
            try
            {
                if (PlanGate != null) await PlanGate(o);
                return Plan(o);
            }
            finally { Interlocked.Decrement(ref _active); }
        }

        private BackupPlan Plan(BackupOptions o)
        {
            var files = o.ProfileIds.Select(id => new PlannedFile(@"C:\x\" + id, "codeConfig", "projects/a.jsonl", Largest, true, false, id)).ToList();
            var blockers = new List<string>();
            if (o.Preset == BackupPreset.FullCopyThisPc && string.IsNullOrEmpty(o.Password))
                blockers.Add(L.T("A full copy holds your sign-in, so it needs a password."));
            var skipped = o.SkipDesktopFor ?? Array.Empty<string>();
            foreach (var r in Running.Where(r => o.ProfileIds.Contains(r.Id) && !skipped.Contains(r.Id)))
                blockers.Add(L.F("Close Claude ({0}) to back up its app data, or choose to back up only the Claude Code sessions.", r.Name));
            var (b, w) = DestinationCheck.Run(o.Folder, files.Sum(f => f.Size), files.Max(f => f.Size), Drives);
            blockers.AddRange(b);
            return new BackupPlan(files, Excluded.ToList(), files.Sum(f => f.Size), blockers, w.Concat(skipped.Select(id => "app data left out: " + id)).ToList(),
                @"C:\Users\Alex", Array.Empty<ManifestProfile>(), Array.Empty<ManifestProject>(), Array.Empty<ManifestSession>());
        }

        public async Task<IReadOnlyList<BackupProfileChoice>> RunningAsync(IReadOnlyList<string> ids)
        {
            if (RunningGate != null) await RunningGate.Task;
            return Running.Where(r => ids.Contains(r.Id)).ToList();
        }

        public bool FolderExists(string path)
        {
            SlowDisk?.Wait(3000);
            return ExistingFolders.Contains(path);
        }

        public Task<bool> CloseAsync(string id)
        {
            Closed.Add(id);
            Running = Running.Where(r => r.Id != id).ToList();
            return Task.FromResult(true);
        }

        public Task<JobResult> WriteAsync(BackupOptions o, IProgressSink sink)
        {
            Written.Add(o);
            return WriteGate?.Task ?? Task.FromResult(WriteResult
                ?? new JobResult(JobOutcome.Done, null, new BackupResult(Path.Combine(o.Folder, "omair.cpm"), 10, Array.Empty<string>(), Array.Empty<string>())));
        }

        public void Cancel()
        {
            Cancels++;
            WriteGate?.TrySetResult(new JobResult(JobOutcome.Cancelled, null));
            CheckGate?.TrySetResult(new JobResult(JobOutcome.Cancelled, null));
        }

        public Task<JobResult> CheckAsync(string path, string? password, IProgressSink sink) =>
            CheckGate?.Task ?? Task.FromResult(CheckResult ?? new JobResult(JobOutcome.Done, null, new VerifyResult(true, Array.Empty<string>())));
        public string? HintOf(string path)
        {
            SlowDisk?.Wait(3000);
            return Hints.TryGetValue(path, out var h) ? h : null;
        }
        public long? LowMemoryFreeMb() => LowMemory;
        public List<string> Shown { get; } = new();

        public void ShowInFolder(string path)
        {
            SlowDisk?.Wait(3000);
            lock (Shown) Shown.Add(path);
        }
        public Task<IReadOnlyList<BackupEntry>> ListAsync() => ListGate?.Task ?? Task.FromResult<IReadOnlyList<BackupEntry>>(Entries);
        public Task<IReadOnlyList<FinishedRestore>> UndoableAsync() => Task.FromResult<IReadOnlyList<FinishedRestore>>(Restores);
        public FinishedRestore? RestoreOf(BackupEntry automatic, IReadOnlyList<FinishedRestore> undoable) =>
            RestoreByFolder.TryGetValue(automatic.Path, out var f) && undoable.Contains(f) ? f : null;

        public TaskCompletionSource<string?>? UndoGate { get; set; }

        public async Task<string?> UndoAsync(FinishedRestore f)
        {
            if (UndoGate != null) return await UndoGate.Task;
            Undone.Add(f);
            Restores.Remove(f);
            return null;
        }
    }

    /// <summary>Answers every prompt with OK, typing the password into its password fields; records wizards.</summary>
    internal sealed class FakeDialogs : IDialogs
    {
        public string Password { get; set; } = "pw-1234";
        public bool Accept { get; set; } = true;
        public List<DeleteProfileViewModel> Deletes { get; } = new();
        public Func<DeleteProfileViewModel, Task>? OnDelete { get; set; }
        public Func<PromptViewModel, bool>? OnPrompt { get; set; }
        public List<PromptViewModel> Prompts { get; } = new();
        public List<BackupWizardViewModel> Wizards { get; } = new();
        public Task ShowAddProfileAsync(AddProfileViewModel vm) => Task.CompletedTask;
        public Task<bool> ShowCloseClaudeAsync(CloseClaudeViewModel vm) => Task.FromResult(true);
        public Task ShowDeleteAsync(DeleteProfileViewModel vm)
        {
            Deletes.Add(vm);
            return OnDelete?.Invoke(vm) ?? Task.CompletedTask;
        }

        public Task<bool> ShowPromptAsync(PromptViewModel vm)
        {
            Prompts.Add(vm);
            if (vm.Password != null)
            {
                vm.Password.Password = Password;
                vm.Password.Confirm = Password;
            }
            if (vm.IsPassword) vm.Text = Password;
            return Task.FromResult(Accept && (OnPrompt?.Invoke(vm) ?? true) && vm.OkCommand.CanExecute(null));
        }

        public Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public Task ShowBackupWizardAsync(BackupWizardViewModel vm)
        {
            Wizards.Add(vm);
            return Task.CompletedTask;
        }

        public List<RestoreWizardViewModel> Restores { get; } = new();
        public List<MoveViewModel> Moves { get; } = new();
        public List<InterruptedRestoreViewModel> Interrupted { get; } = new();
        public InterruptedChoice InterruptedChoice { get; set; } = InterruptedChoice.Later;
        public string? OpenFile { get; set; }

        public Task ShowRestoreWizardAsync(RestoreWizardViewModel vm)
        {
            Restores.Add(vm);
            return Task.CompletedTask;
        }

        public Task ShowMoveAsync(MoveViewModel vm)
        {
            Moves.Add(vm);
            return Task.CompletedTask;
        }

        public Task<string?> PickOpenFileAsync(string title, string extension) => Task.FromResult(OpenFile);

        public Task<InterruptedChoice> ShowInterruptedRestoreAsync(InterruptedRestoreViewModel vm)
        {
            Interrupted.Add(vm);
            return Task.FromResult(InterruptedChoice);
        }
    }

    public BackupWizardTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    private static async Task<BackupWizardViewModel> AtProtect(FakeBackup b, BackupPreset preset = BackupPreset.SessionsAndSettings)
    {
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        vm.Preset = preset;
        await vm.NextAsync();
        Assert.Equal(1, vm.Step);
        await vm.NextAsync();
        Assert.Equal(2, vm.Step);
        return vm;
    }

    [Fact]
    public async Task Password_mismatch_blocks_next()
    {
        var vm = await AtProtect(new FakeBackup());
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.Protect.Password = "correct horse 1";
        vm.Protect.Confirm = "correct horse 2";
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Equal(L.T("The passwords don't match."), vm.Protect.Error);
        vm.Protect.Confirm = "correct horse 1";
        Assert.Null(vm.Protect.Error);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal(L.T("If you forget this password, nobody can open this backup."), vm.Protect.ForgetWarning);
        Assert.True(vm.Protect.StrengthLevel > 0);
    }

    [Fact]
    public async Task Full_copy_requires_password()
    {
        var b = new FakeBackup();
        var vm = await AtProtect(b, BackupPreset.FullCopyThisPc);
        Assert.False(vm.Protect.NoneAllowed);
        vm.Protect.NoPassword = true;
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.Protect.NoPassword = false;
        vm.Protect.Password = vm.Protect.Confirm = "pw-1234";
        Assert.True(vm.NextCommand.CanExecute(null));

        // The other presets may go without one, with the warning shown.
        vm.BackCommand.Execute(null);
        vm.BackCommand.Execute(null);
        vm.Preset = BackupPreset.SessionsAndSettings;
        await vm.NextAsync();
        await vm.NextAsync();
        Assert.True(vm.Protect.NoneAllowed);
        vm.Protect.NoPassword = true;
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.True(vm.Protect.ShowNoPasswordWarning);
        Assert.Equal(L.T("Anyone who gets the file can read your sessions, your code and any API keys in your settings."), vm.Protect.NoPasswordWarning);
        await vm.NextAsync();
        Assert.Null(b.Planned[^1].Password);
    }

    [Fact]
    public async Task Fat32_blocker_is_shown_in_check_step()
    {
        var b = new FakeBackup { Largest = 5L << 30 };
        b.FakeDrives.Fact = new DriveFact(@"X:\", 500L << 30, DriveType.Removable, "FAT32");
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.Equal(3, vm.Step);
        Assert.Contains(vm.Blockers, x => x.Contains("FAT32", StringComparison.Ordinal));
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.NotEqual("", vm.EstimateText);
        Assert.Contains("X:", vm.FreeText);
    }

    [Fact]
    public async Task Running_profile_offers_back_up_without_them()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair") } };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        var row = Assert.Single(vm.RunningProfiles);
        Assert.Equal(L.F("{0} is open. Close it to include its Cowork sessions and settings.", "omair"), row.Text);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.True(vm.BackUpWithoutThemCommand.CanExecute(null));

        await vm.BackUpWithoutThemAsync();
        Assert.True(vm.SkipDesktopParts);
        Assert.Equal(new[] { "omair" }, b.Planned[^1].SkipDesktopFor);
        Assert.Empty(vm.Blockers);
        Assert.Empty(vm.RunningProfiles);
        Assert.True(vm.NextCommand.CanExecute(null));

        // Closing it instead keeps its app data in the backup.
        var b2 = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair") } };
        var vm2 = await AtProtect(b2);
        vm2.Protect.NoPassword = true;
        await vm2.NextAsync();
        await vm2.RunningProfiles[0].CloseAsync();
        Assert.Equal(new[] { "omair" }, b2.Closed);
        Assert.False(vm2.SkipDesktopParts);
        Assert.Empty(vm2.Blockers);
        Assert.True(vm2.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undoable_restores_are_listed_with_undo()
    {
        var f = new FinishedRestore(@"C:\j\r1.json", "omair", RestoreTarget.Replace, Now.AddHours(-2), new[] { @"C:\Users\Alex\.claude-omair\notes.md" });
        var auto = new BackupEntry(@"C:\cpm\automatic-backups\20261123-100000-omair", "omair", Now.AddHours(-2), 2048, false, BackupCatalog.AutomaticStatus, true);
        var old = new BackupEntry(@"C:\cpm\automatic-backups\20261101-100000-main", "main", Now.AddDays(-22), 2048, false, BackupCatalog.AutomaticStatus, true);
        var plain = new BackupEntry(@"X:\Claude Backups\omair 2026-11-20 0900.cpm", "omair", Now.AddDays(-3), 4096, false, BackupCatalog.Ok, false);
        var b = new FakeBackup { Restores = new() { f }, Entries = new() { auto, plain, old } };
        b.RestoreByFolder[auto.Path] = f;
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();

        var row = Assert.Single(vm.Undoable);
        Assert.Contains("omair", row.Text);
        Assert.True(row.HasChanged);
        Assert.True(row.UndoCommand.CanExecute(null));
        Assert.Equal(3, vm.Entries.Count);
        var autoRow = vm.Entries.Single(e => e.Entry == auto);
        Assert.True(autoRow.IsAutomatic);
        Assert.True(autoRow.CanUndo);
        Assert.False(vm.Entries.Single(e => e.Entry == old).CanUndo);   // its restore can no longer be undone
        Assert.False(vm.Entries.Single(e => e.Entry == plain).CanUndo);

        await autoRow.UndoAsync();
        Assert.Equal(new[] { f }, b.Undone);
        Assert.Empty(vm.Undoable);
    }

    [Fact]
    public async Task Backup_first_asks_for_password_when_password_by_default()
    {
        var backups = new List<string?>();
        var deleted = 0;
        DeleteProfileViewModel Make(bool byDefault) => new("omair",
            new[] { new DeletePartViewModel(ProfilePart.DesktopData, "Claude data", 1L << 20) }, Array.Empty<string>(),
            _ => { deleted++; return Task.FromResult<string?>(null); },
            backUpFirst: pw => { backups.Add(pw); return Task.FromResult<string?>(null); }, passwordByDefault: byDefault);

        var vm = Make(true);
        Assert.True(vm.BackUpFirstEnabled);
        Assert.True(vm.BackUpFirst);
        Assert.True(vm.AsksPassword);
        Assert.False(vm.DeleteCommand.CanExecute(null));
        vm.Password.Password = "pw-1234";
        vm.Password.Confirm = "pw-1234";
        Assert.True(vm.DeleteCommand.CanExecute(null));
        await vm.DeleteAsync();
        Assert.Equal(new string?[] { "pw-1234" }, backups);
        Assert.Equal(1, deleted);
        Assert.Equal("", vm.Password.Password);   // never kept

        // Unticked, nothing is asked and nothing is backed up.
        var off = Make(true);
        off.BackUpFirst = false;
        Assert.False(off.AsksPassword);
        Assert.True(off.DeleteCommand.CanExecute(null));
        await off.DeleteAsync();
        Assert.Single(backups);

        // Without passwordByDefault the backup is made without a password and nothing is asked.
        var plain = Make(false);
        Assert.False(plain.AsksPassword);
        await plain.DeleteAsync();
        Assert.Equal(new string?[] { "pw-1234", null }, backups);
    }

    [Fact]
    public async Task A_failed_backup_first_stops_the_delete()
    {
        var deleted = 0;
        var vm = new DeleteProfileViewModel("omair", new[] { new DeletePartViewModel(ProfilePart.DesktopData, "Claude data", 1) }, Array.Empty<string>(),
            _ => { deleted++; return Task.FromResult<string?>(null); },
            backUpFirst: _ => Task.FromResult<string?>("There is not enough free space."), passwordByDefault: false);
        await vm.DeleteAsync();
        Assert.Equal(0, deleted);
        Assert.Equal("There is not enough free space.", vm.Error);
        Assert.False(vm.IsDone);
    }

    [Fact]
    public async Task First_run_back_up_now_finishes_and_opens_the_wizard_with_every_profile()
    {
        var dialogs = new FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        main.StartFirstRun(new DemoData.DemoFirstRun());
        var fr = main.FirstRun!;
        for (var i = 0; i < 4; i++) await fr.NextAsync();
        Assert.Equal(4, fr.Step);
        Assert.True(fr.BackUpNowCommand.CanExecute(null));
        fr.BackUpNowCommand.Execute(null);
        await main.AfterFirstRun;
        Assert.Null(main.FirstRun);
        var wizard = Assert.Single(dialogs.Wizards);
        Assert.All(wizard.Profiles, p => Assert.True(p.IsChecked));
    }

    // ------------------------------------------------------------------ on a fake home, with the real backend

    private static AppServices Services(FakeHome h, FakePlatform platform, string dest)
    {
        var s = AppServices.Create(h.Roots, platform, () => Now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        s.Settings.Write("backupFolder", dest);
        return s;
    }

    private static void OmairWithASession(FakeHome h)
    {
        var project = Path.Combine(h.Roots.Home, "work", "shop");
        Directory.CreateDirectory(project);
        h.AddDesktopRecord(h.ExtraDesktopData("omair"), "omair-account-0001", "omair-org-0001", "r1", "c1", project, title: "Shop checkout");
        h.AddTranscript(h.ExtraConfig("omair"), project, "c1");
    }

    [AvaloniaFact]
    public async Task Wizard_on_fake_home_writes_a_verifiable_cpm()
    {
        using var h = FakeHome.ThisPc();
        OmairWithASession(h);
        var platform = new FakePlatform();
        var dest = Path.Combine(h.Roots.Home, "Backups");
        var s = Services(h, platform, dest);
        var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var backend = new BackupBackend(s, d, null);
        var vm = new BackupWizardViewModel(backend, new[] { "omair" });
        await vm.Ready;
        Assert.Equal(new[] { "omair" }, vm.Profiles.Where(p => p.IsChecked).Select(p => p.Id));
        await vm.NextAsync();
        Assert.Equal(dest, vm.Folder);
        await vm.NextAsync();
        vm.Protect.Password = vm.Protect.Confirm = "pw-1234";
        vm.Protect.Hint = "the usual";
        await vm.NextAsync();
        Assert.Equal(3, vm.Step);
        Assert.Empty(vm.Blockers);
        await vm.NextAsync();
        Assert.True(vm.Step == 5, vm.Error);

        var path = vm.ArchivePath!;
        Assert.True(File.Exists(path));
        Assert.Equal(dest, Path.GetDirectoryName(path));
        Assert.True(ArchiveReader.IsEncrypted(path));
        Assert.Equal("the usual", ArchiveReader.ReadHint(path));
        using (var r = ArchiveReader.Open(path, "pw-1234"))
        {
            Assert.True(r.Verify(new CancelFlag(), new ArchiveTestBase.Sink()).Ok);
            Assert.Contains(r.Manifest.Files, f => f.Rel.EndsWith("c1.jsonl", StringComparison.Ordinal));
            Assert.Equal(new[] { "omair" }, r.Manifest.Profiles.Select(p => p.Id));
        }
        Assert.Equal(L.T("Backup made and checked."), vm.DoneText);
        Assert.Equal(BackupCatalog.Checked, (await backend.ListAsync()).Single(e => e.Path == path).Status);   // its own check is remembered
        await vm.CheckAgainAsync();
        Assert.Contains(L.T("Checked again"), vm.CheckText);
        vm.Close();
        Assert.Equal("", vm.Protect.Password);
        Assert.DoesNotContain("pw-1234", File.ReadAllText(s.Paths.SettingsFile));
        Assert.DoesNotContain("pw-1234", File.ReadAllText(s.Paths.ActivityLogFile));
    }

    [Fact]
    public async Task Card_back_up_asks_for_the_password_in_its_confirm_dialog()
    {
        using var h = FakeHome.ThisPc();
        OmairWithASession(h);
        var platform = new FakePlatform();
        var dest = Path.Combine(h.Roots.Home, "Backups");
        var s = Services(h, platform, dest);
        s.Settings.Write("passwordByDefault", "1");
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();

        var made = await main.Backup.QuickBackUpAsync(new[] { "omair" }, null, "omair");
        Assert.True(made.Made, made.Error);
        var prompt = Assert.Single(dialogs.Prompts);
        Assert.NotNull(prompt.Password);
        Assert.Equal("", prompt.Password!.Password);   // cleared once used
        var file = Assert.Single(Directory.GetFiles(dest, "*.cpm"));
        Assert.True(ArchiveReader.IsEncrypted(file));
        using (var r = ArchiveReader.Open(file, "pw-1234"))
            Assert.True(r.Verify(new CancelFlag(), new ArchiveTestBase.Sink()).Ok);
        Assert.NotNull(s.Registry.Find("omair")?.LastBackupUtc);

        // Without passwordByDefault the dialog only confirms, and the backup has no password.
        s.Settings.Write("passwordByDefault", "0");
        Directory.Delete(dest, true);
        Assert.True((await main.Backup.QuickBackUpAsync(new[] { "omair" }, new[] { "local_r1" }, "omair", needsAppData: true)).Made);
        Assert.Null(dialogs.Prompts[^1].Password);
        var one = Assert.Single(Directory.GetFiles(dest, "*.cpm"));
        Assert.False(ArchiveReader.IsEncrypted(one));
        using (var r = ArchiveReader.Open(one, null))
            Assert.Contains(r.Manifest.Files, f => f.Rel.EndsWith("c1.jsonl", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Loading_profiles_purges_expired_automatic_backups()
    {
        using var h = FakeHome.ThisPc();
        var platform = new FakePlatform();
        var s = Services(h, platform, Path.Combine(h.Roots.Home, "Backups"));
        var old = Path.Combine(s.Paths.AutomaticBackupsDir, Now.AddDays(-30).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-omair");
        var recent = Path.Combine(s.Paths.AutomaticBackupsDir, Now.AddDays(-1).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-omair");
        h.Write(Path.Combine(old, "codeConfig", "a.json"), "{}");
        h.Write(Path.Combine(recent, "codeConfig", "a.json"), "{}");
        var main = new MainViewModel(s);
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
    }

    // ------------------------------------------------------------------ review fixes

    private sealed class SlowDrives : IDriveFacts
    {
        public ManualResetEventSlim Gate { get; } = new(false);
        public DriveFact For(string folder)
        {
            Gate.Wait(3000);
            return new DriveFact(@"X:\", 500L << 30, DriveType.Fixed, "NTFS");
        }
        public bool IsInSyncFolder(string folder) => false;
    }

    private const string ArabicRules = """
        @name = العربية
        @rtl = yes
        en: not in the allow-list
        ar: ليس في القائمة المسموح بها
        """;

    [Fact]
    public async Task Back_up_without_them_leaves_out_only_the_open_profiles_says_so_and_resets_on_back()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("main", "Main") } };
        var vm = new BackupWizardViewModel(b);   // Main (open) and omair (closed)
        await vm.Ready;
        await vm.NextAsync();
        await vm.NextAsync();
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.Single(vm.RunningProfiles);
        await vm.BackUpWithoutThemAsync();
        Assert.Equal(new[] { "main" }, b.Planned[^1].SkipDesktopFor);
        Assert.True(vm.HasSkipNote);
        Assert.Contains("Main", vm.SkipNote);
        Assert.DoesNotContain("omair", vm.SkipNote);
        await vm.NextAsync();
        Assert.Equal(5, vm.Step);
        Assert.Contains(vm.DoneWarnings, w => w.Contains("Main", StringComparison.Ordinal));   // still said on Done
        Assert.Equal(new[] { "main" }, b.Written[^1].SkipDesktopFor);

        // Going back forgets the choice.
        var vm2 = new BackupWizardViewModel(b);
        await vm2.Ready;
        await vm2.NextAsync();
        await vm2.NextAsync();
        vm2.Protect.NoPassword = true;
        await vm2.NextAsync();
        await vm2.BackUpWithoutThemAsync();
        vm2.BackCommand.Execute(null);
        Assert.False(vm2.SkipDesktopParts);
        Assert.False(vm2.HasSkipNote);
        await vm2.NextAsync();
        Assert.Null(b.Planned[^1].SkipDesktopFor);
        Assert.Single(vm2.RunningProfiles);
    }

    [Fact]
    public async Task A_network_folder_with_unknown_free_space_can_be_used()
    {
        var b = new FakeBackup();
        b.FakeDrives.Fact = new DriveFact(@"\\nas\Backups\", -1, DriveType.Network, "");
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        await vm.NextAsync();
        vm.Folder = @"\\nas\Backups\Claude";
        await vm.FolderNotesTask;
        Assert.DoesNotContain(vm.FolderNotes, n => n == L.T("This drive has little free space left."));
        Assert.Contains(L.T("unknown"), vm.FolderFreeText);
        await vm.NextAsync();
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.Empty(vm.Blockers);
        Assert.True(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Done_waits_for_check_again_and_closing_stops_it()
    {
        var b = new FakeBackup();
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        await vm.NextAsync();
        Assert.Equal(5, vm.Step);
        b.CheckGate = new TaskCompletionSource<JobResult>();
        var check = vm.CheckAgainAsync();
        Assert.False(vm.NextCommand.CanExecute(null));   // Done waits
        Assert.False(vm.RequestClose());                 // closing stops the check first
        Assert.Equal(1, b.Cancels);
        await check;
        var closed = 0;
        vm.CloseRequested += (_, _) => closed++;
        Assert.True(vm.RequestClose());
    }

    [Fact]
    public async Task An_older_check_never_replaces_a_newer_one_and_back_waits_while_checking()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair") } };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        var gates = new List<TaskCompletionSource>();
        b.PlanGate = _ =>
        {
            var t = new TaskCompletionSource();
            gates.Add(t);
            return t.Task;
        };
        var first = vm.NextAsync();                 // check A
        Assert.True(vm.IsChecking);
        Assert.False(vm.BackCommand.CanExecute(null));
        Assert.False(vm.BackUpWithoutThemCommand.CanExecute(null));
        b.Running = new();                          // omair closes; check B sees that
        var second = vm.RecheckAsync();
        gates[1].SetResult();
        await second;
        Assert.False(vm.IsChecking);
        Assert.Empty(vm.Blockers);
        b.Running = new() { new BackupProfileChoice("omair", "omair") };
        gates[0].SetResult();                       // A finishes last, with omair open again
        await first;
        Assert.Empty(vm.Blockers);                  // A's late result is dropped
        Assert.Empty(vm.RunningProfiles);
        Assert.True(vm.NextCommand.CanExecute(null));
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    [Fact]
    public async Task Closing_during_the_write_stops_it_then_closes()
    {
        var b = new FakeBackup { WriteGate = new TaskCompletionSource<JobResult>() };
        var vm = await AtProtect(b);
        vm.Protect.Password = vm.Protect.Confirm = "pw-1234";
        await vm.NextAsync();
        var closed = 0;
        vm.CloseRequested += (_, _) => closed++;
        var write = vm.NextAsync();
        Assert.Equal(4, vm.Step);
        Assert.False(vm.RequestClose());
        Assert.Equal(1, b.Cancels);
        await write;
        Assert.Equal(1, closed);
        Assert.Equal("", vm.Protect.Password);
    }

    [Fact]
    public async Task Folder_notes_read_the_drive_in_the_background()
    {
        var drives = new SlowDrives();
        var b = new FakeBackup { DrivesOverride = drives };
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await vm.NextAsync();
        vm.Folder = @"X:\Other";
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), "the drive was read while typing");
        drives.Gate.Set();
        await vm.FolderNotesTask;
        Assert.Contains("X:", vm.FolderFreeText);
    }

    [Fact]
    public async Task Sizes_are_planned_one_at_a_time_for_the_latest_choice_and_labels_show_meanwhile()
    {
        var b = new FakeBackup();
        var gates = new List<TaskCompletionSource>();
        b.PlanGate = _ =>
        {
            var t = new TaskCompletionSource();
            gates.Add(t);
            return t.Task;
        };
        var vm = new BackupWizardViewModel(b);
        Assert.NotEqual("", vm.FileHistoryText);
        Assert.NotEqual("", vm.CoworkText);
        vm.Profiles[0].IsChecked = false;
        vm.Profiles[0].IsChecked = true;
        vm.Profiles[1].IsChecked = false;
        Assert.Single(gates);
        gates[0].SetResult();
        await Until(() => gates.Count == 2);
        Assert.Equal(new[] { "main" }, b.Planned[^1].ProfileIds);
        gates[1].SetResult();
        await vm.Ready;
        Assert.Equal(1, b.MaxActivePlans);
        Assert.Equal(2, b.Planned.Count);
    }

    [Fact]
    public async Task Customize_rule_names_are_translated()
    {
        L.Init("ar", name => name == "ar.lang" ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ArabicRules)) : null);
        var b = new FakeBackup();
        b.Excluded.Add(new Exclusion(ExclusionRules.NotAllowed, 3, 1L << 20));
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        Assert.Contains(vm.CustomizeRows, r => r.Name.Contains("ليس في القائمة المسموح بها", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.CustomizeRows, r => r.Name.Contains(ExclusionRules.NotAllowed, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Quick_backup_tells_cancel_from_made_shows_progress_and_logs_the_warnings()
    {
        var b = new FakeBackup();
        var dialogs = new FakeDialogs { Accept = false };
        var main = new MainViewModel { Dialogs = dialogs };
        var vm = new BackupViewModel(main, () => b);

        var cancelled = await vm.QuickBackUpAsync(new[] { "omair" }, null, "omair");
        Assert.False(cancelled.Made);
        Assert.Null(cancelled.Error);
        Assert.Empty(b.Written);

        dialogs.Accept = true;
        b.WriteGate = new TaskCompletionSource<JobResult>();
        var run = vm.QuickBackUpAsync(new[] { "omair" }, null, "omair");
        Assert.True(main.IsJobRunning);
        main.Job.CancelCommand.Execute(null);
        var stopped = await run;
        Assert.False(stopped.Made);
        Assert.NotNull(stopped.Error);
        Assert.False(main.IsJobRunning);

        b.WriteGate = null;
        b.WriteResult = new JobResult(JobOutcome.Done, null, new BackupResult(@"X:\Claude Backups\omair.cpm", 10, Array.Empty<string>(),
            new[] { L.F("Claude ({0}) was opened during the backup, so its app data was left out. The Claude Code sessions are in the backup. Back up again with Claude closed to include the rest.", "omair") }, DesktopDropped: true));
        var made = await vm.QuickBackUpAsync(new[] { "omair" }, null, "omair");
        Assert.True(made.Made);
        Assert.Contains(main.Log, l => l.Contains("was opened during the backup", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Backup_first_fails_when_the_backup_is_incomplete_or_the_profile_is_open()
    {
        var b = new FakeBackup
        {
            WriteResult = new JobResult(JobOutcome.Done, null, new BackupResult(@"X:\Claude Backups\omair.cpm", 10, new[] { "a.json: in use" }, Array.Empty<string>())),
        };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        var incomplete = await vm.BackUpAsync(new[] { "omair" }, null, null, "omair", complete: true);
        Assert.False(incomplete.Made);
        Assert.NotNull(incomplete.Error);

        b.Running = new() { new BackupProfileChoice("omair", "omair") };
        b.Written.Clear();
        var open = await vm.BackUpAsync(new[] { "omair" }, null, null, "omair", complete: true);
        Assert.NotNull(open.Error);
        Assert.Contains("omair", open.Error);
        Assert.Empty(b.Written);
    }

    [Fact]
    public async Task Session_back_up_says_nothing_when_cancelled_and_needs_claude_closed_for_app_data_sessions()
    {
        var main = MainViewModel.CreateDemo();
        var dialogs = new FakeDialogs { Accept = false };
        main.Dialogs = dialogs;
        var work = main.Sessions.Visible.Single(r => r.Info.Id == "local_5");   // Work – Acme is closed
        main.Sessions.Selected = work;
        await main.Sessions.BackUpAsync(work);
        Assert.Null(main.Sessions.Details!.Notice);

        dialogs.Accept = true;
        await main.Sessions.BackUpAsync(work);
        Assert.Contains("Work – Acme", main.Sessions.Details!.Notice);   // the file the demo made

        var mainSession = main.Sessions.Visible.Single(r => r.Info.Id == "local_1");   // Main is open
        main.Sessions.Selected = mainSession;
        await main.Sessions.BackUpAsync(mainSession);
        Assert.Contains(L.F("Close Claude ({0}) first", "Main"), main.Sessions.Details!.Notice);
    }

    [Fact]
    public async Task Check_asks_for_the_password_with_its_hint()
    {
        var locked = new BackupEntry(@"X:\Claude Backups\omair.cpm", null, Now, 10, true, BackupCatalog.Locked, false);
        var b = new FakeBackup { Entries = new() { locked } };
        b.Hints[locked.Path] = "the usual";
        var dialogs = new FakeDialogs();
        var vm = new BackupViewModel(new MainViewModel { Dialogs = dialogs }, () => b);
        await vm.LoadAsync();
        await vm.CheckAsync(vm.Entries[0]);
        var ask = Assert.Single(dialogs.Prompts);
        Assert.Contains("the usual", ask.Message);
        Assert.Equal(L.T("Checked"), vm.Entries[0].StatusText);
    }

    [Fact]
    public async Task Safe_mode_turns_off_undo_and_says_why_the_wizard_does_not_open()
    {
        var f = new FinishedRestore(@"C:\j\r1.json", "omair", RestoreTarget.Replace, Now.AddHours(-2), Array.Empty<string>());
        var auto = new BackupEntry(@"C:\cpm\automatic-backups\20261123-100000-omair", "omair", Now.AddHours(-2), 2048, false, BackupCatalog.AutomaticStatus, true);
        var b = new FakeBackup { Restores = new() { f }, Entries = new() { auto } };
        b.RestoreByFolder[auto.Path] = f;
        var dialogs = new FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        main.SetWriteState(new Cpm.Core.Claude.LayoutResult(default, null, true, null), false);
        var vm = new BackupViewModel(main, () => b);
        await vm.LoadAsync();
        Assert.False(vm.Undoable[0].UndoCommand.CanExecute(null));
        Assert.False(vm.Entries[0].UndoCommand.CanExecute(null));
        await main.OpenBackupWizardAsync();
        Assert.Empty(dialogs.Wizards);
        Assert.Contains(main.Log, l => l.Contains(L.T("Backups and restores are turned off"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Delete_waits_while_another_task_runs()
    {
        using var h = FakeHome.ThisPc();
        var platform = new FakePlatform();
        var s = Services(h, platform, Path.Combine(h.Roots.Home, "Backups"));
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        using var gate = new ManualResetEventSlim(false);
        var job = s.Jobs.Run("test", (_, _) =>
        {
            gate.Wait(10000);
            return new JobResult(JobOutcome.Done, null);
        }, new ArchiveTestBase.Sink());
        main.Profiles.Actions.Delete(main.Profiles.Cards.Single(c => c.Id == "omair"));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(dialogs.Deletes);
        Assert.Contains(main.Log, l => l.Contains(JobRunner.BusyMessage, StringComparison.Ordinal));
        gate.Set();
        await job;
    }

    // ------------------------------------------------------------------ review round 2

    [AvaloniaFact]
    public async Task Closing_the_wizard_window_during_the_write_or_a_check_stops_it_then_closes()
    {
        var b = new FakeBackup { WriteGate = new TaskCompletionSource<JobResult>() };
        var vm = await AtProtect(b);
        vm.Protect.Password = vm.Protect.Confirm = "pw-1234";
        await vm.NextAsync();
        var w = new BackupWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var write = vm.NextAsync();
        Assert.Equal(4, vm.Step);
        w.Close();
        Assert.True(w.IsVisible);
        Assert.Equal(1, b.Cancels);
        await write;
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);

        var b2 = new FakeBackup();
        var vm2 = await AtProtect(b2);
        vm2.Protect.NoPassword = true;
        await vm2.NextAsync();
        await vm2.NextAsync();
        var w2 = new BackupWizard(vm2);
        w2.Show();
        Dispatcher.UIThread.RunJobs();
        b2.CheckGate = new TaskCompletionSource<JobResult>();
        var check = vm2.CheckAgainAsync();
        w2.Close();
        Assert.True(w2.IsVisible);
        Assert.Equal(1, b2.Cancels);
        await check;
        Dispatcher.UIThread.RunJobs();
        Assert.False(w2.IsVisible);
    }

    private static DeletePartViewModel[] OnePart() => new[] { new DeletePartViewModel(ProfilePart.DesktopData, "Claude data", 1L << 20) };

    [Fact]
    public async Task Backup_first_can_be_stopped_from_the_dialog()
    {
        var gate = new TaskCompletionSource<string?>();
        var stops = 0;
        var deleted = 0;
        var vm = new DeleteProfileViewModel("omair", OnePart(), Array.Empty<string>(), _ =>
        {
            deleted++;
            return Task.FromResult<string?>(null);
        }, backUpFirst: _ => gate.Task, passwordByDefault: false, stopBackUp: () =>
        {
            stops++;
            gate.TrySetResult(L.T("The backup was stopped. Nothing was kept."));
        });
        var run = vm.DeleteAsync();
        Assert.True(vm.CanStop);
        vm.StopCommand.Execute(null);
        await run;
        Assert.Equal(1, stops);
        Assert.Equal(0, deleted);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanStop);
        Assert.Equal(L.T("The backup was stopped. Nothing was kept."), vm.Error);
    }

    [Fact]
    public async Task Delete_needs_a_ticked_part_when_the_backup_first_ends()
    {
        var gate = new TaskCompletionSource<string?>();
        var deleted = 0;
        var parts = OnePart();
        var vm = new DeleteProfileViewModel("omair", parts, Array.Empty<string>(), _ =>
        {
            deleted++;
            return Task.FromResult<string?>(null);
        }, backUpFirst: _ => gate.Task, passwordByDefault: false);
        var run = vm.DeleteAsync();
        Assert.False(vm.NotBusy);
        parts[0].IsChecked = false;
        gate.SetResult(null);
        await run;
        Assert.Equal(0, deleted);
        Assert.False(vm.IsDone);
        Assert.Equal(L.T("Tick at least one part to delete."), vm.Error);
    }

    [Fact]
    public async Task A_damaged_check_shows_damaged_and_a_good_one_checked()
    {
        var plain = new BackupEntry(@"X:\Claude Backups\omair.cpm", "omair", Now, 10, false, BackupCatalog.Ok, false);
        var b = new FakeBackup { Entries = new() { plain }, CheckResult = new JobResult(JobOutcome.Done, null, new VerifyResult(false, new[] { "manifest.json" })) };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        await vm.CheckAsync(vm.Entries[0]);
        Assert.Equal(L.T("Damaged"), vm.Entries[0].StatusText);
        b.CheckResult = null;
        await vm.CheckAsync(vm.Entries[0]);
        Assert.Equal(L.T("Checked"), vm.Entries[0].StatusText);
    }

    [Fact]
    public async Task The_skip_note_is_not_said_twice_and_fits_one_profile()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair") } };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        await vm.BackUpWithoutThemAsync();
        Assert.Contains(vm.Warnings, w => w.Contains("omair", StringComparison.Ordinal));   // the planner says it
        Assert.False(vm.ShowSkipNote);
        Assert.DoesNotContain("Their", vm.SkipNote);
    }

    [Fact]
    public void Password_prompt_opens_without_an_error_and_names_its_box()
    {
        var p = PromptViewModel.AskPassword(L.T("Check backup"), L.F("Enter the password of {0}.", "a.cpm"));
        Assert.Null(p.Error);
        Assert.False(p.OkCommand.CanExecute(null));
        Assert.Equal(L.T("Password"), p.InputName);
        p.Text = "pw";
        Assert.True(p.OkCommand.CanExecute(null));
        Assert.Equal(L.T("Rename profile"), PromptViewModel.AskText(L.T("Rename profile"), "", "Work", null).InputName);
    }

    [Fact]
    public async Task Automatic_backups_show_the_profile_name()
    {
        var auto = new BackupEntry(@"C:\cpm\automatic-backups\20261123-100000-work-acme", "work-acme", Now, 2048, false, BackupCatalog.AutomaticStatus, true);
        var vm = new BackupViewModel(MainViewModel.CreateDemo(), () => new FakeBackup { Entries = new() { auto } });
        await vm.LoadAsync();
        Assert.Equal(L.F("Automatic backup of {0}", "Work – Acme"), vm.Entries[0].Name);
        Assert.StartsWith("Work – Acme", vm.Entries[0].ProfileText);
    }

    [Fact]
    public void Task_bar_progress_is_indeterminate_without_a_count()
    {
        var j = new JobPanelViewModel(() => { }, post: a => a());
        j.Start(0);
        Assert.False(j.HasCount);
        j.Apply(new JobProgress("Backing up", 1, 10, null));
        Assert.True(j.HasCount);
    }

    [Fact]
    public async Task Open_is_off_until_the_backup_folder_exists()
    {
        var b = new FakeBackup { Folder = @"X:\Not yet" };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        await vm.FolderTask;
        Assert.False(vm.OpenFolderCommand.CanExecute(null));
        b.Folder = @"X:\There";
        b.ExistingFolders.Add(@"X:\There");
        await vm.LoadAsync();
        await vm.FolderTask;
        Assert.True(vm.OpenFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_failed_check_clears_the_old_rows_and_a_later_check_clears_its_error()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair") } };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.Single(vm.RunningProfiles);
        b.PlanGate = _ => throw new IOException("The file changed while it was read.");
        await vm.RecheckAsync();
        Assert.Empty(vm.RunningProfiles);
        Assert.Empty(vm.Blockers);
        Assert.Equal("", vm.EstimateText);
        Assert.NotNull(vm.Error);
        Assert.False(vm.NextCommand.CanExecute(null));
        b.PlanGate = null;
        b.Running = new();
        await vm.RecheckAsync();
        Assert.Null(vm.Error);
        Assert.True(vm.NextCommand.CanExecute(null));

        // Step 1: a failed sizes plan does not keep showing the old sizes.
        var b2 = new FakeBackup();
        var vm2 = new BackupWizardViewModel(b2);
        await vm2.Ready;
        Assert.NotEmpty(vm2.CustomizeRows);
        b2.PlanGate = _ => throw new IOException("gone");
        vm2.Profiles[1].IsChecked = false;
        await vm2.Ready;
        Assert.Empty(vm2.CustomizeRows);
        Assert.Equal(L.T("Cowork files"), vm2.CoworkText);
    }

    [Fact]
    public async Task Sizes_stop_after_step_one_and_the_check_waits_for_them()
    {
        var b = new FakeBackup();
        var gates = new List<TaskCompletionSource>();
        b.PlanGate = _ =>
        {
            var t = new TaskCompletionSource();
            gates.Add(t);
            return t.Task;
        };
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        vm.Profiles[0].IsChecked = true;   // a second sizes round is asked for while the first runs
        await vm.NextAsync();
        await vm.NextAsync();
        vm.Protect.NoPassword = true;
        var check = vm.NextAsync();
        Assert.Single(gates);              // the check waits for the sizes plan
        gates[0].SetResult();
        await Until(() => gates.Count == 2);
        Assert.False(b.Planned[^1].IncludeFileHistory);   // the check's plan, not another sizes round
        gates[1].SetResult();
        await check;
        Assert.Equal(2, b.Planned.Count);
        Assert.Equal(1, b.MaxActivePlans);
    }

    [Fact]
    public async Task Low_memory_asks_before_a_task_and_is_said_in_the_check_step()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        s.Memory = () => (300, 100);
        var dialogs = new FakeDialogs { Accept = false };
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        var ran = 0;
        var declined = await main.RunJobAsync("test", _ =>
        {
            ran++;
            return Task.FromResult(new JobResult(JobOutcome.Done, null));
        }, () => { });
        Assert.Equal(JobOutcome.Cancelled, declined.Outcome);
        Assert.Equal(0, ran);
        Assert.Contains(dialogs.Prompts, p => p.Message.Contains("300", StringComparison.Ordinal));
        dialogs.Accept = true;
        Assert.Equal(JobOutcome.Done, (await main.RunJobAsync("test", _ => Task.FromResult(new JobResult(JobOutcome.Done, null)), () => { })).Outcome);

        var b = new FakeBackup { LowMemory = 300 };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.Contains(vm.Warnings, w => w.Contains("300", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Session_backup_fails_when_its_app_data_was_dropped_meanwhile()
    {
        var b = new FakeBackup
        {
            WriteResult = new JobResult(JobOutcome.Done, null, new BackupResult(@"X:\Claude Backups\omair.cpm", 10, Array.Empty<string>(), Array.Empty<string>(), DesktopDropped: true)),
        };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        var r = await vm.BackUpAsync(new[] { "omair" }, new[] { "local_r1" }, null, "the session", needsAppData: true);
        Assert.False(r.Made);
        Assert.NotNull(r.Error);
    }

    [Fact]
    public async Task Delete_stops_when_the_app_went_to_safe_mode_meanwhile()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        dialogs.OnDelete = async vm =>
        {
            vm.BackUpFirst = false;
            main.SetWriteState(new Cpm.Core.Claude.LayoutResult(default, null, true, null), false);
            await vm.DeleteAsync();
        };
        main.Profiles.Actions.Delete(main.Profiles.Cards.Single(c => c.Id == "omair"));
        await Until(() => dialogs.Deletes.Count == 1 && !dialogs.Deletes[0].IsBusy && dialogs.Deletes[0].Error != null);
        Assert.Equal(MainViewModel.WritesOffText, dialogs.Deletes[0].Error);
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
    }

    [Fact]
    public async Task Half_written_backups_in_recent_backup_folders_are_removed_at_start()
    {
        using var h = FakeHome.ThisPc();
        OmairWithASession(h);
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        var other = Path.Combine(h.Roots.Home, "Elsewhere");
        var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var r = await new BackupBackend(s, d, null).WriteAsync(new BackupOptions(new[] { "omair" }, BackupPreset.SessionsAndSettings, null, other,
            null, null, false, false, null), new ArchiveTestBase.Sink());
        Assert.Equal(JobOutcome.Done, r.Outcome);
        var partial = Path.Combine(other, ".omair 2026-11-23 1100.abc123.cpm.partial");
        File.WriteAllText(partial, "left by a crash");
        var main = new MainViewModel(s);
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        Assert.False(File.Exists(partial));
    }

    // ------------------------------------------------------------------ review round 3

    [Fact]
    public async Task Stop_in_the_delete_dialog_always_stops_the_delete()
    {
        var gate = new TaskCompletionSource<string?>();
        var deleted = 0;
        var vm = new DeleteProfileViewModel("omair", OnePart(), Array.Empty<string>(), _ =>
        {
            deleted++;
            return Task.FromResult<string?>(null);
        }, backUpFirst: _ => gate.Task, passwordByDefault: false, stopBackUp: () => { /* pressed before the job started: lost */ });
        var run = vm.DeleteAsync();
        vm.StopCommand.Execute(null);
        gate.SetResult(null);   // the backup went on and was made
        await run;
        Assert.Equal(0, deleted);
        Assert.False(vm.IsDone);
        Assert.Equal(L.T("Stopped. Nothing was deleted."), vm.Error);
    }

    [Fact]
    public async Task A_cancel_while_waiting_for_the_clean_up_stops_the_task()
    {
        var main = new MainViewModel();
        var cleanUp = new TaskCompletionSource();
        main.Profiles.HoldTasksForTest(cleanUp.Task);
        var ran = 0;
        var job = main.RunJobAsync("test", _ =>
        {
            ran++;
            return Task.FromResult(new JobResult(JobOutcome.Done, null));
        }, () => { });
        Assert.True(main.IsJobRunning);
        main.Job.CancelCommand.Execute(null);
        cleanUp.SetResult();
        var r = await job;
        Assert.Equal(JobOutcome.Cancelled, r.Outcome);
        Assert.Equal(0, ran);
        Assert.False(main.IsJobRunning);
    }

    [Fact]
    public async Task Open_and_the_hint_never_read_the_drive_on_the_calling_thread()
    {
        var locked = new BackupEntry(@"X:\Claude Backups\omair.cpm", null, Now, 10, true, BackupCatalog.Locked, false);
        var b = new FakeBackup { Entries = new() { locked }, SlowDisk = new ManualResetEventSlim(false) };
        b.ExistingFolders.Add(b.Folder);
        var vm = new BackupViewModel(new MainViewModel { Dialogs = new FakeDialogs() }, () => b);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await vm.LoadAsync();
        vm.OpenFolderCommand.CanExecute(null);
        var check = vm.CheckAsync(vm.Entries[0]);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), "the drive was read on the calling thread");
        b.SlowDisk.Set();
        await check;
        await vm.FolderTask;
        Assert.True(vm.OpenFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task After_a_check_the_chip_and_restore_agree()
    {
        var unreadable = new BackupEntry(@"X:\Claude Backups\a.cpm", "omair", Now, 10, false, BackupCatalog.Unreadable, false);
        var ok = new BackupEntry(@"X:\Claude Backups\b.cpm", "omair", Now.AddMinutes(-1), 10, false, BackupCatalog.Ok, false);
        var b = new FakeBackup { Entries = new() { unreadable, ok } };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        var a = vm.Entries.Single(e => e.Entry == unreadable);
        Assert.False(a.RestoreCommand.CanExecute(null));
        await vm.CheckAsync(a);
        Assert.Equal(L.T("Checked"), a.StatusText);
        Assert.True(a.RestoreCommand.CanExecute(null));

        var bad = vm.Entries.Single(e => e.Entry == ok);
        b.CheckResult = new JobResult(JobOutcome.Done, null, new VerifyResult(false, new[] { "x" }));
        await vm.CheckAsync(bad);
        Assert.False(bad.RestoreCommand.CanExecute(null));

        b.CheckResult = new JobResult(JobOutcome.Failed, "The network went away.", BackupCatalog.Unreadable);
        await vm.CheckAsync(a);
        Assert.Equal(L.T("Cannot be read now"), a.StatusText);
        Assert.False(a.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_list_is_not_called_empty_while_it_loads()
    {
        var b = new FakeBackup { ListGate = new TaskCompletionSource<IReadOnlyList<BackupEntry>>() };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        // The main view model also raises changes from a background thread: a thread-safe list, read as a copy.
        var changed = new System.Collections.Concurrent.ConcurrentQueue<string>();
        vm.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName ?? "");
        var load = vm.LoadAsync();
        Assert.True(vm.IsLoading);
        Assert.False(vm.IsEmpty);
        Assert.Contains(nameof(BackupViewModel.IsEmpty), changed.ToArray());
        b.ListGate.SetResult(Array.Empty<BackupEntry>());
        await load;
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task The_free_space_line_says_unknown_and_zero_too()
    {
        var b = new FakeBackup();
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        b.FakeDrives.Fact = new DriveFact(@"\\nas\Backups\", -1, DriveType.Network, "");
        await vm.LoadAsync();
        await vm.FolderTask;
        Assert.Contains(L.T("unknown"), vm.FreeText);
        b.FakeDrives.Fact = new DriveFact(@"X:\", 0, DriveType.Fixed, "NTFS");
        await vm.LoadAsync();
        await vm.FolderTask;
        Assert.Contains("0", vm.FreeText);
    }

    [AvaloniaFact]
    public async Task Focus_moves_to_the_next_useful_control()
    {
        var b = new FakeBackup();
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        var w = new BackupWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        await vm.NextAsync();
        await vm.NextAsync();   // the Protect step
        Dispatcher.UIThread.RunJobs();
        var box = w.GetLogicalDescendants().OfType<TextBox>().First(t => t.Name == "PasswordBox");
        Assert.True(box.IsFocused);
        w.Close();

        var gate = new TaskCompletionSource<string?>();
        var del = new DeleteProfileViewModel("omair", OnePart(), Array.Empty<string>(), _ => Task.FromResult<string?>(null),
            backUpFirst: _ => gate.Task, passwordByDefault: false, stopBackUp: () => gate.TrySetResult("stopped"));
        var d = new DeleteProfileDialog(del);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        var run = del.DeleteAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(d.GetLogicalDescendants().OfType<Button>().Single(x => x.Name == "StopButton").IsFocused);
        gate.SetResult(null);
        await run;
        d.Close();
    }

    [Fact]
    public async Task A_declined_memory_question_does_not_say_undone()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        s.Memory = () => (300, 100);
        var f = new FinishedRestore(@"C:\j\r1.json", "omair", RestoreTarget.Replace, Now.AddHours(-2), Array.Empty<string>());
        var b = new FakeBackup { Restores = new() { f } };
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        var vm = new BackupViewModel(main, () => b);
        dialogs.OnPrompt = p => !p.Message.Contains("300", StringComparison.Ordinal);   // yes to the undo, no to the memory question
        await vm.UndoAsync(f);
        Assert.Empty(b.Undone);
        Assert.DoesNotContain(main.Log, l => l.Contains(L.F("Undid the restore into {0}.", "omair"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_session_back_up_follows_can_write_and_says_why()
    {
        var main = MainViewModel.CreateDemo();
        main.Dialogs = new FakeDialogs();
        var row = main.Sessions.Visible.Single(r => r.Info.Id == "local_5");
        main.Sessions.Selected = row;
        Assert.True(main.Sessions.Details!.BackUpCommand.CanExecute(null));
        main.SetWriteState(new Cpm.Core.Claude.LayoutResult(default, null, true, null), false);
        Assert.False(main.Sessions.Details!.BackUpCommand.CanExecute(null));
        await main.Backup.QuickBackUpAsync(new[] { "work-acme" }, new[] { "local_5" }, "x");
        Assert.Contains(main.Log, l => l.Contains(MainViewModel.WritesOffText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_check_step_can_always_check_again_and_a_later_check_clears_a_write_error()
    {
        var b = new FakeBackup();
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.True(vm.RecheckCommand.CanExecute(null));
        b.WriteResult = new JobResult(JobOutcome.Failed, L.F("Close Claude ({0}) to back up its app data, or choose to back up only the Claude Code sessions.", "omair"));
        await vm.NextAsync();
        Assert.Equal(3, vm.Step);
        Assert.NotNull(vm.Error);
        var before = b.Planned.Count;
        await vm.RecheckCommand.ExecuteAsync(null);
        Assert.Equal(before + 1, b.Planned.Count);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task Going_back_to_step_one_shows_sizes_for_the_latest_choice()
    {
        var b = new FakeBackup();
        var gates = new List<TaskCompletionSource>();
        b.PlanGate = _ =>
        {
            var t = new TaskCompletionSource();
            gates.Add(t);
            return t.Task;
        };
        var vm = new BackupWizardViewModel(b);
        vm.Profiles[1].IsChecked = false;   // asked again while the first plan runs
        await vm.NextAsync();
        gates[0].SetResult();
        await Until(() => gates.Count == 1 && b.Planned.Count == 1);
        vm.BackCommand.Execute(null);
        await Until(() => gates.Count == 2);
        Assert.Equal(new[] { "main" }, b.Planned[^1].ProfileIds);
        gates[1].SetResult();
        await vm.Ready;
    }

    [Fact]
    public async Task The_wizard_does_not_open_while_a_task_runs()
    {
        var dialogs = new FakeDialogs();
        var main = new MainViewModel { Dialogs = dialogs };
        var gate = new TaskCompletionSource<JobResult>();
        var job = main.RunJobAsync("test", _ => gate.Task, () => { });
        Assert.False(main.Backup.BackUpNowCommand.CanExecute(null));
        await main.OpenBackupWizardAsync();
        Assert.Empty(dialogs.Wizards);
        Assert.Contains(main.Log, l => l.Contains(JobRunner.BusyMessage, StringComparison.Ordinal));
        gate.SetResult(new JobResult(JobOutcome.Done, null));
        await job;
        Assert.True(main.Backup.BackUpNowCommand.CanExecute(null));
    }

    [Fact]
    public async Task Low_memory_in_the_wizard_is_answered_by_pressing_again()
    {
        var b = new FakeBackup { LowMemory = 300 };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        Assert.DoesNotContain(vm.Warnings, w => w.EndsWith("?", StringComparison.Ordinal));   // a note, not a question without buttons
        await vm.NextAsync();
        Assert.Equal(3, vm.Step);
        Assert.Empty(b.Written);
        Assert.Contains("300", vm.Error);
        await vm.NextAsync();
        Assert.Equal(5, vm.Step);
        var checks = 0;
        b.CheckGate = null;
        await vm.CheckAgainAsync();
        Assert.Contains("300", vm.CheckText);
        Assert.Equal(0, checks);
        await vm.CheckAgainAsync();
        Assert.Contains(L.T("Checked again"), vm.CheckText);
    }

    [Fact]
    public async Task Unsupported_folder_paths_are_refused_in_step_two()
    {
        var vm = new BackupWizardViewModel(new FakeBackup(), new[] { "omair" });
        await vm.Ready;
        await vm.NextAsync();
        vm.Folder = @"\\?\Volume{1b2c3d4e-0000-0000-0000-000000000000}\Backups";
        await vm.FolderNotesTask;
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Contains(vm.FolderNotes, n => n.Contains(L.T("drive letter"), StringComparison.Ordinal));
        vm.Folder = @"D:\Claude Backups";
        Assert.True(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Session_backup_fails_when_its_record_could_not_be_read()
    {
        var b = new FakeBackup
        {
            WriteResult = new JobResult(JobOutcome.Done, null, new BackupResult(@"X:\Claude Backups\omair.cpm", 10,
                new[] { "claude-code-sessions/a/b/local_r1.json: in use" }, Array.Empty<string>())),
        };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        var r = await vm.BackUpAsync(new[] { "omair" }, new[] { "local_r1" }, null, "the session", needsAppData: true);
        Assert.False(r.Made);
        Assert.NotNull(r.Error);
    }

    // ------------------------------------------------------------------ review round 4

    [Fact]
    public async Task After_a_stop_a_new_delete_in_the_same_dialog_deletes()
    {
        var gate = new TaskCompletionSource<string?>();
        var deleted = 0;
        var vm = new DeleteProfileViewModel("omair", OnePart(), Array.Empty<string>(), _ =>
        {
            deleted++;
            return Task.FromResult<string?>(null);
        }, backUpFirst: _ => gate.Task, passwordByDefault: false, stopBackUp: () => gate.TrySetResult(L.T("The backup was stopped. Nothing was kept.")));
        var first = vm.DeleteAsync();
        vm.StopCommand.Execute(null);
        await first;
        Assert.Equal(0, deleted);
        gate = new TaskCompletionSource<string?>();
        gate.SetResult(null);
        await vm.DeleteAsync();   // the stop was for the first try only
        Assert.Equal(1, deleted);
        Assert.True(vm.IsDone);
    }

    [Fact]
    public async Task Stop_before_the_backup_job_starts_stops_it()
    {
        var b = new FakeBackup { RunningGate = new TaskCompletionSource() };
        var main = new MainViewModel();
        var vm = new BackupViewModel(main, () => b);
        var run = vm.BackUpAsync(new[] { "omair" }, null, null, "omair", complete: true);
        main.StopTask();          // still asking which profiles are open
        b.RunningGate.SetResult();
        var r = await run;
        Assert.False(r.Made);
        Assert.Empty(b.Written);
        // A later task is not stopped by it.
        Assert.True((await vm.BackUpAsync(new[] { "omair" }, null, null, "omair")).Made);
    }

    [Fact]
    public async Task The_wizard_waits_for_the_clean_up_instead_of_refusing()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        using var gate = new ManualResetEventSlim(false);
        var cleanUp = s.Jobs.Run("purge", (_, _) =>   // the start-up clean-up is a job of its own
        {
            gate.Wait(10000);
            return new JobResult(JobOutcome.Done, null);
        }, new ArchiveTestBase.Sink());
        main.Profiles.HoldTasksForTest(cleanUp);
        var open = main.OpenBackupWizardAsync();
        Assert.Empty(dialogs.Wizards);
        gate.Set();
        await open;
        Assert.Single(dialogs.Wizards);
        Assert.DoesNotContain(main.Log, l => l.Contains(JobRunner.BusyMessage, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Back_up_now_follows_a_backup_being_prepared_and_its_end()
    {
        var b = new FakeBackup { RunningGate = new TaskCompletionSource() };
        var main = new MainViewModel();
        var vm = new BackupViewModel(main, () => b);
        var toldEnabled = false;
        var toldDisabled = false;
        vm.BackUpNowCommand.CanExecuteChanged += (_, _) =>
        {
            if (vm.BackUpNowCommand.CanExecute(null)) toldEnabled = true;
            else toldDisabled = true;
        };
        var run = vm.BackUpAsync(new[] { "omair" }, null, null, "omair");
        Assert.True(toldDisabled);   // the button is told when a backup starts being prepared
        b.RunningGate.SetResult();
        await run;
        Assert.True(toldEnabled);    // and again when it is over
    }

    [Fact]
    public async Task Delete_is_refused_while_a_backup_is_being_prepared()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        var dialogs = new FakeDialogs();
        var main = new MainViewModel(s) { Dialogs = dialogs };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        var b = new FakeBackup { RunningGate = new TaskCompletionSource() };
        var backup = new BackupViewModel(main, () => b);
        dialogs.OnDelete = async vm =>
        {
            vm.BackUpFirst = false;
            var preparing = backup.BackUpAsync(new[] { "omair" }, null, null, "omair");   // started behind the dialog
            await vm.DeleteAsync();
            b.RunningGate.SetResult();
            await preparing;
        };
        main.Profiles.Actions.Delete(main.Profiles.Cards.Single(c => c.Id == "omair"));
        await Until(() => dialogs.Deletes.Count == 1 && !dialogs.Deletes[0].IsBusy && dialogs.Deletes[0].Error != null);
        Assert.Equal(JobRunner.BusyMessage, dialogs.Deletes[0].Error);
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
    }

    [AvaloniaFact]
    public async Task Focus_returns_to_a_useful_control_after_a_stopped_backup_and_after_a_delete()
    {
        var b = new FakeBackup { WriteGate = new TaskCompletionSource<JobResult>() };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        var w = new BackupWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        await vm.NextAsync();          // Check
        Dispatcher.UIThread.RunJobs();
        var next = w.GetLogicalDescendants().OfType<Button>().Single(x => x.Name == "NextButton");
        Assert.True(next.IsFocused);
        var write = vm.NextAsync();
        Dispatcher.UIThread.RunJobs();
        vm.Job.CancelCommand.Execute(null);
        await write;                   // back on Check, with the reason
        Dispatcher.UIThread.RunJobs();
        Assert.True(next.IsFocused);
        w.Close();

        var del = new DeleteProfileViewModel("omair", OnePart(), Array.Empty<string>(), _ => Task.FromResult<string?>(null));
        var d = new DeleteProfileDialog(del);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        await del.DeleteAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(d.GetLogicalDescendants().OfType<Button>().Single(x => x.Name == "CancelButton").IsFocused);
        d.Close();
    }

    [Fact]
    public void Device_paths_written_with_forward_slashes_are_refused_too()
    {
        Assert.False(BackupWizardViewModel.IsSupportedFolder("//?/Volume{1b2c3d4e-0000-0000-0000-000000000000}/Backups"));
        Assert.False(BackupWizardViewModel.IsSupportedFolder(@"\\?/Volume{1b2c3d4e-0000-0000-0000-000000000000}/Backups"));
        Assert.True(BackupWizardViewModel.IsSupportedFolder("//?/D:/Backups"));
        Assert.True(BackupWizardViewModel.IsSupportedFolder(@"\\nas\Backups"));
    }

    [Fact]
    public void The_backups_list_is_not_called_empty_before_its_first_load()
    {
        var vm = new BackupViewModel(new MainViewModel(), () => null);
        Assert.False(vm.IsEmpty);
    }

    [Fact]
    public async Task A_drive_that_is_not_connected_is_said_so_in_the_wizard()
    {
        var b = new FakeBackup();
        b.FakeDrives.Fact = new DriveFact(@"E:\", 0, DriveType.Removable, "");
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        await vm.Ready;
        await vm.NextAsync();
        vm.Folder = @"E:\Claude Backups";
        await vm.FolderNotesTask;
        Assert.Contains(L.T("unknown"), vm.FolderFreeText);
        Assert.DoesNotContain(vm.FolderNotes, n => n == L.T("This drive has little free space left."));
        Assert.Contains(vm.FolderNotes, n => n.Contains("connected", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Show_in_folder_never_reads_the_drive_on_the_calling_thread()
    {
        var plain = new BackupEntry(@"X:\Claude Backups\a.cpm", "omair", Now, 10, false, BackupCatalog.Ok, false);
        var b = new FakeBackup { Entries = new() { plain }, SlowDisk = new ManualResetEventSlim(true) };
        b.ExistingFolders.Add(b.Folder);
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        await vm.FolderTask;
        b.SlowDisk.Reset();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        vm.OpenFolderCommand.Execute(null);
        vm.Entries[0].ShowInFolderCommand.Execute(null);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), "the drive was read on the calling thread");
        b.SlowDisk.Set();
        await Until(() => { lock (b.Shown) return b.Shown.Count == 2; });
    }

    [Fact]
    public async Task A_declined_memory_question_says_so_for_a_backup()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        s.Memory = () => (300, 100);
        var main = new MainViewModel(s) { Dialogs = new FakeDialogs { OnPrompt = p => !p.Message.Contains("300", StringComparison.Ordinal) } };
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        var b = new FakeBackup();
        var r = await new BackupViewModel(main, () => b).BackUpAsync(new[] { "omair" }, null, null, "omair");
        Assert.Equal(L.T("The task was not started: little memory is free."), r.Error);
    }

    // ------------------------------------------------------------------ review round 5

    [Fact]
    public async Task A_failing_clean_up_runs_once_and_says_why()
    {
        using var h = FakeHome.ThisPc();
        var s = Services(h, new FakePlatform(), Path.Combine(h.Roots.Home, "Backups"));
        // An expired automatic backup with a file another program holds: the clean-up cannot remove it and fails.
        var old = Path.Combine(s.Paths.AutomaticBackupsDir, Now.AddDays(-30).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-omair");
        h.Write(Path.Combine(old, "codeConfig", "a.json"), "{}");
        using var held = new FileStream(Path.Combine(old, "codeConfig", "a.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var main = new MainViewModel(s);
        await main.Profiles.LoadAsync();
        await main.Profiles.PurgeTask;
        var first = main.Profiles.PurgeTask;
        await main.Profiles.LoadAsync();
        Assert.Same(first, main.Profiles.PurgeTask);   // not started again at every load
        Assert.False(s.Jobs.IsBusy);
        Assert.Single(main.Log, l => l.Contains(L.T("The start-up clean-up could not finish"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_session_backup_with_any_unread_file_is_not_made()
    {
        var b = new FakeBackup
        {
            WriteResult = new JobResult(JobOutcome.Done, null, new BackupResult(@"X:\Claude Backups\omair.cpm", 10,
                new[] { "projects/C--work/c1.jsonl: in use" }, Array.Empty<string>())),
        };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        var r = await vm.BackUpAsync(new[] { "omair" }, new[] { "c1" }, null, "the session");   // a terminal session
        Assert.False(r.Made);
        Assert.NotNull(r.Error);
    }

    [Fact]
    public async Task Closing_the_wizard_stops_its_plans()
    {
        var b = new FakeBackup();
        var gate = new TaskCompletionSource();
        b.PlanGate = _ => gate.Task;
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        var flag = Assert.Single(b.PlanFlags);
        Assert.NotNull(flag);
        Assert.False(flag!.IsSet);
        Assert.True(vm.RequestClose());
        Assert.True(flag.IsSet);
        gate.SetResult();
        await vm.Ready;
    }

    [Fact]
    public async Task A_profile_whose_state_is_unknown_is_not_called_open()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair", StateUnknown: true) } };
        var vm = await AtProtect(b);
        vm.Protect.NoPassword = true;
        await vm.NextAsync();
        var row = Assert.Single(vm.RunningProfiles);
        Assert.Contains(L.T("Could not check"), row.Text);
        Assert.False(row.ShowClose);
    }

    [Fact]
    public async Task Show_in_folder_selects_the_backup_file()
    {
        using var h = FakeHome.ThisPc();
        OmairWithASession(h);
        var platform = new FakePlatform();
        var dest = Path.Combine(h.Roots.Home, "Backups");
        var s = Services(h, platform, dest);
        var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var backend = new BackupBackend(s, d, null);
        var r = await backend.WriteAsync(new BackupOptions(new[] { "omair" }, BackupPreset.SessionsAndSettings, null, dest, null, null, false, false, null),
            new ArchiveTestBase.Sink());
        var path = ((BackupResult)r.Value!).ArchivePath;
        backend.ShowInFolder(path);
        Assert.Equal(path, platform.OpenedFolders[^1]);
    }

    [Fact]
    public async Task Paths_are_shown_left_to_right_and_check_boxes_are_named_by_the_profile()
    {
        L.Init("ar", AppLanguages.Open);
        var b = new FakeBackup { Folder = @"\\nas\Backups" };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        Assert.Equal(L.Ltr(@"\\nas\Backups"), vm.FolderText);
        var wizard = await AtProtect(new FakeBackup());
        wizard.Protect.NoPassword = true;
        await wizard.NextAsync();
        await wizard.NextAsync();
        Assert.Equal(L.Ltr(wizard.ArchivePath!), wizard.ArchivePathText);
        L.Init("en", AppLanguages.Open);
        var w2 = new BackupWizardViewModel(new FakeBackup());
        Assert.All(w2.Profiles, p => Assert.StartsWith(p.Name, p.CheckName, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ review round 6

    [Fact]
    public async Task No_plan_starts_after_the_wizard_closed()
    {
        var b = new FakeBackup();
        var gates = new List<TaskCompletionSource>();
        b.PlanGate = _ =>
        {
            var t = new TaskCompletionSource();
            gates.Add(t);
            return t.Task;
        };
        var vm = new BackupWizardViewModel(b, new[] { "omair" });
        vm.Profiles[0].IsChecked = true;   // a second sizes round is waiting
        Assert.True(vm.RequestClose());
        gates[0].SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var planned = b.Planned.Count;
        foreach (var g in gates.ToList()) g.TrySetResult();   // never leave a plan waiting
        await vm.Ready;
        Assert.Equal(1, planned);          // nothing new after the close
    }

    [Fact]
    public async Task An_unknown_state_is_not_told_to_close_claude()
    {
        var b = new FakeBackup { Running = new() { new BackupProfileChoice("omair", "omair", StateUnknown: true) } };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        var r = await vm.BackUpAsync(new[] { "omair" }, null, null, "omair", complete: true);
        Assert.Contains(L.T("Could not check"), r.Error);
    }

    [Fact]
    public async Task Paths_with_arabic_letters_are_isolated_too()
    {
        L.Init("ar", AppLanguages.Open);
        var b = new FakeBackup { Folder = @"D:\نسخ" };
        var vm = new BackupViewModel(new MainViewModel(), () => b);
        await vm.LoadAsync();
        Assert.StartsWith(Cpm.Core.Localization.LangFile.LtrStart, vm.FolderText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_task_bar_names_an_undo_and_focus_survives_a_refused_undo()
    {
        var f = new FinishedRestore(@"C:\j\r1.json", "work-acme", RestoreTarget.Replace, Now.AddHours(-2), Array.Empty<string>());
        var b = new FakeBackup { Restores = new() { f }, UndoGate = new TaskCompletionSource<string?>() };
        var main = MainViewModel.CreateDemo();
        var w = new MainWindow(main);
        main.SelectTab(Tab.Backup);
        w.Show();
        main.Dialogs = new FakeDialogs();
        var vm = new BackupViewModel(main, () => b);
        var undo = vm.UndoAsync(f);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(L.T("Undoing"), main.Job.StepText);
        b.UndoGate.SetResult(null);
        await undo;

        // Refused because a task runs: "Back up now" is off then, so focus goes to a control that is on.
        var gate = new TaskCompletionSource<JobResult>();
        var job = main.RunJobAsync("test", _ => gate.Task, () => { });
        await main.Backup.UndoAsync(main.Backup.Undoable[0].Restore);
        Dispatcher.UIThread.RunJobs();
        var focused = TopLevel.GetTopLevel(w)!.FocusManager!.GetFocusedElement() as Control;
        Assert.NotNull(focused);
        Assert.True(focused!.IsEffectivelyEnabled);
        gate.SetResult(new JobResult(JobOutcome.Done, null));
        await job;
        w.Close();
    }
}
