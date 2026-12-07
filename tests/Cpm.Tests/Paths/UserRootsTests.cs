// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Xunit;

namespace Cpm.Tests.Paths;

public class UserRootsTests
{
    [Fact]
    public void Sandbox_puts_every_root_under_dir()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "cpm-roots-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = UserRoots.Sandbox(tmp);
            Assert.All(new[] { r.Home, r.RoamingAppData, r.LocalAppData, r.Temp, r.Desktop, r.StartMenuPrograms, r.LocalPrograms },
                p => Assert.StartsWith(tmp, p));
            Assert.True(Directory.Exists(r.RoamingAppData));
            Assert.True(Directory.Exists(r.StartMenuPrograms));
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }

    [Fact]
    public void App_paths_live_in_local_app_data_and_install_dir_has_expected_name()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "cpm-roots-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = UserRoots.Sandbox(tmp);
            var a = new AppPaths(r, OsKind.Windows);
            Assert.Equal(Path.Combine(r.LocalAppData, "ClaudeProfileManager"), a.DataDir);
            Assert.StartsWith(a.DataDir, a.QuarantineDir);
            Assert.StartsWith(a.DataDir, a.AutomaticBackupsDir);
            Assert.EndsWith(Path.Combine("Programs", "Claude Profile Manager"), a.InstallDir);
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
