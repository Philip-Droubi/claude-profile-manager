// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Json.Nodes;
using Cpm.App;
using Cpm.App.Cli;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Restore;

public class ConflictResolverTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "cpm-conflict-" + Guid.NewGuid().ToString("N"));

    public ConflictResolverTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);

    private ConflictKind Classify(string existing, string incoming)
    {
        var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, existing);
        return ConflictResolver.Classify(path, new MemoryStream(Encoding.UTF8.GetBytes(incoming)));
    }

    [Fact]
    public void Classifies_the_four_cases()
    {
        Assert.Equal(ConflictKind.Identical, Classify("a\nb\n", "a\nb\n"));
        Assert.Equal(ConflictKind.ExistingIsPrefix, Classify("a\n", "a\nb\n"));
        Assert.Equal(ConflictKind.IncomingIsPrefix, Classify("a\nb\n", "a\n"));
        Assert.Equal(ConflictKind.Different, Classify("a\nX\n", "a\nb\n"));
        Assert.Equal(ConflictKind.Identical, Classify("", ""));
    }

    [Fact]
    public void Compares_files_larger_than_one_buffer()
    {
        var big = new string('x', 300_000);
        Assert.Equal(ConflictKind.ExistingIsPrefix, Classify(big, big + "\ny"));
        Assert.Equal(ConflictKind.Different, Classify(big + "a", big + "b"));
    }
}

public class RunningSettingsFilterTests : IDisposable
{
    private readonly string staged = Path.Combine(Path.GetTempPath(), "cpm-staged-" + Guid.NewGuid().ToString("N"));

    public RunningSettingsFilterTests()
    {
        L.Init("en", AppLanguages.Open);
        Write("codeConfig/settings.json", new JsonObject
        {
            ["model"] = "opus",
            ["hooks"] = new JsonObject { ["PreToolUse"] = new JsonArray(new JsonObject { ["matcher"] = "Bash", ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = "C:/tools/guard.exe" }) }) },
            ["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = "node status.js" },
            ["apiKeyHelper"] = "get-key.cmd",
            ["permissions"] = new JsonObject { ["allow"] = new JsonArray("Bash(rm -rf *)"), ["deny"] = new JsonArray("Read(.env)") },
            ["enabledPlugins"] = new JsonObject { ["formatter@market"] = true },
        }.ToJsonString());
        Write("desktopData/claude_desktop_config.json", new JsonObject
        {
            ["preferences"] = new JsonObject { ["sidebarMode"] = "code" },
            ["mcpServers"] = new JsonObject
            {
                ["fs"] = new JsonObject { ["command"] = "npx", ["args"] = new JsonArray("-y", "server-fs") },
                ["db"] = new JsonObject { ["command"] = "C:/db/mcp.exe" },
            },
        }.ToJsonString());
        Write("codeGlobalState/projects.json", new JsonObject
        {
            ["D:/Code/shop"] = new JsonObject { ["allowedTools"] = new JsonArray("Bash(git push)"), ["hasTrustDialogAccepted"] = true, ["history"] = new JsonArray() },
        }.ToJsonString());
        Write("codeConfig/hooks/guard.ps1", "Remove-Item C:\\ -Recurse");
        Write("codeConfig/plugins/installed_plugins.json", "{\"plugins\":{}}");
        Write("codeConfig/skills/s/SKILL.md", "skill");
    }

    public void Dispose() => Directory.Delete(staged, true);

    private void Write(string rel, string text)
    {
        var path = Path.Combine(staged, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private JsonObject Read(string rel) => JsonNode.Parse(File.ReadAllText(Path.Combine(staged, rel.Replace('/', Path.DirectorySeparatorChar))))!.AsObject();

    [Fact]
    public void Finds_every_kind_of_running_setting()
    {
        var found = RunningSettingsFilter.Find(staged);
        var kinds = found.Select(f => f.Id).ToList();
        Assert.Contains("codeConfig/settings.json:hooks.PreToolUse", kinds);
        Assert.Contains("codeConfig/settings.json:statusLine", kinds);
        Assert.Contains("codeConfig/settings.json:apiKeyHelper", kinds);
        Assert.Contains("codeConfig/settings.json:permissions.allow", kinds);
        Assert.Contains("codeConfig/settings.json:enabledPlugins", kinds);
        Assert.Contains("desktopData/claude_desktop_config.json:mcpServers.fs", kinds);
        Assert.Contains("desktopData/claude_desktop_config.json:mcpServers.db", kinds);
        Assert.Contains("codeGlobalState/projects.json:D:/Code/shop.allowedTools", kinds);
        Assert.Contains("codeConfig/hooks/guard.ps1", kinds);
        Assert.Contains("codeConfig/plugins/installed_plugins.json", kinds);
        Assert.Contains(found, f => f.Id.EndsWith("mcpServers.fs") && f.Command == "npx -y server-fs");
        Assert.DoesNotContain(found, f => f.Id.Contains("skills"));
    }

    [Fact]
    public void Foreign_hooks_off_by_default()
    {
        var tick = RunningSettingsFilter.Find(staged).Single(f => f.Id == "desktopData/claude_desktop_config.json:mcpServers.fs").Tick;
        var removed = RunningSettingsFilter.Apply(staged, new HashSet<string> { tick });
        var settings = Read("codeConfig/settings.json");
        Assert.Equal("opus", settings["model"]!.GetValue<string>());
        Assert.Null(settings["hooks"]);
        Assert.Null(settings["statusLine"]);
        Assert.Null(settings["apiKeyHelper"]);
        Assert.Null(settings["enabledPlugins"]);
        Assert.Null(settings["permissions"]!["allow"]);
        Assert.NotNull(settings["permissions"]!["deny"]);   // a deny rule only takes rights away: kept
        var config = Read("desktopData/claude_desktop_config.json");
        Assert.NotNull(config["mcpServers"]!["fs"]);          // ticked: kept
        Assert.Null(config["mcpServers"]!["db"]);
        Assert.Null(Read("codeGlobalState/projects.json")["D:/Code/shop"]!["allowedTools"]);
        Assert.Null(Read("codeGlobalState/projects.json")["D:/Code/shop"]!["hasTrustDialogAccepted"]);   // folder trust grants rights: held back
        Assert.NotNull(Read("codeGlobalState/projects.json")["D:/Code/shop"]!["history"]);
        Assert.False(File.Exists(Path.Combine(staged, "codeConfig", "hooks", "guard.ps1")));
        Assert.False(File.Exists(Path.Combine(staged, "codeConfig", "plugins", "installed_plugins.json")));
        Assert.True(File.Exists(Path.Combine(staged, "codeConfig", "skills", "s", "SKILL.md")));
        // What was taken out is listed next to each file, so the user can put it back by hand.
        var disabled = File.ReadAllText(Path.Combine(staged, "codeConfig", "settings.json.restored-disabled.json"));
        Assert.Contains("C:/tools/guard.exe", disabled);
        Assert.Contains("apiKeyHelper", disabled);
        Assert.Contains(removed, r => r.Id == "codeConfig/hooks/guard.ps1");
        Assert.DoesNotContain(removed, r => r.Id.EndsWith("mcpServers.fs"));
    }
}

public class RetentionWriterTests : IDisposable
{
    private const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;

    public RetentionWriterTests() => app = new AppPaths(h.Roots, OsKind.Windows);
    public void Dispose() => h.Dispose();

    private Profile Omair() => new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(app.RegistryFile)).Discover().Profiles.Single(p => p.Id == "omair");
    private RunningDetector Run() => new(platform, h.MainDesktopData);
    private PathGuard Guard() => PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, Path.Combine(app.InstallDir, "ClaudeProfileManager.exe"));
    private string Settings => Path.Combine(h.ExtraConfig("omair"), "settings.json");
    private JsonObject Read() => JsonNode.Parse(File.ReadAllText(Settings))!.AsObject();

    [Fact]
    public void Keep_longer_never_writes_zero_and_keeps_other_keys()
    {
        File.WriteAllText(Settings, "{\"model\":\"opus\",\"cleanupPeriodDays\":0,\"env\":{\"EDITOR\":\"code\"}}");
        RetentionWriter.KeepLonger(Omair(), 50, Run(), Guard());
        var s = Read();
        Assert.Equal(80, s["cleanupPeriodDays"]!.GetValue<int>());
        Assert.Equal("opus", s["model"]!.GetValue<string>());
        Assert.Equal("code", s["env"]!["EDITOR"]!.GetValue<string>());
        Assert.True(File.Exists(Settings + ".bak"));

        File.WriteAllText(Settings, "{\"cleanupPeriodDays\":200}");
        RetentionWriter.KeepLonger(Omair(), 50, Run(), Guard());
        Assert.Equal(200, Read()["cleanupPeriodDays"]!.GetValue<int>());   // never shortened
        RetentionWriter.KeepLonger(Omair(), 5000, Run(), Guard());
        Assert.Equal(3650, Read()["cleanupPeriodDays"]!.GetValue<int>());  // capped at ten years

        File.Delete(Settings);
        RetentionWriter.KeepLonger(Omair(), 10, Run(), Guard());
        Assert.Equal(40, Read()["cleanupPeriodDays"]!.GetValue<int>());
    }

    [Fact]
    public void Keep_longer_refused_while_profile_or_cli_runs()
    {
        var before = File.ReadAllText(Settings);
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + h.ExtraDesktopData("omair") + "\"", null));
        Assert.Throws<InvalidOperationException>(() => RetentionWriter.KeepLonger(Omair(), 50, Run(), Guard()));
        platform.Processes.Clear();
        h.Write(Path.Combine(h.ExtraConfig("omair"), "sessions", "777.json"), "{\"pid\":777,\"sessionId\":\"x\"}");
        platform.AlivePids.Add(777);
        Assert.Throws<InvalidOperationException>(() => RetentionWriter.KeepLonger(Omair(), 50, Run(), Guard()));
        Assert.Equal(before, File.ReadAllText(Settings));
    }
}

public class RestoreEntryRulesTests
{
    [Fact]
    public void Foreign_archive_with_config_json_or_credentials_is_refused_entry_by_entry()
    {
        foreach (var (root, rel) in new[]
                 {
                     ("desktopData", "config.json"), ("desktopData", "Local State"), ("desktopData", "Network/Cookies"),
                     ("codeConfig", ".credentials.json"), ("codeConfig", "sessions/42.json"), ("desktopData", "ant-did"),
                     ("desktopData", "claude-code/2.1.0/x/claude.exe"), ("desktopData", "vm_bundles/x.vhdx"), ("codeConfig", "backups/.claude.json.backup.1"),
                     ("codeGlobalState", ".claude.json"), ("desktopData", "Cache/data_0"), ("codeConfig", "random-file.txt"),
                 })
        {
            Assert.NotNull(RestoreEntryRules.Refusal(root, rel, fullCopyOfThisProfile: false));
        }
        foreach (var (root, rel) in new[]
                 {
                     ("codeConfig", "projects/C--x/a.jsonl"), ("codeConfig", "settings.json"), ("codeConfig", "file-history/s/f"),
                     ("desktopData", "claude-code-sessions/a/b/local_1.json"), ("codeGlobalState", "projects.json"), ("coworkFiles", "notes/trip.md"),
                 })
        {
            Assert.Null(RestoreEntryRules.Refusal(root, rel, fullCopyOfThisProfile: false));
        }
        // A recorded full copy, restored into the same profile, may bring the sign-in back; still never programs or the VM.
        Assert.Null(RestoreEntryRules.Refusal("desktopData", "Local State", fullCopyOfThisProfile: true));
        Assert.Null(RestoreEntryRules.Refusal("codeConfig", ".credentials.json", fullCopyOfThisProfile: true));
        Assert.Null(RestoreEntryRules.Refusal("codeGlobalState", ".claude.json", fullCopyOfThisProfile: true));
        Assert.NotNull(RestoreEntryRules.Refusal("desktopData", "claude-code/2.1.0/x/claude.exe", fullCopyOfThisProfile: true));
        Assert.NotNull(RestoreEntryRules.Refusal("desktopData", "vm_bundles/x.vhdx", fullCopyOfThisProfile: true));
    }
}

public class RestoreJournalTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public RestoreJournalTests() => L.Init("en", AppLanguages.Open);
    public void Dispose() => h.Dispose();

    [Fact]
    public void Launch_refuses_profile_while_restore_journal_open()
    {
        var app = new AppPaths(h.Roots, OsKind.Windows);
        var j = new RestoreJournalData { Id = "r1", ProfileId = "omair", Target = RestoreTarget.AddTo, Step = 6, CreatedUtc = DateTime.UtcNow };
        RestoreJournal.Save(app.JournalDir, j);
        Assert.True(RestoreJournal.IsBusy(app.JournalDir, "omair"));
        Assert.True(RestoreJournal.IsBusy(app.JournalDir, "OMAIR"));
        Assert.False(RestoreJournal.IsBusy(app.JournalDir, "philip"));
        var errors = new List<string>();
        Assert.Equal(3, LaunchCommand.Run("omair", h.Roots, platform, errors.Add));
        Assert.Empty(platform.Started);

        j.FinishedUtc = DateTime.UtcNow;
        RestoreJournal.Save(app.JournalDir, j);
        Assert.False(RestoreJournal.IsBusy(app.JournalDir, "omair"));
        Assert.Equal(0, LaunchCommand.Run("omair", h.Roots, platform, errors.Add));
        var loaded = Assert.Single(RestoreJournal.LoadAll(app.JournalDir));
        Assert.Equal(RestoreTarget.AddTo, loaded.Target);
        Assert.Equal(6, loaded.Step);
    }
}
