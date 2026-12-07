// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;
using Cpm.Core.Sessions;
using Xunit;

namespace Cpm.Tests.App;

public class SessionsViewModelTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

    public SessionsViewModelTests() => L.Init("en", AppLanguages.Open);

    internal static SessionInfo S(string id, string? title, string? cwd, long bytes, SessionKind kind = SessionKind.Cli, string profile = "omair",
        bool hidden = false, int? deletes = null, int ageDays = 1) =>
        new(profile, kind, id, id, cwd, title, Now.AddDays(-ageDays - 1), Now.AddDays(-ageDays), "claude-opus-5-5", false, hidden,
            hidden ? @"other\org" : null, @"C:\Users\x\.claude\projects\p\" + id + ".jsonl", bytes, false, false, deletes);

    private static SessionsViewModel Vm(params SessionInfo[] rows)
    {
        var vm = new SessionsViewModel(null, new MainViewModel(), () => Now);
        vm.SetSessions(rows.Select(r => (r, r.ProfileId == "main" ? "Main" : r.ProfileId)));
        return vm;
    }

    [Fact]
    public void Open_folder_reveals_chat_storage_and_never_uses_the_working_directory()
    {
        using var home = Cpm.Tests.TestSupport.FakeHome.ThisPc();
        var platform = new Cpm.Tests.TestSupport.FakePlatform();
        var services = AppServices.Create(home.Roots, platform);
        var vm = new SessionsViewModel(services, new MainViewModel(services));
        var transcript = Path.Combine(home.Roots.Home, "projects", "sample", "chat.jsonl");
        var record = Path.Combine(home.Roots.Home, "records", "chat.json");
        home.Write(transcript, "{}");
        home.Write(record, "{}");
        var session = S("chat", "Test chat", home.Roots.Home, 2) with { TranscriptPath = transcript, RecordPath = record };
        vm.SetSessions(new[] { (session, "Test") });
        vm.Selected = vm.Visible.Single();
        var open = vm.Details!.OpenFolderCommand;
        open.Execute(null);
        Assert.Equal(transcript, Assert.Single(platform.OpenedFolders));
        File.Delete(transcript);
        open.Execute(null);
        Assert.Equal(record, platform.OpenedFolders.Last());
        File.Delete(record);
        Assert.False(open.CanExecute(null));
    }

    [Fact]
    public void Search_filters_by_title_and_path()
    {
        var vm = Vm(S("a", "Fix the login bug", @"C:\React\shop", 10), S("b", "Write docs", @"C:\React\login-page", 20), S("c", "Other", @"D:\x", 30));
        Assert.Equal(3, vm.Visible.Count);
        vm.SearchText = "LOGIN";
        Assert.Equal(new[] { "a", "b" }, vm.Visible.Select(r => r.Info.Id).OrderBy(x => x));
        vm.SearchText = "";
        Assert.Equal(3, vm.Visible.Count);
    }

    [Fact]
    public void Sort_by_size_descending()
    {
        var vm = Vm(S("small", "s", null, 10), S("big", "b", null, 3000), S("mid", "m", null, 500));
        vm.SortChoice = vm.SortChoices.Single(c => c.Id == "size");
        Assert.Equal(new[] { "big", "mid", "small" }, vm.Visible.Select(r => r.Info.Id));
        vm.SortChoice = vm.SortChoices.Single(c => c.Id == "title");
        Assert.Equal(new[] { "b", "m", "s" }, vm.Visible.Select(r => r.Title));
    }

    [Fact]
    public void Filters_by_profile_type_and_project()
    {
        var vm = Vm(S("a", "a", @"C:\React\shop", 1, SessionKind.DesktopCode, "main"), S("b", "b", @"C:\React\shop", 1), S("c", "c", @"D:\other", 1, SessionKind.Cowork));
        vm.ProfileFilter = vm.ProfileChoices.Single(c => c.Id == "main");
        Assert.Equal(new[] { "a" }, vm.Visible.Select(r => r.Info.Id));
        vm.ProfileFilter = vm.ProfileChoices[0];
        vm.TypeFilter = vm.TypeChoices.Single(c => c.Id == nameof(SessionKind.Cowork));
        Assert.Equal(new[] { "c" }, vm.Visible.Select(r => r.Info.Id));
        vm.TypeFilter = vm.TypeChoices[0];
        vm.ProjectFilter = vm.ProjectChoices.Single(c => c.Name == "shop");
        Assert.Equal(new[] { "a", "b" }, vm.Visible.Select(r => r.Info.Id).OrderBy(x => x));
    }

    [Fact]
    public void Hidden_chip_shown_for_other_account()
    {
        var vm = Vm(S("h", "Hidden one", null, 1, SessionKind.DesktopCode, hidden: true), S("v", "Visible one", null, 1, SessionKind.DesktopCode));
        Assert.Contains(L.T("Hidden (signed in to another account)"), vm.Visible.Single(r => r.Info.Id == "h").Chips.Select(c => c.Text));
        Assert.Empty(vm.Visible.Single(r => r.Info.Id == "v").Chips);
    }

    [Fact]
    public void Retention_chip_text_for_25_day_old_cli_session()
    {
        var row = Vm(S("old", "Old", null, 1, deletes: 5, ageDays: 25)).Visible.Single();
        Assert.Equal(L.P(5, "Claude deletes this in {0} day", "Claude deletes this in {0} days"), row.RetentionChip);
        Assert.Contains(row.Chips, c => c.Text == row.RetentionChip && c.IsWarning);
        Assert.Equal("Claude deletes this in 1 day", L.P(1, "Claude deletes this in {0} day", "Claude deletes this in {0} days"));
    }

    [Fact]
    public void Desktop_session_main_action_is_open_in_claude()
    {
        var vm = Vm(S("d", "Desktop one", null, 1, SessionKind.DesktopCode), S("c", "Cli one", null, 1));
        vm.Selected = vm.Visible.Single(r => r.Info.Id == "d");
        Assert.Equal(L.T("Open in Claude"), vm.Details!.MainActionText);
        Assert.True(vm.Details.ShowSecondary);
        Assert.Equal(L.T("Resume in terminal"), vm.Details.SecondaryActionText);
        vm.Selected = vm.Visible.Single(r => r.Info.Id == "c");
        Assert.Equal(L.T("Resume in terminal"), vm.Details!.MainActionText);
        Assert.False(vm.Details.ShowSecondary);
        Assert.True(vm.Details.BackUpCommand.CanExecute(null));    // backs up only this session (Task 19)
    }

    [Fact]
    public void Untitled_sessions_get_a_readable_title()
    {
        var row = Vm(S("u", null, @"C:\React\shop", 1)).Visible.Single();
        Assert.Equal(L.T("(untitled)"), row.Title);
        Assert.Equal(L.F("{0} · {1}", "shop", "omair"), row.SubLine);
    }
}
