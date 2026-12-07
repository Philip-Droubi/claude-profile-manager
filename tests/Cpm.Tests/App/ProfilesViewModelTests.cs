// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

public class ProfilesViewModelTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private readonly FakeHome h;
    private readonly FakePlatform platform = new();

    public ProfilesViewModelTests()
    {
        L.Init("en", AppLanguages.Open);
        h = FakeHome.ThisPc();
    }

    public void Dispose() => h.Dispose();

    private MainViewModel Main(FakeHome? home = null) =>
        new(AppServices.Create((home ?? h).Roots, platform, () => Now));

    private async Task<MainViewModel> Loaded(FakeHome? home = null)
    {
        var main = Main(home);
        await main.Profiles.LoadAsync();
        await main.Profiles.SizesTask;
        return main;
    }

    [Fact]
    public async Task Loading_applies_first_run_keep_longer_once_the_profile_is_closed()
    {
        h.AddDesktopRecord(h.ExtraDesktopData("omair"), "omair-account-0001", "omair-org-0001", "r9", "c9", Path.Combine(h.Roots.Home, "work"), lastActivity: Now.AddDays(-50));
        var settings = new AppSettings(new AppPaths(h.Roots, OsKind.Windows).SettingsFile);
        settings.Write("keepLonger.omair", "1");
        await Loaded();
        Assert.Equal(80, RetentionSettings.Read(h.ExtraConfig("omair")).CleanupPeriodDays);   // oldest session 50 days + 30
        Assert.Equal("done", settings.Read("keepLonger.omair"));
    }

    [Fact]
    public async Task ThisPc_shows_main_omair_philip_cards_in_order()
    {
        var vm = (await Loaded()).Profiles;
        Assert.Equal(new[] { "main", "omair", "philip" }, vm.Cards.Select(c => c.Id));
        Assert.Equal("Main", vm.Cards[0].Name);
        Assert.Equal("M", vm.Cards[0].Initials);
        Assert.False(vm.IsLoading);
        Assert.False(vm.IsEmptyState);
    }

    [Fact]
    public async Task Philip_says_not_signed_in()
    {
        var vm = (await Loaded()).Profiles;
        Assert.Equal(L.T("Not signed in"), vm.Cards[2].AccountLine);
        Assert.NotEqual(L.T("Not signed in"), vm.Cards[1].AccountLine);   // omair is signed in
        Assert.Contains("@", vm.Cards[1].AccountLine);
    }

    [Fact]
    public async Task Leftovers_bar_counts_one()
    {
        var vm = (await Loaded()).Profiles;
        Assert.Equal(1, vm.LeftoverCount);
        Assert.True(vm.HasLeftovers);
        Assert.Contains("1", vm.LeftoverText);
        vm.ReviewLeftoversCommand.Execute(null);
        Assert.Equal(Tab.Cleanup, vm.Owner.SelectedTab);
    }

    [Fact]
    public async Task Main_card_has_main_pill_and_delete_disabled()
    {
        var vm = (await Loaded()).Profiles;
        Assert.True(vm.Cards[0].IsMain);
        Assert.False(vm.Cards[0].DeleteCommand.CanExecute(null));
        Assert.False(string.IsNullOrEmpty(vm.Cards[0].DeleteTip));
        Assert.False(vm.Cards[1].IsMain);
        Assert.True(vm.Cards[1].DeleteCommand.CanExecute(null));
    }

    [Fact]
    public async Task Status_chip_follows_running_detector()
    {
        var omairData = h.ExtraDesktopData("omair");
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + omairData + "\"", null));
        var main = await Loaded();
        var vm = main.Profiles;
        Assert.Equal(StatusKind.Running, vm.Cards[1].Status);
        Assert.Equal(L.T("Running"), vm.Cards[1].StatusText);
        Assert.Equal(StatusKind.Closed, vm.Cards[2].Status);
        Assert.Equal(L.T("Closed"), vm.Cards[2].StatusText);

        platform.ProcessesTimeOut = true;
        await vm.LoadAsync();
        Assert.Equal(StatusKind.Unknown, vm.Cards[1].Status);
    }

    [Fact]
    public async Task Sizes_measure_in_background_and_session_count_counts_local_records()
    {
        var omairData = h.ExtraDesktopData("omair");
        h.AddDesktopRecord(omairData, "acct-1", "org-1", "a1", "cli-1", @"C:\React\one");
        h.AddDesktopRecord(omairData, "acct-1", "org-1", "a2", "cli-2", @"C:\React\two");
        h.Write(Path.Combine(omairData, "claude-code-sessions", "acct-1", "org-1", "notes.json"), "{}");   // not a record

        var main = Main();
        await main.Profiles.LoadAsync();
        var omair = main.Profiles.Cards[1];
        await main.Profiles.SizesTask;

        Assert.Equal(2, omair.SessionCount);
        Assert.Equal(L.P(2, "{0} session", "{0} sessions"), omair.SessionsText);
        Assert.NotNull(omair.Size);
        Assert.True(omair.Size!.DesktopBytes > 4096);
        Assert.Equal(Fmt.Size(omair.Size.DesktopBytes + omair.Size.CodeBytes), omair.SizeText);
        Assert.False(omair.IsMeasuring);
    }

    [Fact]
    public async Task Profile_sizes_measure_desktop_code_and_global_state()
    {
        var d = new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover();
        var main = d.Profiles[0];
        h.AddDesktopRecord(main.Paths.DesktopData!, "a", "o", "x1", "c1", @"C:\x");
        var size = ProfileSizes.Measure(main, new Cpm.Core.Jobs.CancelFlag());
        Assert.Equal(1, size.SessionCount);
        Assert.Equal(new FileInfo(main.Paths.CodeGlobalState!).Length + Cpm.Core.Safety.SafeFs.SizeOf(main.Paths.CodeConfig!, new Cpm.Core.Jobs.CancelFlag()),
            size.CodeBytes);
        Assert.Equal(Cpm.Core.Safety.SafeFs.SizeOf(main.Paths.DesktopData!, new Cpm.Core.Jobs.CancelFlag()), size.DesktopBytes);
    }

    [Fact]
    public async Task Safe_mode_shows_bar_and_disables_every_write_command()
    {
        using var moved = FakeHome.Create();
        moved.Write(Path.Combine(moved.Roots.RoamingAppData, "Claude", ".user-data-left.1"), "x");
        moved.AddExtraProfile("omair");
        var main = await Loaded(moved);
        Assert.False(main.CanWrite);
        Assert.Contains(main.InfoBars, b => b.Text.Contains(L.T("This Claude version stores data in a way this app doesn't know yet.")));
        var vm = main.Profiles;
        Assert.False(vm.AddProfileCommand.CanExecute(null));
        foreach (var card in vm.Cards)
        {
            Assert.False(card.BackUpCommand.CanExecute(null));
            Assert.False(card.DeleteCommand.CanExecute(null));
            Assert.False(card.RenameCommand.CanExecute(null));
            Assert.False(card.ChangeColorCommand.CanExecute(null));
            Assert.False(card.ShortcutsCommand.CanExecute(null));
            Assert.True(card.OpenFolderCommand.CanExecute(null));   // reading is still fine
        }
    }

    [Fact]
    public async Task Inside_claude_view_shows_reopen_bar_and_disables_writes()
    {
        platform.InsideView = true;
        var main = await Loaded();
        Assert.False(main.CanWrite);
        var bar = Assert.Single(main.InfoBars.OfType<ActionInfoBarViewModel>());
        Assert.Contains(L.T("This app was opened from inside Claude"), bar.Text);
        Assert.Equal(L.T("Reopen correctly"), bar.ActionText);
        Assert.False(main.Profiles.Cards[1].BackUpCommand.CanExecute(null));
        Assert.False(main.Profiles.AddProfileCommand.CanExecute(null));
    }

    [Fact]
    public async Task Writes_are_enabled_on_a_normal_pc()
    {
        var main = await Loaded();
        Assert.True(main.CanWrite);
        Assert.Empty(main.InfoBars);
        Assert.True(main.Profiles.AddProfileCommand.CanExecute(null));
        Assert.True(main.Profiles.Cards[1].BackUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task Header_tiles_show_profile_count_usage_and_last_backup()
    {
        var reg = new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile);
        reg.Upsert(new RegisteredProfile("omair", "omair", null, null, Now.AddDays(-30), Now.AddDays(-2), null, null));
        reg.Upsert(new RegisteredProfile("philip", "philip", null, null, Now.AddDays(-30), Now.AddDays(-9), null, null));
        var main = await Loaded();
        Assert.Equal("3", main.ProfilesTile.Value);
        Assert.Equal(L.T("none running"), main.ProfilesTile.Sub);
        var total = main.Profiles.Cards.Sum(c => c.Size!.DesktopBytes + c.Size.CodeBytes);
        Assert.Equal(Fmt.Size(total), main.UsageTile.Value);
        Assert.Equal("2 days ago", main.BackupTile.Value);
        Assert.Equal("omair", main.BackupTile.Sub);
        Assert.Equal(L.F("Last backup: {0}", "2 days ago"), main.Profiles.Cards[1].LastBackupText);
        Assert.Equal(L.T("Last backup: never"), main.Profiles.Cards[0].LastBackupText);
    }

    [Fact]
    public void Relative_time_reads_naturally()
    {
        Assert.Equal("just now", RelativeTime.Ago(Now.AddSeconds(-20), Now));
        Assert.Equal("5 minutes ago", RelativeTime.Ago(Now.AddMinutes(-5), Now));
        Assert.Equal("1 hour ago", RelativeTime.Ago(Now.AddHours(-1), Now));
        Assert.Equal("yesterday", RelativeTime.Ago(Now.AddDays(-1).AddHours(-2), Now));
        Assert.Equal("2 days ago", RelativeTime.Ago(Now.AddDays(-2), Now));
        Assert.Equal("3 Oct 2026", RelativeTime.Ago(new DateTime(2026, 10, 3, 9, 0, 0, DateTimeKind.Utc), Now));
    }

    [Fact]
    public void Profile_colours_keep_white_initials_readable_and_default_is_stable()
    {
        Assert.Equal(10, ProfileColors.Palette.Count);
        foreach (var hex in ProfileColors.Palette)
            Assert.True(ProfileColors.ContrastWithWhite(hex) >= 4.5, hex + " " + ProfileColors.ContrastWithWhite(hex));
        Assert.Equal(ProfileColors.Palette[0], ProfileColors.Default(Profile.MainId));
        Assert.Equal(ProfileColors.Default("omair"), ProfileColors.Default("omair"));
        Assert.Contains(ProfileColors.Default("philip"), ProfileColors.Palette);
    }

    [Fact]
    public void Initials_come_from_the_display_name()
    {
        Assert.Equal("M", ProfileCardViewModel.InitialsOf("Main"));
        Assert.Equal("WA", ProfileCardViewModel.InitialsOf("Work – Acme"));
        Assert.Equal("O", ProfileCardViewModel.InitialsOf("omair"));
        Assert.Equal("أ", ProfileCardViewModel.InitialsOf("أحمد"));
        Assert.Equal("?", ProfileCardViewModel.InitialsOf("  "));
    }

    [Fact]
    public async Task One_profile_shows_the_empty_state()
    {
        using var solo = FakeHome.Create();
        solo.AddMainClaudeData();
        var main = await Loaded(solo);
        Assert.Single(main.Profiles.Cards);
        Assert.True(main.Profiles.IsEmptyState);
    }

    [Fact]
    public async Task Account_mismatch_between_claude_and_claude_code_shows_a_warning()
    {
        var vm = (await Loaded()).Profiles;
        Assert.False(vm.Cards[1].HasAccountWarning);   // omair: both signed in to the same account
        var config = Path.Combine(h.ExtraDesktopData("omair"), "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("omair-account-0001", "someone-else"));
        await vm.LoadAsync();
        Assert.True(vm.Cards[1].HasAccountWarning);
    }

    [Fact]
    public async Task Open_starts_claude_as_the_profile()
    {
        var vm = (await Loaded()).Profiles;
        vm.Cards[1].OpenCommand.Execute(null);
        var (exe, args, _) = Assert.Single(platform.Started);
        Assert.Equal(platform.Install.LauncherPath, exe);
        Assert.Equal(new[] { "--user-data-dir=" + h.ExtraDesktopData("omair") }, args);
    }

    [Fact]
    public async Task Skeleton_cards_show_while_discovery_runs()
    {
        var main = Main();
        Assert.True(main.Profiles.IsLoading);
        Assert.All(main.Profiles.Items, i => Assert.IsType<SkeletonCardViewModel>(i));
        await main.Profiles.LoadAsync();
        Assert.False(main.Profiles.IsLoading);
        Assert.IsType<AddProfileTileViewModel>(main.Profiles.Items[^1]);
    }
}
