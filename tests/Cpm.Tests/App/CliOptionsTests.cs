// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Cli;
using Xunit;

namespace Cpm.Tests.App;

public class CliOptionsTests
{
    [Fact]
    public void Cli_parses_every_switch_and_rejects_unknown()
    {
        var o = CliOptions.Parse(new[]
        {
            "--sandbox", @"C:\tmp\s", "--snapshot", @"C:\tmp\a.png", "--tab", "3", "--theme", "dark", "--lang", "ar",
            "--width", "960", "--layoutcheck", "--demo", "--updatefeed", "https://example.com/feed.json",
        });
        Assert.Equal(@"C:\tmp\s", o.Sandbox);
        Assert.Equal(@"C:\tmp\a.png", o.Snapshot);
        Assert.Equal(3, o.Tab);
        Assert.Equal("dark", o.Theme);
        Assert.Equal("ar", o.Lang);
        Assert.Equal(960, o.Width);
        Assert.True(o.LayoutCheck);
        Assert.True(o.Demo);
        Assert.Equal("https://example.com/feed.json", o.UpdateFeed);

        var l = CliOptions.Parse(new[] { "--launch", "omair" });
        Assert.Equal("omair", l.Launch);
        var j = CliOptions.Parse(new[] { "--list", "--json" });
        Assert.True(j.List && j.Json);

        var bad = Assert.Throws<ArgumentException>(() => CliOptions.Parse(new[] { "--frobnicate" }));
        Assert.Contains("--frobnicate", bad.Message);
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(new[] { "--tab", "x" }));
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(new[] { "--sandbox" }));
    }

    [Fact]
    public void Cli_parses_uninstall_and_hidden_switches()
    {
        var o = CliOptions.Parse(new[] { "--uninstall", "--diagnose-view", "v.txt", "--relaunch-outside", "--list", "--updated", "1.1", "--make-icon", "D:\\icons" });
        Assert.True(o.Uninstall);
        Assert.Equal("v.txt", o.DiagnoseView);
        Assert.Equal("--list", o.RelaunchOutside);
        Assert.Equal("1.1", o.Updated);
        Assert.Equal("D:\\icons", o.MakeIcon);
    }
}
