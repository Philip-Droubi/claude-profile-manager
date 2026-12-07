// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Xunit;

namespace Cpm.Tests.Claude;

public class ClaudeInstallTests
{
    [Fact]
    public void Parses_package_key()
    {
        var i = ClaudeInstall.ParsePackageKey("Claude_6.6395.0.0_x64__pzs8sxrjxfjjc")!;
        Assert.Equal(InstallKind.Msix, i.Kind);
        Assert.Equal("6.6395.0.0", i.Version);
        Assert.Equal("Claude_pzs8sxrjxfjjc", i.PackageFamily);
        Assert.Equal("claude_pzs8sxrjxfjjc", i.DataFolderName);
    }

    [Theory]
    [InlineData("Microsoft.WindowsTerminal_1.21.0.0_x64__8wekyb3d8bbwe")]
    [InlineData("Claude")]
    [InlineData("")]
    public void Other_or_broken_keys_give_null(string key) => Assert.Null(ClaudeInstall.ParsePackageKey(key));

    [Fact]
    public void Picks_highest_version_when_several_packages_are_registered()
    {
        var best = ClaudeInstall.Best(new[] { "Claude_6.100.0.0_x64__pzs8sxrjxfjjc", "Claude_6.6395.0.0_x64__pzs8sxrjxfjjc", "Claude_6.999.0.0_x64__pzs8sxrjxfjjc" });
        Assert.Equal("6.6395.0.0", best!.Version);
    }
}
