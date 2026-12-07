// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Install;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Install;

/// <summary>Install on this PC (per user, no admin) and its uninstall: the app's own folder, shortcuts and Apps entry
/// only; profiles and Claude's data are never touched.</summary>
public sealed class InstallerTests : IDisposable
{
    private readonly FakeHome h = FakeHome.Create();
    private readonly FakePlatform plat = new();
    private readonly MemoryRegistry reg = new();
    private readonly AppPaths app;
    private readonly string downloaded;

    public InstallerTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        downloaded = Path.Combine(h.Roots.Home, "Downloads", "ClaudeProfileManager.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(downloaded)!);
        File.WriteAllText(downloaded, "exe bytes");
    }

    public void Dispose() => h.Dispose();

    /// <summary>The registry as a dictionary of keys.</summary>
    public sealed class MemoryRegistry : IRegistry
    {
        public readonly Dictionary<string, Dictionary<string, object>> Keys = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, object>? ReadKey(string key) => Keys.TryGetValue(key, out var v) ? v : null;
        public void WriteKey(string key, IReadOnlyDictionary<string, object> values) => Keys[key] = new Dictionary<string, object>(values);
        public void DeleteKey(string key) => Keys.Remove(key);
    }

    private PathGuard Guard(string appExe) =>
        PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, appExe, l => plat.ReadShortcut(l)?.Target);

    private Installer Make(string appExe, JobRunner? jobs = null, Func<bool>? journalOpen = null, AppPaths? paths = null) =>
        new(reg, h.Roots, paths ?? app, plat, Guard(appExe), jobs, journalOpen);

    private string Installed => Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");

    [Theory]
    [InlineData("legal/LICENSE.txt")]
    [InlineData("legal/NOTICE.txt")]
    [InlineData("readme/README.ar.txt")]
    public void Single_exe_can_materialize_its_documents_in_both_layouts(string resource)
    {
        var guard = Guard(downloaded);
        foreach (var (root, intent) in new[] { (app.InstallDir, GuardIntent.Install), (app.DataDir, GuardIntent.Write) })
        {
            var path = Cpm.App.Services.HelpBackend.WriteDocument(resource, root, guard, intent);
            Assert.Equal(Path.Combine(root, "Docs", Path.GetFileName(resource)), path);
            var content = File.ReadAllBytes(path);
            Assert.NotEmpty(content);
            File.WriteAllText(path, "old version");
            Cpm.App.Services.HelpBackend.WriteDocument(resource, root, guard, intent);
            Assert.Equal(content, File.ReadAllBytes(path));
        }
    }

    private string ProfileShortcut(string target)
    {
        var link = Path.Combine(h.Roots.Desktop, "Claude Work.lnk");
        plat.CreateShortcut(new ShortcutSpec(link, target, "--launch work", "icon.ico", "Open Claude as Work", Path.GetDirectoryName(target)!));
        return link;
    }

    [Fact]
    public void Install_writes_uninstall_key_and_shortcuts()
    {
        var profileLink = ProfileShortcut(downloaded);
        var i = Make(downloaded);
        Assert.False(i.IsInstalled);
        i.Install(downloaded, "1.0");

        Assert.Equal("exe bytes", File.ReadAllText(Installed));
        Assert.True(i.IsInstalled);
        var key = reg.ReadKey(Installer.UninstallKey)!;
        Assert.Equal("Profile Manager for Claude", key["DisplayName"]);
        Assert.Equal("1.0", key["DisplayVersion"]);
        Assert.Equal("Philip Droubi", key["Publisher"]);
        Assert.Equal(Installed, key["DisplayIcon"]);
        Assert.Equal(app.InstallDir, key["InstallLocation"]);
        Assert.Equal("\"" + Installed + "\" --uninstall", key["UninstallString"]);
        Assert.Equal(1, key["NoModify"]);
        Assert.Equal(1, key["NoRepair"]);
        Assert.True((int)key["EstimatedSize"] >= 0);

        foreach (var link in new[] { Path.Combine(h.Roots.Desktop, PathGuard.AppShortcutName), Path.Combine(h.Roots.StartMenuPrograms, PathGuard.AppShortcutName) })
        {
            var s = plat.ReadShortcut(link);
            Assert.NotNull(s);
            Assert.Equal(Installed, s!.Target);
            Assert.Equal("", s.Arguments);
        }
        // The profile shortcuts now start the installed copy, with their own arguments.
        var p = plat.ReadShortcut(profileLink)!;
        Assert.Equal(Installed, p.Target);
        Assert.Equal("--launch work", p.Arguments);
    }

    [Fact]
    public void Uninstall_keeps_profiles_and_claude_data()
    {
        var extra = new[]
        {
            Path.Combine(h.Roots.RoamingAppData, "Claude-work"), Path.Combine(h.Roots.Home, ".claude-work"), h.MainConfig,
            Path.Combine(app.QuarantineDir, "q1"), Path.Combine(app.AutomaticBackupsDir, "b1"),
        };
        foreach (var d in extra)
        {
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "f.txt"), "data");
        }
        ProfileShortcut(downloaded);
        Make(downloaded).Install(downloaded, "1.0");

        var i = Make(downloaded);
        var plan = i.PlanUninstall();
        Assert.Empty(plan.Blockers);
        Assert.Equal(4, plan.QuarantineBytes);
        Assert.Equal(4, plan.AutomaticBackupBytes);
        i.Uninstall(plan, removeProfileShortcuts: false, deleteKeptData: false);

        Assert.False(Directory.Exists(app.InstallDir));
        Assert.Null(reg.ReadKey(Installer.UninstallKey));
        Assert.False(File.Exists(Path.Combine(h.Roots.Desktop, PathGuard.AppShortcutName)));
        Assert.False(File.Exists(Path.Combine(h.Roots.StartMenuPrograms, PathGuard.AppShortcutName)));
        foreach (var d in extra) Assert.True(File.Exists(Path.Combine(d, "f.txt")), d + " is gone");
        Assert.True(File.Exists(Path.Combine(h.Roots.Desktop, "Claude Work.lnk")));   // asked about, and kept

        // Asked to, it removes the profile shortcuts and the kept data too; never the profiles.
        Make(downloaded).Install(downloaded, "1.0");
        var again = Make(downloaded);
        again.Uninstall(again.PlanUninstall(), removeProfileShortcuts: true, deleteKeptData: true);
        Assert.False(File.Exists(Path.Combine(h.Roots.Desktop, "Claude Work.lnk")));
        Assert.False(Directory.Exists(Path.Combine(app.QuarantineDir, "q1")));
        Assert.False(Directory.Exists(Path.Combine(app.AutomaticBackupsDir, "b1")));
        Assert.True(File.Exists(Path.Combine(h.Roots.RoamingAppData, "Claude-work", "f.txt")));
        Assert.True(File.Exists(Path.Combine(h.Roots.Home, ".claude-work", "f.txt")));
    }

    [Fact]
    public async Task Uninstall_refused_while_job_or_journal()
    {
        Make(downloaded).Install(downloaded, "1.0");
        var jobs = new JobRunner();
        var gate = new ManualResetEventSlim();
        var run = jobs.Run("work", (_, _) => { gate.Wait(); return new JobResult(JobOutcome.Done, null); }, new NoSink());
        try
        {
            var busy = Make(downloaded, jobs);
            var plan = busy.PlanUninstall();
            Assert.NotEmpty(plan.Blockers);
            Assert.Throws<InvalidOperationException>(() => busy.Uninstall(plan, false, false));
            Assert.True(File.Exists(Installed));
        }
        finally
        {
            gate.Set();
            await run;
        }
        var journal = Make(downloaded, journalOpen: () => true).PlanUninstall();
        Assert.NotEmpty(journal.Blockers);
        Assert.Empty(Make(downloaded, jobs).PlanUninstall().Blockers);
    }

    private sealed class NoSink : IProgressSink
    {
        public void Report(JobProgress p) { }
    }

    [Fact]
    public void Uninstall_deletes_only_install_dir_with_expected_suffix()
    {
        // An install folder that does not end with \Programs\Claude Profile Manager is never deleted.
        var odd = h.Roots with { LocalPrograms = Path.Combine(h.Roots.LocalAppData, "Apps") };
        var oddApp = new AppPaths(odd, OsKind.Windows);
        Directory.CreateDirectory(oddApp.InstallDir);
        File.WriteAllText(Path.Combine(oddApp.InstallDir, "ClaudeProfileManager.exe"), "x");
        File.WriteAllText(Path.Combine(odd.LocalPrograms, "other.txt"), "keep");
        var i = new Installer(reg, odd, oddApp, plat, PathGuard.Create(odd, oddApp, h.MainDesktopData, h.MainConfig, h.PackageFamily, downloaded, l => plat.ReadShortcut(l)?.Target));
        i.Uninstall(i.PlanUninstall(), false, false);
        Assert.True(File.Exists(Path.Combine(oddApp.InstallDir, "ClaudeProfileManager.exe")));
        Assert.True(File.Exists(Path.Combine(odd.LocalPrograms, "other.txt")));

        // Running from the install folder: a hidden command removes it after the app exits.
        Make(downloaded).Install(downloaded, "1.0");
        var self = Make(Installed);
        self.Uninstall(self.PlanUninstall(), false, false, runningExe: Installed);
        Assert.True(Directory.Exists(app.InstallDir));
        var (exe, args, _) = Assert.Single(plat.Started);
        Assert.Equal("cmd.exe", Path.GetFileName(exe), ignoreCase: true);
        // One token each, so only the path is quoted (by the argument list) and "&" stays cmd's separator.
        Assert.Equal(new[] { "/c", "timeout", "4", "&", "rd", "/s", "/q", app.InstallDir }, args);
        Assert.EndsWith(Path.Combine("Programs", "Claude Profile Manager"), app.InstallDir);
    }
}
