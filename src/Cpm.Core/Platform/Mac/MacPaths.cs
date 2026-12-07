// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Xml.Linq;
using Cpm.Core.Paths;

namespace Cpm.Core.Platform.Mac;

/// <summary>
/// Where Claude keeps things on a Mac (SPEC §8): the app in /Applications or ~/Applications, the main profile in
/// ~/Library/Application Support/Claude, extra ones beside it as Claude-&lt;slug&gt;, Claude Code in ~/.claude and
/// ~/.claude-&lt;slug&gt;, logs in ~/Library/Logs/Claude.
/// </summary>
public sealed record MacPaths(IReadOnlyList<string> ClaudeApps, string MainData, string Config, string Logs, string Support, string Home)
{
    public static MacPaths For(UserRoots r) => new(
        new[] { "/Applications/Claude.app", Path.Combine(r.Home, "Applications", "Claude.app") },
        Path.Combine(r.RoamingAppData, "Claude"),
        Path.Combine(r.Home, ".claude"),
        Path.Combine(r.Home, "Library", "Logs", "Claude"),
        r.RoamingAppData,
        r.Home);

    public string ExtraData(string slug) => Path.Combine(Support, "Claude-" + slug);
    public string ExtraConfig(string slug) => Path.Combine(Home, ".claude-" + slug);

    /// <summary>CFBundleShortVersionString from the app's Info.plist (XML), or null.</summary>
    public static string? ClaudeVersion(string appPath)
    {
        var plist = Path.Combine(appPath, "Contents", "Info.plist");
        if (!File.Exists(plist)) return null;
        try
        {
            var keys = XDocument.Load(plist).Descendants("dict").FirstOrDefault()?.Elements().ToList();
            if (keys == null) return null;
            for (var i = 0; i + 1 < keys.Count; i++)
                if (keys[i].Name == "key" && keys[i].Value == "CFBundleShortVersionString") return keys[i + 1].Value.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
        return null;   // a binary plist, or unreadable
    }
}
