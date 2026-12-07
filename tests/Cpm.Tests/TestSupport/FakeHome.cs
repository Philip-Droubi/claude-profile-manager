// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cpm.Core.Paths;

namespace Cpm.Tests.TestSupport;

/// <summary>
/// A fake user profile in a temp folder, laid out like this PC's real one (research/1 and research/7). Secret-looking
/// values are fake but shaped like the real ones, so tests can prove the app never reads, logs or copies them.
/// The user folder name has a space ("Test User") so every path test covers that case.
/// </summary>
public sealed class FakeHome : IDisposable
{
    public const string FakeOauthToken = "djEwFAKE-oauth-token-cache-value";
    public const string FakeApiKey = "sk-ant-api03-FAKE-key-value";
    public const string FakeRefreshToken = "FAKE-refreshToken-value";

    private readonly string _base;

    public UserRoots Roots { get; }
    public OsKind Os { get; }
    public string PackageFamily => "Claude_pzs8sxrjxfjjc";
    public string DataFolderName => "claude_pzs8sxrjxfjjc";
    public string MainDesktopData { get; private set; } = "";
    public string MainConfig => Path.Combine(Roots.Home, ".claude");
    public string MainGlobalState => Path.Combine(Roots.Home, ".claude.json");

    private FakeHome(string baseDir, OsKind os)
    {
        _base = baseDir;
        Os = os;
        Roots = UserRoots.Sandbox(baseDir, os);
    }

    /// <summary>A fake home in a given folder (golden samples use a neutral path that holds nothing personal).</summary>
    public static FakeHome At(string baseDir, string userName, OsKind os = OsKind.Windows) => new(Path.Combine(baseDir, userName), os);

    public static FakeHome Create(string userName = "Test User", OsKind os = OsKind.Windows)
    {
        var dir = Path.Combine(Path.GetTempPath(), "cpm-fake-" + Guid.NewGuid().ToString("N")[..10], userName);
        return new FakeHome(dir, os);
    }

    // ------------------------------------------------------------------ locations

    public string LocalCache(string localOrRoaming) =>
        Path.Combine(Roots.LocalAppData, "Packages", PackageFamily, "LocalCache", localOrRoaming);

    public string ExtraDesktopData(string slug) => Path.Combine(Roots.RoamingAppData, "Claude-" + slug);
    public string ExtraConfig(string slug) => Path.Combine(Roots.Home, ".claude-" + slug);
    public string ExtraGlobalState(string slug) => Path.Combine(ExtraConfig(slug), ".claude.json");

    // ------------------------------------------------------------------ builders

    public FakeHome AddMainClaudeData(string layout = "ClaudeData", bool signedIn = true)
    {
        switch (layout)
        {
            case "ClaudeData":
                MainDesktopData = Path.Combine(Roots.LocalAppData, "Claude-Data", DataFolderName);
                // %APPDATA%\Claude keeps only the marker left by Claude's own move (research/1 F1).
                Write(Path.Combine(Roots.RoamingAppData, "Claude", ".user-data-left." + DataFolderName),
                    "{\"v\":1,\"kind\":\"moved\",\"realPath\":\"moved\"}");
                Write(Path.Combine(Roots.LocalAppData, "Claude-Data", "README.txt"), "Do not delete, move or rename this folder.");
                break;
            case "AppDataRoaming":
                MainDesktopData = Path.Combine(Roots.RoamingAppData, "Claude");
                break;
            case "Virtualized":
                MainDesktopData = Path.Combine(LocalCache("Roaming"), "Claude");
                break;
            case "None":
                MainDesktopData = "";
                break;
            default:
                throw new ArgumentException("unknown layout " + layout);
        }
        if (MainDesktopData.Length > 0)
        {
            AddDesktopProfileFiles(MainDesktopData, signedIn, "main-account-0001", "2.1.326");
            Write(Path.Combine(MainDesktopData, "vm_bundles", "claudevm.bundle", "rootfs.vhdx"), new string('v', 4096));
            Write(Path.Combine(MainDesktopData, "vm_bundles", "claudevm.bundle", "rootfs.vhdx.zst"), new string('z', 1024));
            Write(Path.Combine(MainDesktopData, "vm_bundles", "claudevm.bundle", "sessiondata.vhdx"), new string('s', 2048));
            Write(Path.Combine(MainDesktopData, "ssh-remote-server-state.json"), "{\"tokens\":{\"a\":\"" + FakeRefreshToken + "\"},\"pendingDaemonUpgrades\":[]}");
            Write(Path.Combine(MainDesktopData, "spaces-present", "acct0001", "org0001", "link-key"), FakeRefreshToken);
            Write(Path.Combine(LocalCache("Local"), "Claude", "logs", "main.log"), "main log line");
        }
        AddConfig(MainConfig, MainGlobalState, signedIn ? "alex@example.com" : null, "Acme", "main-account-0001", "main-org-0001");
        return this;
    }

    public FakeHome AddExtraProfile(string slug, bool signedIn = true, bool withConfig = true, bool logsVirtualized = true)
    {
        var data = ExtraDesktopData(slug);
        var account = slug + "-account-0001";
        AddDesktopProfileFiles(data, signedIn, account, "2.1.326");
        var logs = logsVirtualized
            ? Path.Combine(LocalCache("Local"), "Claude-" + slug, "logs", "main.log")
            : Path.Combine(Roots.LocalAppData, "Claude-" + slug, "logs", "main.log");
        Write(logs, "log line");
        if (withConfig)
        {
            Directory.CreateDirectory(ExtraConfig(slug));
            if (signedIn) AddConfig(ExtraConfig(slug), ExtraGlobalState(slug), slug + "@example.com", "Org " + slug, account, slug + "-org-0001");
        }
        AddVbsLauncher("ClaudeProfileShortcuts", "Launch-Claude-" + slug, data, ExtraConfig(slug));
        return this;
    }

    public FakeHome AddVirtualized(string localOrRoaming, string relPath, long bytes = 1024)
    {
        var path = Path.Combine(LocalCache(localOrRoaming), relPath.Replace('/', Path.DirectorySeparatorChar));
        if (relPath.EndsWith('/')) Directory.CreateDirectory(path);
        else Write(path, new string('x', (int)bytes));
        return this;
    }

    /// <summary>A launcher like the old Add-Claude-Profile.ps1 writes (UTF-16, hidden VBScript).</summary>
    public FakeHome AddVbsLauncher(string folder, string name, string? userDataDir, string? configDir)
    {
        var lines = new List<string>
        {
            "Set shell = CreateObject(\"WScript.Shell\")",
            "Set env = shell.Environment(\"Process\")",
        };
        if (configDir != null) lines.Add("env(\"CLAUDE_CONFIG_DIR\") = \"" + configDir + "\"");
        lines.Add("launcher = \"" + Path.Combine(Roots.LocalAppData, "Microsoft", "WindowsApps", "claude-desktop.exe") + "\"");
        if (userDataDir != null) lines.Add("profile = \"" + userDataDir + "\"");
        lines.Add("command = Chr(34) & launcher & Chr(34) & \" --user-data-dir=\" & Chr(34) & profile & Chr(34)");
        lines.Add("shell.Run command, 1, False");
        var path = Path.Combine(Roots.LocalAppData, folder, name + ".vbs");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n", Encoding.Unicode);
        return this;
    }

    public string AddTranscript(string configDir, string cwd, string sessionId, params string[] jsonLines)
    {
        var path = Path.Combine(configDir, "projects", EncodeFolder(cwd), sessionId + ".jsonl");
        if (jsonLines.Length == 0)
        {
            jsonLines = new[]
            {
                Line(new JsonObject { ["type"] = "user", ["cwd"] = cwd, ["sessionId"] = sessionId, ["entrypoint"] = "claude-desktop",
                    ["timestamp"] = "2026-11-01T10:00:00Z", ["message"] = new JsonObject { ["role"] = "user", ["content"] = "Hello" } }),
                Line(new JsonObject { ["type"] = "assistant", ["cwd"] = cwd, ["sessionId"] = sessionId, ["entrypoint"] = "claude-desktop",
                    ["timestamp"] = "2026-11-01T10:00:05Z", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "Hi" } }),
            };
        }
        Write(path, string.Join("\n", jsonLines) + "\n");
        return path;
    }

    public string AddDesktopRecord(string desktopData, string accountId, string orgId, string localId, string cliSessionId,
        string cwd, string? title = null, DateTime? lastActivity = null)
    {
        var at = (lastActivity ?? new DateTime(2026, 11, 1, 10, 0, 5, DateTimeKind.Utc)).ToUniversalTime();
        var o = new JsonObject
        {
            ["sessionId"] = "local_" + localId,
            ["cliSessionId"] = cliSessionId,
            ["cwd"] = cwd,
            ["originCwd"] = cwd,
            ["createdAt"] = new DateTimeOffset(at.AddMinutes(-30)).ToUnixTimeMilliseconds(),
            ["lastActivityAt"] = new DateTimeOffset(at).ToUnixTimeMilliseconds(),
            ["model"] = "claude-opus-5-5",
            ["isArchived"] = false,
        };
        if (title != null) o["title"] = title;
        var path = Path.Combine(desktopData, "claude-code-sessions", accountId, orgId, "local_" + localId + ".json");
        Write(path, o.ToJsonString());
        return path;
    }

    /// <summary>Writes oauthAccount (e-mail, org, ids) plus fake secrets next to it, as the real file has.</summary>
    public FakeHome AddOauthAccount(string globalStatePath, string email, string org, string accountId, string orgId)
    {
        JsonObject root;
        try { root = File.Exists(globalStatePath) ? (JsonNode.Parse(File.ReadAllText(globalStatePath)) as JsonObject ?? new JsonObject()) : new JsonObject(); }
        catch (JsonException) { root = new JsonObject(); }
        root["oauthAccount"] = new JsonObject
        {
            ["accountUuid"] = accountId,
            ["emailAddress"] = email,
            ["organizationUuid"] = orgId,
            ["organizationName"] = org,
            ["displayName"] = email.Split('@')[0],
            ["billingType"] = "stripe_subscription",
        };
        root["userID"] = "fake-user-id-" + accountId;
        root["machineID"] = "fake-machine-id";
        root["primaryApiKey"] = FakeApiKey;
        root["projects"] ??= new JsonObject { ["C:/React/raf-project"] = new JsonObject { ["hasTrustDialogAccepted"] = true } };
        Write(globalStatePath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return this;
    }

    /// <summary>The layout of the owner's PC on 2026-11-21 (research/1 §0–§6), with fake values.</summary>
    public static FakeHome ThisPc()
    {
        var h = Create();
        h.AddMainClaudeData("ClaudeData", signedIn: true);
        h.AddExtraProfile("omair", signedIn: true, withConfig: true, logsVirtualized: true);
        var omairCode = Path.Combine(h.ExtraDesktopData("omair"), "claude-code");
        Directory.Delete(omairCode, true);
        h.Write(Path.Combine(omairCode, "2.1.309", "9078b9c1d466", "claude.exe"), new string('e', 4096));
        h.Write(Path.Combine(omairCode, "2.1.309", "9078b9c1d466", ".verified"), "ok");
        h.Write(Path.Combine(omairCode, "2.1.321", "download.d0e23af87588.zst.partial"), new string('p', 2048));
        Directory.CreateDirectory(Path.Combine(omairCode, "2.1.321", "d0e23af87588"));
        h.AddExtraProfile("philip", signedIn: false, withConfig: true, logsVirtualized: true);
        h.AddVirtualized("Local", "Claude-Work/logs/main.log");
        h.AddVbsLauncher("ClaudeShortcuts", "Claude-Work", Path.Combine(h.Roots.RoamingAppData, "Claude-Work"), "%USERPROFILE%\\.claude-work");
        h.Write(Path.Combine(h.Roots.Home, ".claude.json.tmp.1816.1c60d9e903e1"), "{\"partial\":true}");
        return h;
    }

    /// <summary>A Mac-shaped home. Task 26 adds the SingletonLock link.</summary>
    public static FakeHome MacShaped()
    {
        var h = Create(os: OsKind.Mac);
        h.MainDesktopData = Path.Combine(h.Roots.RoamingAppData, "Claude");
        h.AddDesktopProfileFiles(h.MainDesktopData, true, "main-account-0001", "2.1.326");
        h.AddConfig(h.MainConfig, h.MainGlobalState, "alex@example.com", "Acme", "main-account-0001", "main-org-0001");
        h.AddDesktopProfileFiles(Path.Combine(h.Roots.RoamingAppData, "Claude-omair"), true, "omair-account-0001", "2.1.326");
        Directory.CreateDirectory(h.ExtraConfig("omair"));
        return h;
    }

    // ------------------------------------------------------------------ helpers

    private void AddDesktopProfileFiles(string data, bool signedIn, string accountId, string codeVersion)
    {
        Write(Path.Combine(data, "Local State"), "{\"os_crypt\":{\"encrypted_key\":\"RFBBUEkFAKE\"}}");
        var config = new JsonObject { ["locale"] = "en-US", ["userThemeMode"] = "system" };
        if (signedIn)
        {
            config["lastKnownAccountUuid"] = accountId;
            config["oauth:tokenCache"] = FakeOauthToken;
            config["oauth:tokenCacheV2"] = FakeOauthToken;
        }
        Write(Path.Combine(data, "config.json"), config.ToJsonString());
        Write(Path.Combine(data, "claude_desktop_config.json"),
            "{\"coworkUserFilesPath\":\"" + JsonEncodedText.Encode(Path.Combine(Roots.Home, "Claude")) + "\",\"preferences\":{\"sidebarMode\":\"code\"}}");
        Write(Path.Combine(data, "Network", "Cookies"), "cookie-db " + FakeOauthToken);
        Write(Path.Combine(data, "Local Storage", "leveldb", "000003.log"), "leveldb");
        Write(Path.Combine(data, "IndexedDB", "https_claude.ai_0.indexeddb.leveldb", "000003.log"), "idb");
        Write(Path.Combine(data, "Cache", "Cache_Data", "data_0"), new string('c', 8192));
        Write(Path.Combine(data, "Code Cache", "js", "index"), new string('j', 4096));
        Write(Path.Combine(data, "GPUCache", "data_1"), new string('g', 2048));
        Write(Path.Combine(data, "Crashpad", "settings.dat"), "crash");
        Write(Path.Combine(data, "ant-did"), "fake-device-id");
        Write(Path.Combine(data, "ant-device-registry.json"), "{\"" + accountId + "\":{}}");
        Write(Path.Combine(data, "claude-code", codeVersion, "a1b2c3d4", "claude.exe"), new string('e', 4096));
        Write(Path.Combine(data, "claude-code", codeVersion, "a1b2c3d4", ".verified"), "ok");
        Write(Path.Combine(data, "git-worktrees.json"), "{\"schemaVersion\":1,\"worktrees\":{}}");
    }

    private void AddConfig(string config, string globalState, string? email, string org, string accountId, string orgId)
    {
        Write(Path.Combine(config, "settings.json"), "{\"skipWorkflowUsageWarning\":true}");
        Write(Path.Combine(config, "CLAUDE.md"), "# Notes");
        Write(Path.Combine(config, "skills", "my-skill", "SKILL.md"), "skill");
        Write(Path.Combine(config, ".credentials.json"), "{\"claudeAiOauth\":{\"accessToken\":\"" + FakeApiKey + "\",\"refreshToken\":\"" + FakeRefreshToken + "\"},\"mcpOAuth\":{}}");
        Write(Path.Combine(config, "shell-snapshots", "snapshot-bash-1.sh"), "echo");
        Write(Path.Combine(config, "telemetry", "1p_failed_events.json"), "{}");
        Write(Path.Combine(config, "sessions", "4242.json"), "{\"pid\":4242,\"sessionId\":\"dead\"}");
        Write(Path.Combine(config, "sessions", "4242.abcdef.key"), FakeRefreshToken);
        if (email != null)
        {
            AddOauthAccount(globalState, email, org, accountId, orgId);
            Write(Path.Combine(config, "backups", ".claude.json.backup.1763700000000"), File.ReadAllText(globalState));
        }
    }

    public static string EncodeFolder(string cwd) => Regex.Replace(cwd, "[^A-Za-z0-9]", "-");

    public static string Line(JsonObject o) => o.ToJsonString();

    public void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    public void Dispose()
    {
        try
        {
            var logs = Path.Combine(Roots.LocalAppData, "ClaudeProfileManager", "logs");
            if (Directory.Exists(logs))
                foreach (var f in Directory.EnumerateFiles(logs, "*", SearchOption.AllDirectories))
                    TestLogSink.Add(File.ReadAllText(f));
        }
        catch (IOException) { }
        var top = Path.GetDirectoryName(_base)!;   // the cpm-fake-<id> folder above the user folder
        for (var attempt = 0; attempt < 5 && Directory.Exists(top); attempt++)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(top, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(top, true);
            }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}

/// <summary>Text of every app log a test wrote, kept after the fake home is deleted (R8 scan in Task 27).</summary>
public static class TestLogSink
{
    private static readonly ConcurrentBag<string> Texts = new();
    public static IReadOnlyList<string> AllLogTexts => Texts.ToArray();
    internal static void Add(string text) => Texts.Add(text);
}
