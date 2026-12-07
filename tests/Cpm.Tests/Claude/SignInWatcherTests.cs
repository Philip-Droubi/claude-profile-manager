// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json.Nodes;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Claude;

public class SignInWatcherTests : IDisposable
{
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();
    private readonly SignInWatcher watcher = new(TimeSpan.FromMilliseconds(20));

    public void Dispose() => h.Dispose();

    private DiscoveryResult Discover() =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover();

    private void SignInDesktop(string data, string accountId)
    {
        var path = Path.Combine(data, "config.json");
        var o = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        o["lastKnownAccountUuid"] = accountId;
        File.WriteAllText(path, o.ToJsonString());
    }

    [Fact]
    public async Task Watcher_reports_signed_in_when_account_appears()
    {
        var d = Discover();
        var philip = d.Profiles.Single(p => p.Id == "philip");
        var others = d.Profiles.Where(p => p.Id != "philip").ToList();
        var wait = watcher.WaitAsync(philip, others, TimeSpan.FromSeconds(10), new CancelFlag());
        await Task.Delay(80, TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);
        h.AddOauthAccount(h.ExtraGlobalState("philip"), "philip@example.com", "Org P", "philip-account-new", "org-p");
        var (outcome, account) = await wait;
        Assert.Equal(SignInOutcome.SignedIn, outcome);
        Assert.Equal("philip@example.com", account!.Email);
    }

    [Fact]
    public async Task Watcher_sees_the_desktop_sign_in_too()
    {
        var d = Discover();
        var philip = d.Profiles.Single(p => p.Id == "philip");
        var wait = watcher.WaitAsync(philip, Array.Empty<Profile>(), TimeSpan.FromSeconds(10), new CancelFlag());
        await Task.Delay(50, TestContext.Current.CancellationToken);
        SignInDesktop(h.ExtraDesktopData("philip"), "philip-desktop-account");
        var (outcome, account) = await wait;
        Assert.Equal(SignInOutcome.SignedIn, outcome);
        Assert.Equal("philip-desktop-account", account!.AccountId);
    }

    [Fact]
    public async Task Watcher_warns_same_account_as_other_profile()
    {
        var d = Discover();
        var philip = d.Profiles.Single(p => p.Id == "philip");
        var others = d.Profiles.Where(p => p.Id != "philip").ToList();
        var wait = watcher.WaitAsync(philip, others, TimeSpan.FromSeconds(10), new CancelFlag());
        await Task.Delay(50, TestContext.Current.CancellationToken);
        // omair's account: the same Claude account signed in twice.
        h.AddOauthAccount(h.ExtraGlobalState("philip"), "omair@example.com", "Org omair", "omair-account-0001", "omair-org-0001");
        var (outcome, account) = await wait;
        Assert.Equal(SignInOutcome.SameAccountAsOther, outcome);
        Assert.Equal("omair-account-0001", account!.AccountId);
    }

    [Fact]
    public async Task Watcher_times_out()
    {
        var philip = Discover().Profiles.Single(p => p.Id == "philip");
        var (outcome, account) = await watcher.WaitAsync(philip, Array.Empty<Profile>(), TimeSpan.FromMilliseconds(150), new CancelFlag());
        Assert.Equal(SignInOutcome.TimedOut, outcome);
        Assert.Null(account);
    }

    [Fact]
    public async Task Watcher_stops_when_cancelled()
    {
        var philip = Discover().Profiles.Single(p => p.Id == "philip");
        var flag = new CancelFlag();
        var wait = watcher.WaitAsync(philip, Array.Empty<Profile>(), TimeSpan.FromSeconds(10), flag);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        flag.Set();
        Assert.Equal(SignInOutcome.Cancelled, (await wait).Item1);
    }
}
