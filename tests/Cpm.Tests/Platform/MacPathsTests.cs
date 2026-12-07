// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Platform.Mac;
using Xunit;

namespace Cpm.Tests.Platform;

/// <summary>Where Claude keeps things on a Mac (SPEC §8, research/2).</summary>
public sealed class MacPathsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-mac-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Mac_paths_follow_the_spec()
    {
        var r = UserRoots.Sandbox(_dir, OsKind.Mac);
        var m = MacPaths.For(r);
        Assert.Equal(Path.Combine(r.Home, "Library", "Application Support", "Claude"), m.MainData);
        Assert.Equal(Path.Combine(r.Home, "Library", "Logs", "Claude"), m.Logs);
        Assert.Equal(Path.Combine(r.Home, ".claude"), m.Config);
        Assert.Equal(new[] { "/Applications/Claude.app", Path.Combine(r.Home, "Applications", "Claude.app") }, m.ClaudeApps);
        Assert.Equal(Path.Combine(r.Home, "Library", "Application Support", "Claude-work"), m.ExtraData("work"));
        Assert.Equal(Path.Combine(r.Home, ".claude-work"), m.ExtraConfig("work"));
    }

    [Fact]
    public void The_claude_version_comes_from_info_plist()
    {
        var app = Path.Combine(_dir, "Claude.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
              <key>CFBundleName</key><string>Claude</string>
              <key>CFBundleShortVersionString</key><string>1.2.3</string>
            </dict></plist>
            """);
        Assert.Equal("1.2.3", MacPaths.ClaudeVersion(app));
        Assert.Null(MacPaths.ClaudeVersion(Path.Combine(_dir, "Missing.app")));
    }
}
