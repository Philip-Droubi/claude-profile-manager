// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App;
using Cpm.App.Cli;
using Cpm.Core.Install;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Tests.Install;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>"--uninstall" (Settings > Apps): it skips the single-instance mutex, confirms first, refuses while busy,
/// asks about the profile shortcuts, keeps the deleted items and automatic backups unless deleting is typed.</summary>
public sealed class UninstallCommandTests : IDisposable
{
    private readonly FakeHome h = FakeHome.Create();
    private readonly FakePlatform plat = new();
    private readonly InstallerTests.MemoryRegistry reg = new();
    private readonly AppPaths app;
    private readonly string exe;

    public UninstallCommandTests()
    {
        L.Init("en", AppLanguages.Open);
        app = new AppPaths(h.Roots, OsKind.Windows);
        exe = Path.Combine(h.Roots.Home, "Downloads", "ClaudeProfileManager.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "exe");
        Directory.CreateDirectory(Path.Combine(app.QuarantineDir, "q1"));
        File.WriteAllText(Path.Combine(app.QuarantineDir, "q1", "f"), "12345");
        Make().Install(exe, "1.0");
    }

    public void Dispose() => h.Dispose();

    private Installer Make(Func<bool>? journalOpen = null) =>
        new(reg, h.Roots, app, plat, PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, exe, l => plat.ReadShortcut(l)?.Target), null, journalOpen);

    /// <summary>Answers the questions in order and records them.</summary>
    private sealed class FakeUi : IUninstallUi
    {
        public readonly Queue<bool> Answers = new();
        public string? Typed;
        public readonly List<string> Asked = new();
        public readonly List<string> Shown = new();
        public Task<bool> ConfirmAsync(string title, string message, string ok) { Asked.Add(message); return Task.FromResult(Answers.Dequeue()); }
        public Task<bool> TypeToConfirmAsync(string title, string message, string expected) { Asked.Add(message); return Task.FromResult(Typed == expected); }
        public Task ShowAsync(string title, string message) { Shown.Add(message); return Task.CompletedTask; }
    }

    [Fact]
    public void Uninstall_switch_runs_before_the_mutex()
    {
        Assert.False(Program.UsesSingleInstance(CliOptions.Parse(new[] { "--uninstall" })));
        Assert.False(Program.UsesSingleInstance(CliOptions.Parse(new[] { "--launch", "work" })));
        Assert.False(Program.UsesSingleInstance(CliOptions.Parse(new[] { "--list" })));
        Assert.True(Program.UsesSingleInstance(CliOptions.None));
        Assert.True(Program.UsesSingleInstance(CliOptions.Parse(new[] { "--sandbox", "x" })));
    }

    [Fact]
    public async Task Declining_changes_nothing()
    {
        var ui = new FakeUi();
        ui.Answers.Enqueue(false);
        Assert.Equal(1, await UninstallCommand.RunAsync(Make(), ui, () => true));
        Assert.True(Make().IsInstalled);
    }

    [Fact]
    public async Task A_running_copy_that_does_not_close_stops_it()
    {
        var ui = new FakeUi();
        Assert.Equal(1, await UninstallCommand.RunAsync(Make(), ui, () => false));
        Assert.Single(ui.Shown);
        Assert.True(Make().IsInstalled);
    }

    [Fact]
    public async Task An_open_restore_journal_stops_it()
    {
        var ui = new FakeUi();
        ui.Answers.Enqueue(true);
        Assert.Equal(1, await UninstallCommand.RunAsync(Make(() => true), ui, () => true));
        Assert.Single(ui.Shown);
        Assert.True(Make().IsInstalled);
    }

    [Fact]
    public async Task Kept_data_stays_unless_deleting_is_typed()
    {
        // Uninstall, keep the profile shortcuts, choose "Delete them" but type the wrong count: everything is kept.
        var ui = new FakeUi { Typed = "7" };
        ui.Answers.Enqueue(true);
        ui.Answers.Enqueue(false);
        ui.Answers.Enqueue(true);
        Assert.Equal(0, await UninstallCommand.RunAsync(Make(), ui, () => true));
        Assert.False(Make().IsInstalled);
        Assert.True(File.Exists(Path.Combine(app.QuarantineDir, "q1", "f")));
        Assert.Contains(ui.Asked, a => a.Contains("< 1 MB", StringComparison.Ordinal));   // the sizes are shown
        Assert.Contains(ui.Shown, s => s.Contains(L.T("Your profiles and Claude's data are still there."), StringComparison.Ordinal));

        // Typing the count deletes them.
        Make().Install(exe, "1.0");
        var typed = new FakeUi { Typed = "1" };
        typed.Answers.Enqueue(true);
        typed.Answers.Enqueue(true);
        typed.Answers.Enqueue(true);
        Assert.Equal(0, await UninstallCommand.RunAsync(Make(), typed, () => true));
        Assert.False(Directory.Exists(Path.Combine(app.QuarantineDir, "q1")));
    }
}
