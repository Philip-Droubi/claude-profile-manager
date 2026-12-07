// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Xunit;

namespace Cpm.Tests.TestSupport;

public class FakeHomeTests
{
    [Fact]
    public void ThisPc_fake_has_expected_shape()
    {
        using var h = FakeHome.ThisPc();
        Assert.True(File.Exists(Path.Combine(h.MainDesktopData, "Local State")));
        Assert.Contains("Test User", h.Roots.Home);
        Assert.True(Directory.Exists(Path.Combine(h.Roots.RoamingAppData, "Claude-omair")));
        Assert.True(File.Exists(Path.Combine(h.LocalCache("Local"), "Claude-Work", "logs", "main.log")));
        Assert.True(File.Exists(Path.Combine(h.Roots.RoamingAppData, "Claude-omair", "claude-code", "2.1.309", "9078b9c1d466", "claude.exe")));
    }

    [Fact]
    public void Dispose_deletes_the_fake_home_and_keeps_app_log_text()
    {
        string root;
        using (var h = FakeHome.Create())
        {
            root = h.Roots.Home;
            var logs = Path.Combine(h.Roots.LocalAppData, "ClaudeProfileManager", "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, "activity.log"), "marker-" + root);
        }
        Assert.False(Directory.Exists(root));
        Assert.Contains(TestLogSink.AllLogTexts, t => t.Contains("marker-" + root));
    }
}
