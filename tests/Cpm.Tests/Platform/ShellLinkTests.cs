// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Platform;
using Cpm.Core.Platform.Windows;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Platform;

public class ShellLinkTests
{
    [Fact, Trait("Windows", "1")]
    public void Shortcut_round_trips()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var h = FakeHome.Create();
        var p = new WindowsPlatform(h.Roots);
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        var spec = new ShortcutSpec(Path.Combine(h.Roots.Desktop, "Claude omair.lnk"), target, "--launch omair",
            target, "Claude Desktop - omair account", Path.GetDirectoryName(target)!);
        p.CreateShortcut(spec);
        var read = p.ReadShortcut(spec.LinkPath)!;
        // The Shell stores the target with the file system's own casing (C:\Windows); Windows paths ignore case.
        Assert.Equal(spec.Target, read.Target, ignoreCase: true);
        Assert.Equal(spec with { Target = read.Target }, read);
    }
}
