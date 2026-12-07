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

namespace Cpm.Tests.App;

public class RestoreWizardTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    internal static Manifest Sample(int profiles = 1) => new()
    {
        BackupId = "b1",
        CreatedUtc = Now.AddDays(-1),
        App = new ManifestApp("1.0"),
        Source = new ManifestSource("Windows", "10", "OLD-PC", @"C:\Users\Alex", "windows", new ManifestClaudeDesktop("Msix", "1.2", null), new ManifestClaudeCode(null)),
        Profiles = Enumerable.Range(0, profiles).Select(i => new ManifestProfile(i == 0 ? "omair" : "work", i == 0 ? "omair" : "Work", false, "#3366ff", null,
            new ManifestAccount(i == 0 ? "alex@example.com" : "alex@acme.example", null, "acc-" + i, "org-" + i),
            new ManifestRoots(@"C:\Users\Alex\AppData\Roaming\Claude-x" + i, @"C:\Users\Alex\.claude-x" + i, null, null), 30)).ToList(),
        Projects = new() { new ManifestProject("omair", @"C:\Users\Alex\work\shop", "C--Users-Alex-work-shop", 2, 100) },
        Sessions = new() { new ManifestSession("omair", "DesktopCode", "local_1", "c1", @"C:\Users\Alex\work\shop", "Shop", Now.AddDays(-2)) },
    };

    internal sealed class FakeRestore : IRestoreBackend
    {
        public List<BackupEntry> Entries { get; } = new();
        public bool Encrypted { get; set; }
        public Func<string?, OpenResult>? OnOpen { get; set; }
        public Manifest Manifest { get; set; } = Sample();
        public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);
        public RestorePreview Preview { get; set; } = new(Array.Empty<string>(), Array.Empty<(string, bool)>(), 0,
            Array.Empty<RunningSetting>(), Array.Empty<string>(), 0, false);
        public List<RestoreDraft> Applied { get; } = new();
        public List<(string Id, bool Shortcuts)> Finished { get; } = new();
        public List<(string Id, string Name)> Running { get; set; } = new();
        public List<string> Opened { get; } = new();
        public TaskCompletionSource<(SignInOutcome, AccountInfo?)> SignIn { get; } = new();

        public IReadOnlyList<RestoreProfileTarget> Profiles { get; } = new[]
        {
            new RestoreProfileTarget("main", "Main", true), new RestoreProfileTarget("omair", "omair", false),
        };
        public Task<IReadOnlyList<BackupEntry>> ListAsync() => Task.FromResult<IReadOnlyList<BackupEntry>>(Entries);
        public bool IsEncrypted(string path) => Encrypted;
        public string? HintOf(string path) => null;

        public Task<OpenResult> OpenAsync(string path, string? password) =>
            Task.FromResult(OnOpen?.Invoke(password) ?? new OpenResult(Manifest, OpenProblem.None, null));

        public string MapFolder(RestoreDraft d, string cwd) => OnMap?.Invoke(d, cwd) ?? (d.FolderChoices.TryGetValue(cwd, out var c) ? c : cwd);
        public bool FolderExists(string path) => Existing.Contains(path);
        public Func<RestoreDraft, RestorePreview>? OnPreview { get; set; }
        public TaskCompletionSource? PreviewGate { get; set; }
        public Func<RestoreDraft, JobResult>? OnApply { get; set; }
        public Func<RestoreDraft, string, string>? OnMap { get; set; }

        public async Task<RestorePreview> PreviewAsync(RestoreDraft d)
        {
            if (PreviewGate != null) await PreviewGate.Task;
            return OnPreview?.Invoke(d) ?? Preview;
        }

        public Task<JobResult> ApplyAsync(RestoreDraft d, IProgressSink sink)
        {
            Applied.Add(d);
            return Task.FromResult(OnApply?.Invoke(d) ?? new JobResult(JobOutcome.Done, null));
        }

        public void Cancel() { }

        public Task<string?> FinishNewProfileAsync(string id, bool shortcuts)
        {
            Finished.Add((id, shortcuts));
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string id) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(Running.Where(r => r.Id != id).ToList());
        public Task<bool> CloseAsync(string id)
        {
            Running = Running.Where(r => r.Id != id).ToList();
            return Task.FromResult(true);
        }
        public string? Open(string id)
        {
            Opened.Add(id);
            Running.Add((id, id));   // its Claude is open now
            return null;
        }
        public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c) => SignIn.Task;
    }

    public RestoreWizardTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    /// <summary>A wizard on a chosen file, taken through the steps up to the folders.</summary>
    internal static async Task<RestoreWizardViewModel> AtFolders(FakeRestore b)
    {
        var vm = new RestoreWizardViewModel(b, @"X:\Claude Backups\omair.cpm");
        await vm.Ready;
        await vm.NextAsync();                // open (no password) → what's inside
        Assert.Equal(RestoreWizardViewModel.Inside, vm.Step);
        await vm.NextAsync();                // → restore as
        await vm.NextAsync();                // → folders
        Assert.Equal(RestoreWizardViewModel.Folders, vm.Step);
        return vm;
    }

    [Fact]
    public async Task Wrong_password_message()
    {
        var b = new FakeRestore { Encrypted = true, OnOpen = pw => pw == "right" ? new OpenResult(Sample(), OpenProblem.None, null)
            : new OpenResult(null, OpenProblem.WrongPassword, null) };
        var vm = new RestoreWizardViewModel(b, @"X:\Claude Backups\omair.cpm");
        await vm.Ready;
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Password, vm.Step);
        vm.PasswordText = "wrong";
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Password, vm.Step);
        Assert.Equal(L.T("This password doesn't open the backup."), vm.Error);
        vm.PasswordText = "right";
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Inside, vm.Step);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task Damaged_file_message_names_the_file()
    {
        var b = new FakeRestore { OnOpen = _ => new OpenResult(null, OpenProblem.Damaged, "profiles/omair/codeConfig/projects/x.jsonl") };
        var vm = new RestoreWizardViewModel(b, @"X:\Claude Backups\omair.cpm");
        await vm.Ready;
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Pick, vm.Step);
        Assert.Equal(L.F("The backup is damaged at {0}.", "profiles/omair/codeConfig/projects/x.jsonl"), vm.Error);
    }

    [Fact]
    public async Task Not_found_folder_blocks_next_until_chosen()
    {
        var b = new FakeRestore();
        var vm = await AtFolders(b);
        var row = Assert.Single(vm.FolderRows);
        Assert.False(row.Found);
        Assert.Equal(L.T("Not found"), row.StatusText);
        Assert.False(vm.NextCommand.CanExecute(null));
        b.Existing.Add(@"D:\shop");
        vm.PickFolder = _ => Task.FromResult<string?>(@"D:\shop");
        await row.ChooseAsync();
        Assert.True(vm.FolderRows[0].Found);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal(@"D:\shop", vm.Draft().FolderChoices[@"C:\Users\Alex\work\shop"]);
    }

    [Fact]
    public async Task Foreign_backup_shows_settings_step_all_unticked()
    {
        var b = new FakeRestore
        {
            Preview = new RestorePreview(Array.Empty<string>(), Array.Empty<(string, bool)>(), 0,
                new[] { new RunningSetting("hook1", "hook", "npm test") { Tick = "omair/hook1#a1" }, new RunningSetting("mcp1", "MCP server", "node server.js") { Tick = "omair/mcp1#b2" } },
                Array.Empty<string>(), 0, true),
        };
        b.Existing.Add(@"C:\Users\Alex\work\shop");
        var vm = await AtFolders(b);
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Settings, vm.Step);
        Assert.Equal(2, vm.RunningSettings.Count);
        Assert.All(vm.RunningSettings, s => Assert.False(s.IsChecked));
        vm.RunningSettings[1].IsChecked = true;
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);   // no conflicts: that step is left out
        Assert.Equal(new[] { "omair/mcp1#b2" }, vm.Draft().Allowed);   // the tick: the id with its exact value
    }

    [Fact]
    public async Task Conflict_step_only_when_conflicts()
    {
        var b = new FakeRestore();
        b.Existing.Add(@"C:\Users\Alex\work\shop");
        var plain = await AtFolders(b);
        await plain.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Review, plain.Step);

        var c = new FakeRestore
        {
            Preview = new RestorePreview(Array.Empty<string>(), Array.Empty<(string, bool)>(), 0, Array.Empty<RunningSetting>(),
                new[] { @"C:\Users\Alex\.claude-omair\projects\C--work\c1.jsonl" }, 0, false),
        };
        c.Existing.Add(@"C:\Users\Alex\work\shop");
        var vm = await AtFolders(c);
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Conflicts, vm.Step);
        Assert.True(vm.KeepBoth);
        vm.UseBackup = true;
        await vm.NextAsync();
        Assert.Equal(ConflictPolicy.UseBackup, vm.Draft().Conflicts);
    }

    [Fact]
    public async Task Review_offers_keep_longer_when_old_sessions()
    {
        var b = new FakeRestore { Preview = new RestorePreview(Array.Empty<string>(), Array.Empty<(string, bool)>(), 3, Array.Empty<RunningSetting>(), Array.Empty<string>(), 0, false) };
        b.Existing.Add(@"C:\Users\Alex\work\shop");
        var vm = await AtFolders(b);
        await vm.NextAsync();
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);
        Assert.True(vm.ShowRetention);
        Assert.True(vm.KeepLonger);
        Assert.Equal(RetentionFix.KeepLonger, vm.Draft().Retention);

        var none = new FakeRestore();
        none.Existing.Add(@"C:\Users\Alex\work\shop");
        var vm2 = await AtFolders(none);
        await vm2.NextAsync();
        Assert.False(vm2.ShowRetention);
        Assert.Equal(RetentionFix.None, vm2.Draft().Retention);
    }

    [Fact]
    public async Task Done_step_reuses_the_sign_in_step_for_each_restored_profile()
    {
        var b = new FakeRestore { Manifest = Sample(2), Running = new() { ("main", "Main") } };
        b.Existing.Add(@"C:\Users\Alex\work\shop");
        var vm = await AtFolders(b);
        await vm.NextAsync();   // review
        await vm.NextAsync();   // restore
        Assert.Equal(RestoreWizardViewModel.Done, vm.Step);
        Assert.Equal(2, vm.DoneProfiles.Count);
        var first = vm.DoneProfiles[0];
        Assert.IsType<SignInStepViewModel>(first.SignIn);
        Assert.Equal(L.F("Open Claude {0} and sign in as {1} to see your sessions.", "omair restored", "alex@example.com"), first.Text);
        await first.SignIn.LoadRunningOthersAsync();
        Assert.Single(first.SignIn.RunningOthers);
        var wait = first.SignIn.OpenAndWaitAsync();
        Assert.Equal(new[] { "omair-restored" }, b.Opened);
        b.SignIn.SetResult((SignInOutcome.SignedIn, new AccountInfo("other@example.com", null, null, "acc-other", null, AccountSource.CodeConfig)));
        await wait;
        Assert.True(first.SignIn.HasWarning);
        Assert.Equal(L.F("Claude shows these sessions only to {0}.", "alex@example.com"), first.SignIn.SignInStatus);
        Assert.Equal(new[] { ("omair-restored", true), ("work-restored", true) }, b.Finished);
    }

    // ------------------------------------------------------------------ on a fake home, with the real backends

    [Fact]
    public async Task New_profile_restore_makes_icon_and_shortcuts_when_ticked_and_keeps_color()
    {
        using var h = FakeHome.ThisPc();
        var project = Path.Combine(h.Roots.Home, "work", "shop");
        Directory.CreateDirectory(project);
        h.AddDesktopRecord(h.ExtraDesktopData("omair"), "omair-account-0001", "omair-org-0001", "r1", "c1", project, title: "Shop checkout");
        h.AddTranscript(h.ExtraConfig("omair"), project, "c1");
        var platform = new FakePlatform();
        var s = AppServices.Create(h.Roots, platform, () => Now);
        s.Drives = new ArchiveTestBase.FakeDrives();
        s.Memory = () => (8000, 100);
        var dest = Path.Combine(h.Roots.Home, "Backups");
        var d = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        var made = await new BackupBackend(s, d, null).WriteAsync(new BackupOptions(new[] { "omair" }, BackupPreset.Move, null, dest, null, null, false, false, null),
            new ArchiveTestBase.Sink());
        var archive = ((BackupResult)made.Value!).ArchivePath;
        string color;
        using (var r = ArchiveReader.Open(archive, null)) color = r.Manifest.Profiles.Single().Color!;

        var backend = new RestoreBackend(s, d, null);
        var vm = new RestoreWizardViewModel(backend, archive);
        await vm.Ready;
        await vm.NextAsync();
        await vm.NextAsync();
        var row = Assert.Single(vm.Targets);
        Assert.True(row.IsNew);
        Assert.True(row.MakeShortcuts);
        await vm.NextAsync();   // folders: the project is found on this PC
        Assert.True(vm.NextCommand.CanExecute(null), string.Join("; ", vm.FolderRows.Select(f => f.OnThisPc + " " + f.StatusText)));
        await vm.NextAsync();   // preview → review
        Assert.Equal(RestoreWizardViewModel.Review, vm.Step);
        await vm.NextAsync();   // restore
        Assert.True(vm.Step == RestoreWizardViewModel.Done, vm.Error);

        var id = row.NewId;
        Assert.Equal(color, s.Registry.Find(id)?.Color);
        Assert.True(File.Exists(Path.Combine(s.Paths.IconsDir, id + ".ico")));
        Assert.NotEmpty(platform.Shortcuts);

        // Undoing that restore takes its icon and shortcuts away too (Task 18's carry).
        var undoable = RestoreEngine.ListUndoable(s.Paths.JournalDir, Now).Single(f => f.ProfileId == id);
        var d2 = new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover();
        Assert.Null(await new BackupBackend(s, d2, null).UndoAsync(undoable));
        Assert.All(platform.Shortcuts.Keys, link => Assert.False(File.Exists(link), link));
        Assert.False(File.Exists(Path.Combine(s.Paths.IconsDir, id + ".ico")));
    }
}
