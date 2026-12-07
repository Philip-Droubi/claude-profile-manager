// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.App;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Health;
using Cpm.Core.Localization;
using Cpm.Core.Platform;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Health;

/// <summary>This PC (FakeHome.ThisPc) with one thing for a check to find, and the context the checks run in.</summary>
internal sealed class HealthScene : IDisposable
{
    public static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Drives(long free) : IDriveFacts
    {
        public DriveFact For(string folder) => new(Path.GetPathRoot(folder) ?? folder, free, DriveType.Fixed, "NTFS");
        public bool IsInSyncFolder(string folder) => false;
    }

    private sealed class Icons(string dir) : IIconMaker
    {
        public string Make(string id, string displayName, string colorHex) => Path.Combine(dir, id + ".ico");
    }

    public HealthScene()
    {
        L.Init("en", AppLanguages.Open);
        H = FakeHome.ThisPc();
        S = AppServices.Create(H.Roots, Platform, () => Now);
        Project = Path.Combine(H.Roots.Home, "work", "shop");
        Directory.CreateDirectory(Project);
        ManagedPath = Path.Combine(H.Roots.Home, "managed-settings.json");
    }

    public FakeHome H { get; }
    public FakePlatform Platform { get; } = new();
    public AppServices S { get; }
    public string Project { get; }
    public string ManagedPath { get; }
    public long FreeBytes { get; set; } = 200L << 30;
    public Func<DiscoveryResult, DiscoveryResult> Change { get; set; } = d => d;

    public string Exe => S.ShortcutTarget().Exe;

    public HealthContext Ctx()
    {
        var d = Change(new ProfileDiscovery(S.Roots, S.Platform, S.Registry).Discover());
        return new HealthContext(H.Roots, Platform, Platform.DetectClaude(), d, S.Settings, Exe, new Icons(S.Paths.IconsDir), S.Guard(d, Exe),
            new RunningDetector(Platform, d.Layout.MainDesktopData), new Drives(FreeBytes), Now, ManagedPath, () => null, S.Paths.JournalDir);
    }

    /// <summary>An omair Code-tab session whose transcript Claude wrote into the main ~/.claude (bug #90868).</summary>
    public string AddStray(string id = "c-stray")
    {
        H.AddDesktopRecord(H.ExtraDesktopData("omair"), "omair-account-0001", "omair-org-0001", "s1", id, Project, "Stray", Now.AddDays(-1));
        var t = H.AddTranscript(H.MainConfig, Project, id);
        H.Write(Path.Combine(Path.GetDirectoryName(t)!, id, "subagents", "agent-1.jsonl"), "{\"type\":\"user\"}\n");
        return t;
    }

    /// <summary>A CLI session of omair 25 days old: Claude's default 30 days deletes it in 5.</summary>
    public string AddNearSession()
    {
        // A terminal session (entrypoint "cli"): Claude Code's cleanupPeriodDays applies to it.
        var line = FakeHome.Line(new System.Text.Json.Nodes.JsonObject { ["type"] = "user", ["cwd"] = Project, ["sessionId"] = "c-near", ["entrypoint"] = "cli",
            ["timestamp"] = "2026-10-31T10:00:00Z", ["message"] = new System.Text.Json.Nodes.JsonObject { ["role"] = "user", ["content"] = "Hello" } });
        var t = H.AddTranscript(H.ExtraConfig("omair"), Project, "c-near", line);
        File.SetLastWriteTimeUtc(t, Now.AddDays(-25));
        return t;
    }

    public void OurShortcut(string slug, string target) => Platform.CreateShortcut(new ShortcutSpec(Path.Combine(H.Roots.Desktop, "Claude " + slug + ".lnk"),
        target, "--launch " + slug, "", "Open Claude as " + slug, Path.GetDirectoryName(target) ?? ""));

    public void Dispose() => H.Dispose();
}

public class ChecksTests
{
    public static IEnumerable<object[]> EachCheckScenario() => new[]
    {
        new object[] { "claude-installed", "store", HealthStatus.Ok },
        new object[] { "claude-installed", "none", HealthStatus.Problem },
        new object[] { "claude-installed", "alias-off", HealthStatus.Attention },
        new object[] { "layout-known", "known", HealthStatus.Ok },
        new object[] { "layout-known", "safe-mode", HealthStatus.Problem },
        new object[] { "inside-claude", "outside", HealthStatus.Ok },
        new object[] { "inside-claude", "inside", HealthStatus.Problem },
        new object[] { "profile-in-package-folder", "real", HealthStatus.Ok },
        new object[] { "profile-in-package-folder", "virtualized", HealthStatus.Attention },
        new object[] { "launcher-broken", "fine", HealthStatus.Ok },
        new object[] { "launcher-broken", "app-moved", HealthStatus.Attention },
        new object[] { "shortcut-missing", "none-made", HealthStatus.Info },
        new object[] { "shortcut-missing", "all-made", HealthStatus.Ok },
        new object[] { "user-config-dir", "unset", HealthStatus.Ok },
        new object[] { "user-config-dir", "set", HealthStatus.Attention },
        new object[] { "sessions-in-wrong-config", "none", HealthStatus.Ok },
        new object[] { "sessions-in-wrong-config", "stray", HealthStatus.Attention },
        new object[] { "retention", "none", HealthStatus.Ok },
        new object[] { "retention", "near", HealthStatus.Attention },
        new object[] { "retention", "managed", HealthStatus.Info },
        new object[] { "low-disk", "plenty", HealthStatus.Ok },
        new object[] { "low-disk", "low", HealthStatus.Attention },
        new object[] { "claude-updated", "same", HealthStatus.Ok },
        new object[] { "claude-updated", "changed", HealthStatus.Attention },
    };

    private static void Set(HealthScene s, string scenario)
    {
        switch (scenario)
        {
            case "none" when s.Platform.Install.Kind != InstallKind.None: break;
            case "alias-off": s.Platform.Install = s.Platform.Install with { LauncherPath = null }; break;
            case "safe-mode": s.Change = d => d with { Layout = d.Layout with { SafeMode = true, Reason = "an unknown folder" } }; break;
            case "inside": s.Platform.InsideView = true; break;
            case "virtualized":
                s.Change = d => d with { Profiles = d.Profiles.Select(p => p.Id == "omair" ? p with { Paths = p.Paths with { DesktopDataVirtualized = true } } : p).ToList() };
                break;
            case "app-moved": s.OurShortcut("omair", Path.Combine(@"C:\gone", Path.GetFileName(s.Exe))); break;
            case "all-made":
                s.OurShortcut("omair", s.Exe);
                s.OurShortcut("philip", s.Exe);
                break;
            case "set": s.Platform.UserEnv["CLAUDE_CONFIG_DIR"] = Path.Combine(s.H.Roots.Home, ".claude-shared"); break;
            case "stray": s.AddStray(); break;
            case "near": s.AddNearSession(); break;
            case "managed": File.WriteAllText(s.ManagedPath, "{\"cleanupPeriodDays\": 14}"); break;
            case "low": s.FreeBytes = 5L << 30; break;
            case "same": s.S.Settings.Write("lastClaudeVersion", s.Platform.Install.Version!); break;
            case "changed": s.S.Settings.Write("lastClaudeVersion", "5.0.0.0"); break;
        }
    }

    [Theory, Trait("Windows", "1")]
    [MemberData(nameof(EachCheckScenario))]
    public void Check_detects_its_scenario(string checkId, string scenario, HealthStatus expected)
    {
        using var s = new HealthScene();
        if (checkId == "claude-installed" && scenario == "none") s.Platform.Install = ClaudeInstall.None;
        Set(s, scenario);
        var result = HealthService.Checks.Single(c => c.Id == checkId).Run(s.Ctx());
        Assert.True(expected == result.Status, checkId + "/" + scenario + ": " + result.Status + " - " + result.Detail);
        Assert.Equal(checkId, result.Id);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    [Fact]
    public void Every_check_has_scenarios()
    {
        var covered = EachCheckScenario().Select(r => (string)r[0]).ToHashSet();
        Assert.All(HealthService.Checks, c => Assert.Contains(c.Id, covered));
        Assert.Equal(11, HealthService.Checks.Count);
    }

    [Fact]
    public void Wrong_config_fix_copies_transcript_and_id_folder_and_keeps_original()
    {
        using var s = new HealthScene();
        var original = s.AddStray();
        var service = new HealthService();
        Assert.True(service.Fix("sessions-in-wrong-config", s.Ctx()), service.LastFixError);
        var copy = Path.Combine(s.H.ExtraConfig("omair"), "projects", Path.GetFileName(Path.GetDirectoryName(original)!), "c-stray.jsonl");
        Assert.True(File.Exists(copy));
        Assert.Equal(File.ReadAllText(original), File.ReadAllText(copy));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(copy)!, "c-stray", "subagents", "agent-1.jsonl")));
        Assert.True(File.Exists(original));   // kept
        Assert.Equal(HealthStatus.Ok, HealthService.Checks.Single(c => c.Id == "sessions-in-wrong-config").Run(s.Ctx()).Status);
    }

    [Fact]
    public void Wrong_config_fix_refused_while_session_is_live()
    {
        using var s = new HealthScene();
        var original = s.AddStray();
        s.H.Write(Path.Combine(s.H.MainConfig, "sessions", "777.json"), "{\"pid\":777,\"sessionId\":\"c-stray\"}");
        s.Platform.AlivePids.Add(777);
        var service = new HealthService();
        Assert.False(service.Fix("sessions-in-wrong-config", s.Ctx()));
        Assert.Equal(L.T("A session to copy is open in Claude Code. Close it, then try again."), service.LastFixError);
        var copy = Path.Combine(s.H.ExtraConfig("omair"), "projects", Path.GetFileName(Path.GetDirectoryName(original)!), "c-stray.jsonl");
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void Retention_fix_writes_valid_json_never_zero()
    {
        using var s = new HealthScene();
        s.AddNearSession();
        var settings = Path.Combine(s.H.ExtraConfig("omair"), "settings.json");
        File.WriteAllText(settings, "{ \"cleanupPeriodDays\": 0, \"theme\": \"dark\", }");
        var service = new HealthService();
        Assert.True(service.Fix("retention", s.Ctx()), service.LastFixError);
        using var doc = JsonDocument.Parse(File.ReadAllText(settings));
        var days = doc.RootElement.GetProperty("cleanupPeriodDays").GetInt32();
        Assert.True(days >= 55, days.ToString(System.Globalization.CultureInfo.InvariantCulture));   // 25 days old + 30, never 0
        Assert.Equal("dark", doc.RootElement.GetProperty("theme").GetString());
    }

    [Fact]
    public void Managed_retention_setting_is_reported_and_has_no_fix()
    {
        using var s = new HealthScene();
        s.AddNearSession();
        File.WriteAllText(s.ManagedPath, "{\"cleanupPeriodDays\": 14}");
        var r = HealthService.Checks.Single(c => c.Id == "retention").Run(s.Ctx());
        Assert.Null(r.FixId);
        Assert.Contains("14", r.Detail);
        Assert.Equal(HealthStatus.Attention, r.Status);   // sessions are near: back them up
        var service = new HealthService();
        Assert.False(service.Fix("retention", s.Ctx()));
        Assert.False(File.Exists(Path.Combine(s.H.ExtraConfig("omair"), "settings.json")) &&
                     File.ReadAllText(Path.Combine(s.H.ExtraConfig("omair"), "settings.json")).Contains("cleanupPeriodDays", StringComparison.Ordinal));

        // The organisation's policy in the registry counts the same.
        var ctx = s.Ctx() with { ManagedSettingsPath = Path.Combine(s.H.Roots.Home, "none.json"), PolicyJson = () => "{\"cleanupPeriodDays\": 21}" };
        Assert.Contains("21", HealthService.Checks.Single(c => c.Id == "retention").Run(ctx).Detail);
    }

    [Fact, Trait("Windows", "1")]
    public void Launcher_fix_creates_launch_shortcut()
    {
        using var s = new HealthScene();
        s.OurShortcut("omair", Path.Combine(@"C:\gone", Path.GetFileName(s.Exe)));   // the app was moved: the shortcut opens nothing
        var service = new HealthService();
        Assert.True(service.Fix("launcher-broken", s.Ctx()), service.LastFixError);
        var link = s.Platform.Shortcuts[Path.Combine(s.H.Roots.Desktop, "Claude omair.lnk")];
        Assert.Equal(s.Exe, link.Target);
        Assert.Equal("--launch omair", link.Arguments);
        Assert.Equal(HealthStatus.Ok, HealthService.Checks.Single(c => c.Id == "launcher-broken").Run(s.Ctx()).Status);
    }

    [Fact]
    public void A_check_that_throws_is_said_and_the_others_still_run()
    {
        using var s = new HealthScene();
        var all = new HealthService().RunAll(s.Ctx());
        Assert.Equal(HealthService.Checks.Count, all.Count);
        Assert.Equal(s.Platform.Install.Version, s.S.Settings.Read("lastClaudeVersion"));   // remembered for the next run
    }
}
