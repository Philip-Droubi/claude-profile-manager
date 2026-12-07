// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.Services;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;
using Cpm.Core.Safety;
using Cpm.Core.Update;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>Help &amp; About: tips, activity history, the quarantine, updates, install and uninstall, license.</summary>
public sealed class HelpAboutTests : IDisposable
{
    public HelpAboutTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    public sealed class FakeHelp : IHelpBackend
    {
        public string Version => "1.0";
        public string RunningFrom => @"C:\Users\Alex\Downloads\ClaudeProfileManager.exe";
        public bool IsInstalled { get; set; }
        public bool CanInstall => true;
        public string InstallDir => @"C:\Users\Alex\AppData\Local\Programs\Claude Profile Manager";
        public int Installs, Uninstalls, Purges;
        public void Install() { Installs++; IsInstalled = true; }
        public void StartUninstall() => Uninstalls++;
        public bool AutoUpdate { get; set; } = true;
        public ReleaseInfo? Release;
        public string? UpdateProblem { get; set; }
        public bool CanSelfUpdate { get; set; } = true;
        public List<string> Installed = new();
        public Task<ReleaseInfo?> CheckAsync(bool manual) => Task.FromResult(Release);
        public Task<string?> DownloadAsync(ReleaseInfo r, IProgress<double> p) => Task.FromResult<string?>(@"C:\x\ClaudeProfileManager.exe");
        public bool InstallUpdate(string exe, string version) { Installed.Add(version); return true; }
        public IReadOnlyList<string> Activity(int max) => new[] { "2026-11-29 10:00  Backed up Work", "2026-11-28 09:00  Added Work" };
        public void OpenLogFolder() { }
        public List<QuarantineEntry> Entries = new() { new("1", @"C:\x\a", @"C:\q\1\a", "Profile Work", new DateTime(2026, 11, 27), 5L << 20) };
        public IReadOnlyList<QuarantineEntry> Quarantine() => Entries;
        public void Undo(QuarantineEntry e) => Entries.Remove(e);
        public int DeleteQuarantine() { Purges++; var n = Entries.Count; Entries.Clear(); return n; }
        public void Open(string target) { }
        public int Guides;
        public void OpenGuide() => Guides++;
        public string? LicenseFile => null;
        public string? NoticeFile => null;
    }

    private static (HelpAboutViewModel Vm, FakeHelp B, BackupWizardTests.FakeDialogs D) Make(FakeHelp? b = null)
    {
        b ??= new FakeHelp();
        var d = new BackupWizardTests.FakeDialogs();
        var main = new MainViewModel { Dialogs = d };
        var vm = new HelpAboutViewModel(main, () => b);
        vm.Load();
        return (vm, b, d);
    }

    [Fact]
    public void It_shows_the_version_tips_history_and_the_unofficial_line()
    {
        var (vm, _, _) = Make();
        Assert.Contains("1.0", vm.VersionText);
        Assert.Equal(6, vm.Tips.Count);
        Assert.Equal(6, vm.Safety.Count);
        Assert.Equal(15, vm.Faqs.Count);
        Assert.Equal(2, vm.History.Count);
        Assert.Contains("Unofficial", vm.UnofficialText);
        Assert.Single(vm.Quarantined);
    }

    [Fact]
    public void Help_and_about_are_separate_pages()
    {
        var (vm, b, _) = Make();
        Assert.True(vm.IsHelp);
        var shell = MainViewModel.CreateDemo();
        shell.SelectTab(Tab.About);
        Assert.Equal(7, shell.Tabs.Count);
        Assert.True(shell.About.IsAbout);
        shell.SelectTab(Tab.Help);
        Assert.True(shell.About.IsHelp);
        vm.OpenGuideCommand.Execute(null);
        Assert.Equal(1, b.Guides);
    }

    [Fact]
    public void The_questions_open_on_a_click_and_the_search_finds_words_in_answers_too()
    {
        var (vm, _, _) = Make();
        var first = vm.Faqs[0];
        Assert.False(first.IsOpen);
        first.ToggleCommand.Execute(null);
        Assert.True(first.IsOpen);
        Assert.Equal("−", first.Sign);

        vm.FaqSearch = "session";
        Assert.Contains(vm.Faqs, f => f.IsShown && f.Question == L.T("How do I find a session?"));
        Assert.Contains(vm.Faqs, f => !f.IsShown);
        vm.FaqSearch = "Search titles";   // only in an answer
        Assert.Single(vm.Faqs, f => f.IsShown);
        Assert.False(vm.NoFaqMatch);
        vm.FaqSearch = "zebra";
        Assert.True(vm.NoFaqMatch);
        vm.FaqSearch = "";
        Assert.All(vm.Faqs, f => Assert.True(f.IsShown));
    }

    [Fact]
    public async Task A_manual_check_always_says_what_it_found()
    {
        var (vm, b, _) = Make();
        await vm.CheckForUpdatesAsync();
        Assert.Equal(L.T("You have the latest version."), vm.UpdateStatus);
        Assert.False(vm.HasUpdate);

        b.UpdateProblem = "Could not check for updates: offline";
        await vm.CheckForUpdatesAsync();
        Assert.Equal("Could not check for updates: offline", vm.UpdateStatus);

        b.UpdateProblem = null;
        b.Release = new ReleaseInfo("v1.1", new Version(1, 1), "https://github.com/x", new string('a', 64), "notes");
        await vm.CheckForUpdatesAsync();
        Assert.True(vm.HasUpdate);
        await vm.UpdateNowAsync();
        Assert.Equal(new[] { "1.1" }, b.Installed);
    }

    [Fact]
    public async Task On_a_mac_an_update_is_only_a_link()
    {
        var (vm, b, _) = Make(new FakeHelp { CanSelfUpdate = false, Release = new ReleaseInfo("v1.1", new Version(1, 1), "https://github.com/x", new string('a', 64), "") });
        await vm.CheckForUpdatesAsync();
        Assert.Equal(L.F("Version {0} is available.", "1.1"), vm.UpdateStatus);
        Assert.False(vm.CanUpdateHere);
        await vm.UpdateNowAsync();
        Assert.Empty(b.Installed);
    }

    [Fact]
    public void Install_and_uninstall_go_to_the_backend()
    {
        var (vm, b, _) = Make();
        Assert.False(vm.IsInstalled);
        vm.InstallCommand.Execute(null);
        Assert.Equal(1, b.Installs);
        Assert.True(vm.IsInstalled);
        vm.UninstallCommand.Execute(null);
        Assert.Equal(1, b.Uninstalls);
    }

    [Fact]
    public async Task Deleting_the_quarantine_needs_the_typed_count_and_undo_brings_one_back()
    {
        var (vm, b, d) = Make();
        d.OnPrompt = p => { if (p.ShowInput) p.Text = "2"; return true; };   // the wrong count
        await vm.DeleteQuarantineAsync();
        Assert.Equal(0, b.Purges);
        d.OnPrompt = p => { if (p.ShowInput) p.Text = "1"; return true; };
        await vm.DeleteQuarantineAsync();
        Assert.Equal(1, b.Purges);
        Assert.Empty(vm.Quarantined);

        var (vm2, b2, _) = Make();
        vm2.Quarantined[0].UndoCommand.Execute(null);
        Assert.Empty(b2.Entries);
        Assert.Empty(vm2.Quarantined);
    }
}
