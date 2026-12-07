// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Settings;

public class ActivityLogTests
{
    [Fact]
    public void Log_masks_home_and_emails()
    {
        using var h = FakeHome.Create();
        var path = Path.Combine(new AppPaths(h.Roots, OsKind.Windows).LogsDir, "activity.log");
        var log = new ActivityLog(path, h.Roots);
        log.Add("Backup", @"C:\Users\Test User\x for alex@example.com");
        log.Add("Clean", Path.Combine(h.Roots.Home, "y"));
        var t = File.ReadAllText(path);
        Assert.Contains(@"%USERPROFILE%\x", t);
        Assert.Contains("%USERPROFILE%" + Path.DirectorySeparatorChar + "y", t);
        Assert.DoesNotContain("Test User", t);
        Assert.DoesNotContain("alex@example.com", t);
    }
}
