// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.App.Cli;
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.App;

public class ListCommandTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover();

    [Fact]
    public void List_json_has_no_emails_by_default()
    {
        var json = ListCommand.Json(Discover(), withAccount: false);
        Assert.DoesNotContain("@", json);
        Assert.DoesNotContain(FakeHome.FakeApiKey, json);
        using var doc = JsonDocument.Parse(json);
        var ids = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Equal(new[] { "main", "omair", "philip" }, ids);
        var omair = doc.RootElement[1];
        Assert.Equal("extra", omair.GetProperty("kind").GetString());
        Assert.Equal(h.ExtraDesktopData("omair"), omair.GetProperty("desktopData").GetString());
        Assert.False(omair.TryGetProperty("email", out _));
    }

    [Fact]
    public void List_json_with_account_adds_email_and_org()
    {
        var json = ListCommand.Json(Discover(), withAccount: true);
        using var doc = JsonDocument.Parse(json);
        Assert.Contains("@", doc.RootElement[1].GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, doc.RootElement[2].GetProperty("email").ValueKind);   // philip is not signed in
        Assert.DoesNotContain(FakeHome.FakeApiKey, json);
    }

    [Fact]
    public void List_text_has_one_line_per_profile()
    {
        var lines = ListCommand.Text(Discover()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("main", lines[0]);
    }
}
