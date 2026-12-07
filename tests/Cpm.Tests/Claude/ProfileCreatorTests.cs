// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json.Nodes;
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class ProfileCreatorTests : IDisposable
{
    private sealed class FakeIcons : IIconMaker
    {
        private readonly string _dir;
        public FakeIcons(string dir) => _dir = dir;
        public List<(string Id, string Name, string Color)> Made { get; } = new();

        public string Make(string id, string displayName, string colorHex)
        {
            Made.Add((id, displayName, colorHex));
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, id + ".ico");
            File.WriteAllText(path, "icon");
            return path;
        }
    }

    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly AppPaths app;
    private readonly ProfileRegistry reg;
    private readonly FakeIcons icons;
    private readonly string appExe;

    public ProfileCreatorTests()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        reg = new ProfileRegistry(app.RegistryFile);
        icons = new FakeIcons(app.IconsDir);
        appExe = Path.Combine(app.InstallDir, "ClaudeProfileManager.exe");
    }

    public void Dispose() => h.Dispose();

    private ProfileCreator Creator() => new(h.Roots, platform, reg,
        PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, appExe, l => platform.ReadShortcut(l)?.Target),
        icons, appExe);

    private DiscoveryResult Current() => new ProfileDiscovery(h.Roots, platform, reg).Discover();

    private static CreateOptions Opts(string name = "Client A", string? copyFrom = null) => new(name, "#7C3AED", true, true, copyFrom);

    private string Data(string slug) => Path.Combine(h.Roots.RoamingAppData, "Claude-" + slug);
    private string Logs(string slug) => Path.Combine(h.Roots.LocalAppData, "Claude-" + slug, "logs");
    private string Config(string slug) => Path.Combine(h.Roots.Home, ".claude-" + slug);

    [Fact]
    public void Create_pre_creates_three_real_folders()
    {
        var p = Creator().Create(Opts(), Current());
        Assert.Equal("client-a", p.Id);
        Assert.Equal("Client A", p.DisplayName);
        Assert.Equal(ProfileKind.Extra, p.Kind);
        Assert.True(Directory.Exists(Data("client-a")));
        Assert.True(Directory.Exists(Logs("client-a")));
        Assert.True(Directory.Exists(Config("client-a")));
        Assert.Equal(Data("client-a"), p.Paths.DesktopData);
        Assert.Equal(Config("client-a"), p.Paths.CodeConfig);

        var saved = reg.Find("client-a");
        Assert.NotNull(saved);
        Assert.Equal("#7C3AED", saved!.Color);
        Assert.Equal(("client-a", "Client A", "#7C3AED"), Assert.Single(icons.Made));
        var desk = platform.Shortcuts[Path.Combine(h.Roots.Desktop, "Claude Client A.lnk")];
        Assert.Equal("--launch client-a", desk.Arguments);
        Assert.True(platform.Shortcuts.ContainsKey(Path.Combine(h.Roots.StartMenuPrograms, "Claude Profiles", "Claude Client A.lnk")));

        // The new profile is found by the next discovery.
        Assert.Contains(Current().Profiles, x => x.Id == "client-a");
    }

    [Fact]
    public void Create_without_shortcuts_makes_none()
    {
        Creator().Create(new CreateOptions("Quiet", "#2563EB", false, false, null), Current());
        Assert.Empty(platform.Shortcuts);
    }

    [Fact]
    public void Create_reuses_existing_folder_without_emptying_it()
    {
        h.Write(Path.Combine(Config("client-a"), "keep.txt"), "mine");
        Creator().Create(Opts(), Current());
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Config("client-a"), "keep.txt")));
    }

    [Fact]
    public void Create_refuses_an_existing_profile_name()
    {
        Assert.Throws<ProfileExistsException>(() => Creator().Create(Opts("omair"), Current()));
        Assert.Throws<ProfileExistsException>(() => Creator().Create(Opts("Omair"), Current()));
        Assert.Throws<ArgumentException>(() => Creator().Create(Opts("Data"), Current()));
        Assert.Throws<ArgumentException>(() => Creator().Create(Opts("bad!name"), Current()));
    }

    [Fact]
    public void Create_refuses_when_virtualized_twin_exists()
    {
        // A leftover twin without profile files is not listed as a profile, but still blocks the name.
        h.AddVirtualized("Roaming", "Claude-client-a/Cache/data_0");
        Assert.DoesNotContain(Current().Profiles, p => p.Id == "client-a");
        Assert.Throws<VirtualizedTwinException>(() => Creator().Create(Opts(), Current()));
        Assert.False(Directory.Exists(Data("client-a")));
        Assert.Null(reg.Find("client-a"));
    }

    [Fact]
    public void A_twin_with_profile_files_is_listed_so_the_name_already_exists()
    {
        h.AddVirtualized("Roaming", "Claude-client-a/Local State");
        Assert.Throws<ProfileExistsException>(() => Creator().Create(Opts(), Current()));
        Assert.False(Directory.Exists(Data("client-a")));
    }

    [Fact]
    public void Create_undoes_and_stops_when_a_twin_appears_after_mkdir()
    {
        var twin = Path.Combine(h.LocalCache("Roaming"), "Claude-client-a");
        platform.OnCreateDirectory = path =>
        {
            if (string.Equals(path, Data("client-a"), StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(twin);
        };
        Assert.Throws<InsideClaudeViewException>(() => Creator().Create(Opts(), Current()));
        Assert.False(Directory.Exists(Data("client-a")));
        Assert.False(Directory.Exists(Path.Combine(h.Roots.LocalAppData, "Claude-client-a")));
        Assert.False(Directory.Exists(Config("client-a")));
        Assert.Null(reg.Find("client-a"));
        Assert.Empty(platform.Shortcuts);
        Assert.Empty(icons.Made);
    }

    [Fact]
    public void Copy_settings_never_copies_credentials_or_history()
    {
        h.Write(Path.Combine(h.MainConfig, "agents", "reviewer.md"), "agent");
        h.Write(Path.Combine(h.MainConfig, "commands", "ship.md"), "command");
        h.Write(Path.Combine(h.MainConfig, "projects", "C--x", "a.jsonl"), "{}");
        h.Write(Path.Combine(h.MainConfig, "file-history", "a", "b"), "x");
        h.Write(Path.Combine(h.MainConfig, ".claude.json"), "{\"oauthAccount\":{}}");

        Creator().Create(Opts(copyFrom: "main"), Current());
        var to = Config("client-a");
        Assert.True(File.Exists(Path.Combine(to, "settings.json")));
        Assert.True(File.Exists(Path.Combine(to, "CLAUDE.md")));
        Assert.True(File.Exists(Path.Combine(to, "skills", "my-skill", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(to, "agents", "reviewer.md")));
        Assert.True(File.Exists(Path.Combine(to, "commands", "ship.md")));
        foreach (var never in new[] { ".credentials.json", ".claude.json", "projects", "sessions", "file-history", "shell-snapshots", "backups" })
            Assert.False(File.Exists(Path.Combine(to, never)) || Directory.Exists(Path.Combine(to, never)), never);
        foreach (var file in Directory.GetFiles(to, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain(FakeHome.FakeApiKey, text);
            Assert.DoesNotContain(FakeHome.FakeRefreshToken, text);
        }
    }

    [Fact]
    public void Copy_settings_drops_credential_keys_and_lists_them()
    {
        var settings = new JsonObject
        {
            ["model"] = "opus",
            ["apiKeyHelper"] = "get-key.sh",
            ["awsAuthRefresh"] = "aws sso login",
            ["permissions"] = new JsonObject { ["allow"] = new JsonArray("Bash(git status)") },
            ["env"] = new JsonObject
            {
                ["ANTHROPIC_API_KEY"] = FakeHome.FakeApiKey,
                ["ANTHROPIC_AUTH_TOKEN"] = FakeHome.FakeRefreshToken,
                ["AWS_SECRET_ACCESS_KEY"] = "aws-secret",
                ["AZURE_CLIENT_SECRET"] = "azure-secret",
                ["GOOGLE_APPLICATION_CREDENTIALS"] = "C:/keys/gcp.json",
                ["EDITOR"] = "code",
            },
        };
        h.Write(Path.Combine(h.MainConfig, "settings.json"), settings.ToJsonString());

        var creator = Creator();
        creator.Create(Opts(copyFrom: "main"), Current());
        var copied = JsonNode.Parse(File.ReadAllText(Path.Combine(Config("client-a"), "settings.json")))!.AsObject();
        Assert.Equal("opus", copied["model"]!.GetValue<string>());
        Assert.NotNull(copied["permissions"]);
        Assert.Null(copied["apiKeyHelper"]);
        Assert.Null(copied["awsAuthRefresh"]);
        var env = copied["env"]!.AsObject();
        Assert.Equal(new[] { "EDITOR" }, env.Select(kv => kv.Key));

        Assert.Equal(
            new[] { "apiKeyHelper", "awsAuthRefresh", "env.ANTHROPIC_API_KEY", "env.ANTHROPIC_AUTH_TOKEN", "env.AWS_SECRET_ACCESS_KEY",
                "env.AZURE_CLIENT_SECRET", "env.GOOGLE_APPLICATION_CREDENTIALS" },
            creator.LeftOut.OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(creator.LeftOut, x => Assert.DoesNotContain("secret", x));   // names only, never values
    }
}
