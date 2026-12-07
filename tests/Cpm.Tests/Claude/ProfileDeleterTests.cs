// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class ProfileDeleterTests : IDisposable
{
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private static readonly HashSet<ProfilePart> All = new(Enum.GetValues<ProfilePart>());

    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;
    private readonly ProfileRegistry reg;
    private readonly PathGuard g;

    public ProfileDeleterTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        reg = new ProfileRegistry(app.RegistryFile);
        g = PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily,
            Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"), l => platform.ReadShortcut(l)?.Target);
    }

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() => new ProfileDiscovery(h.Roots, platform, reg).Discover();
    private Profile Get(string id) => Discover().Profiles.Single(p => p.Id == id);
    private Quarantine Q() => new(app, g);

    private ProfileDeleter Deleter() =>
        new(new RunningDetector(platform, h.MainDesktopData), Q(), g, reg, h.Roots);

    private void Running(string id) =>
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + h.ExtraDesktopData(id) + "\"", null));

    [Fact]
    public void Delete_refuses_main()
    {
        var plan = Deleter().Plan(Get("main"), All);
        Assert.NotEmpty(plan.Blockers);
        Assert.Throws<InvalidOperationException>(() => Deleter().Apply(plan, new CancelFlag()));
        Assert.True(Directory.Exists(h.MainDesktopData));
        Assert.True(Directory.Exists(h.MainConfig));
    }

    [Theory]
    [InlineData(RunState.Running)]
    [InlineData(RunState.CodeRunning)]
    [InlineData(RunState.Unknown)]
    public void Delete_refuses_unless_closed(RunState s)
    {
        switch (s)
        {
            case RunState.Running: Running("omair"); break;
            case RunState.CodeRunning:
                h.Write(Path.Combine(h.ExtraConfig("omair"), "sessions", "777.json"), "{\"pid\":777}");
                platform.AlivePids.Add(777);
                break;
            case RunState.Unknown: platform.ProcessesTimeOut = true; break;
        }
        var plan = Deleter().Plan(Get("omair"), All);
        Assert.NotEmpty(plan.Blockers);
        Assert.Throws<InvalidOperationException>(() => Deleter().Apply(plan, new CancelFlag()));
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
    }

    [Fact]
    public void Delete_aborts_if_profile_started_after_plan()
    {
        var plan = Deleter().Plan(Get("omair"), All);
        Assert.Empty(plan.Blockers);
        Running("omair");
        Assert.Throws<InvalidOperationException>(() => Deleter().Apply(plan, new CancelFlag()));
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
        Assert.Empty(Q().List());
    }

    [Fact]
    public void Failed_part_moves_earlier_parts_back()
    {
        var plan = Deleter().Plan(Get("omair"), All);
        var locked = Path.Combine(h.ExtraConfig("omair"), "settings.json");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // Windows reports a folder that cannot be moved as "in use" or as "access denied".
            var ex = Record.Exception(() => Deleter().Apply(plan, new CancelFlag()));
            Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().Name ?? "no exception");
        }
        Assert.True(Directory.Exists(h.ExtraDesktopData("omair")));
        Assert.True(File.Exists(Path.Combine(h.ExtraDesktopData("omair"), "Local State")));
        Assert.True(Directory.Exists(h.ExtraConfig("omair")));
        Assert.Empty(Q().List());
    }

    [Fact]
    public void Delete_quarantines_each_ticked_part_including_virtualized_logs()
    {
        var omair = Get("omair");
        var plan = Deleter().Plan(omair, All);
        Assert.Equal(new[] { ProfilePart.DesktopData, ProfilePart.CodeConfig, ProfilePart.Logs, ProfilePart.Launchers },
            plan.Items.Select(i => i.Part).Distinct());
        var logs = Path.Combine(h.LocalCache("Local"), "Claude-omair");
        Assert.Contains(plan.Items, i => i.Part == ProfilePart.Logs && string.Equals(i.Path, logs, StringComparison.OrdinalIgnoreCase));

        var entries = Deleter().Apply(plan, new CancelFlag());
        Assert.Equal(plan.Items.Count(i => i.Part != ProfilePart.Registration), entries.Count);
        Assert.False(Directory.Exists(h.ExtraDesktopData("omair")));
        Assert.False(Directory.Exists(h.ExtraConfig("omair")));
        Assert.False(Directory.Exists(logs));
        Assert.All(omair.Launchers, l => Assert.False(File.Exists(l.Path)));
        Assert.DoesNotContain(Discover().Profiles, p => p.Id == "omair");
    }

    [Fact]
    public void Deleting_only_desktop_data_leaves_a_discoverable_CodeOnly_profile()
    {
        Deleter().Apply(Deleter().Plan(Get("omair"), new HashSet<ProfilePart> { ProfilePart.DesktopData }), new CancelFlag());
        var omair = Get("omair");
        Assert.Equal(ProfileKind.CodeOnly, omair.Kind);
        Assert.True(Directory.Exists(h.ExtraConfig("omair")));
    }

    [Fact]
    public void Undo_restores_profile_byte_identical()
    {
        var roots = new[] { h.ExtraDesktopData("omair"), h.ExtraConfig("omair"), Path.Combine(h.LocalCache("Local"), "Claude-omair") };
        var before = roots.SelectMany(Hash).ToList();
        var entries = Deleter().Apply(Deleter().Plan(Get("omair"), All), new CancelFlag());
        var q = Q();
        foreach (var e in entries.Reverse()) q.Undo(e);
        Assert.Equal(before, roots.SelectMany(Hash).ToList());
        Assert.Contains(Discover().Profiles, p => p.Id == "omair" && p.Kind == ProfileKind.Extra);
    }

    [Fact]
    public void Registration_is_forgotten_once_the_profile_is_gone_for_good()
    {
        reg.Upsert(new RegisteredProfile("omair", "Omair", "#15803D", null, DateTime.UtcNow, null, null, null));
        var entries = Deleter().Apply(Deleter().Plan(Get("omair"), All), new CancelFlag());
        var d = Discover();
        ProfileDeleter.ForgetUnused(reg, d, Q());
        Assert.NotNull(reg.Find("omair"));          // still in quarantine: Undo brings the name and colour back
        foreach (var e in entries) Q().Undo(e);
        Assert.Equal("Omair", Get("omair").DisplayName);

        Deleter().Apply(Deleter().Plan(Get("omair"), All), new CancelFlag());
        Q().PurgeOlderThan(TimeSpan.Zero);
        ProfileDeleter.ForgetUnused(reg, Discover(), Q());
        Assert.Null(reg.Find("omair"));
    }

    [Fact]
    public void Junction_inside_profile_is_removed_as_link_only()
    {
        var outside = Path.Combine(h.Roots.Home, "Projects", "keep");
        h.Write(Path.Combine(outside, "important.txt"), "keep me");
        Junction.Create(Path.Combine(h.ExtraDesktopData("omair"), "linked"), outside);

        Deleter().Apply(Deleter().Plan(Get("omair"), All), new CancelFlag());
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(outside, "important.txt")));
        Q().PurgeOlderThan(TimeSpan.Zero);
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(outside, "important.txt")));
    }

    private static IEnumerable<string> Hash(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => Path.GetRelativePath(root, f) + "=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
}
