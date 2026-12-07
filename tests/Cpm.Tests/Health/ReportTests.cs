// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Health;
using Xunit;

namespace Cpm.Tests.Health;

public class ReportTests
{
    [Fact]
    public void Report_masks_email_and_user_name()
    {
        using var s = new HealthScene();   // the user folder is "Test User"; the main profile is signed in as alex@example.com
        var r = new HealthService().Report(s.Ctx(), maskPersonal: true);
        Assert.DoesNotContain("Test User", r);
        Assert.DoesNotContain("alex@example.com", r);
        Assert.Contains("a***@***", r);
        Assert.Contains("%USERPROFILE%", r);
        Assert.Contains("omair", r);   // the profiles are still named

        var plain = new HealthService().Report(s.Ctx(), maskPersonal: false);
        Assert.Contains("alex@example.com", plain);
    }

    [Fact]
    public void Mask_handles_paths_and_addresses_anywhere()
    {
        var roots = new Cpm.Core.Paths.UserRoots(@"C:\Users\Lina Q", @"C:\Users\Lina Q\AppData\Roaming", @"C:\Users\Lina Q\AppData\Local", @"C:\Temp",
            @"C:\Users\Lina Q\Desktop", "", @"C:\Users\Lina Q\AppData\Local\Programs");
        var m = Report.Mask(@"at C:\Users\Lina Q\.claude and D:\Users\Lina Q\x, mail lina.q@acme.example or Bob@example.org", roots);
        Assert.DoesNotContain("Lina Q", m);
        Assert.DoesNotContain("acme.example", m);
        Assert.Contains("l***@***", m);
        Assert.Contains("B***@***", m);
    }
}
