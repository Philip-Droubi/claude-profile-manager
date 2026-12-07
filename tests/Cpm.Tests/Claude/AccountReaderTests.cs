// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class AccountReaderTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private Profile P(string id) =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile))
            .Discover().Profiles.Single(p => p.Id == id);

    [Fact]
    public void Reads_email_and_org_only()
    {
        var main = AccountReader.Read(P("main"));
        Assert.Equal("alex@example.com", main.Email);
        Assert.Equal("Acme", main.OrgName);
        Assert.Equal("main-account-0001", main.AccountId);
        Assert.Equal(AccountSource.CodeConfig, main.Source);
        var omair = AccountReader.Read(P("omair"));
        Assert.Equal("omair@example.com", omair.Email);
    }

    [Fact]
    public void Never_returns_token_text()
    {
        foreach (var id in new[] { "main", "omair", "philip" })
        {
            var s = JsonSerializer.Serialize(AccountReader.Read(P(id)));
            Assert.DoesNotContain("sk-ant-", s);
            Assert.DoesNotContain("djEw", s);
            Assert.DoesNotContain("FAKE", s);
        }
    }

    [Fact]
    public void Falls_back_to_desktop_account_id_when_no_code_config()
    {
        h.AddExtraProfile("dora", signedIn: true, withConfig: false);
        var a = AccountReader.Read(P("dora"));
        Assert.Equal(AccountSource.DesktopConfig, a.Source);
        Assert.Equal("dora-account-0001", a.AccountId);
        Assert.Null(a.Email);
    }

    [Fact]
    public void Not_signed_in_gives_None()
    {
        Assert.Equal(AccountSource.None, AccountReader.Read(P("philip")).Source);
    }

    [Fact]
    public void Broken_json_gives_None_not_exception()
    {
        var cfg = Path.Combine(h.Roots.Home, ".claude-broken");
        h.Write(Path.Combine(cfg, ".claude.json"), "{\"oauthAccount\": {\"emailAddress\": ");
        var p = new Profile("broken", "broken", ProfileKind.CodeOnly,
            new ProfileLocation(null, cfg, Path.Combine(cfg, ".claude.json"), Array.Empty<string>(), false),
            Array.Empty<LauncherRef>(), Array.Empty<string>(), null);
        Assert.Equal(AccountSource.None, AccountReader.Read(p).Source);
    }
}
