// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.Core.Claude;

/// <summary>
/// Finds the main profile by probing, never by a fixed path (SPEC §3, §8): Claude moved it once already
/// (from %APPDATA%\Claude to %LOCALAPPDATA%\Claude-Data on 27 Oct 2026) and may move it again.
/// </summary>
public static class LayoutProbe
{
    public static LayoutResult Probe(UserRoots r, ClaudeInstall i, OsKind os)
    {
        if (os == OsKind.Mac)
        {
            var mac = Path.Combine(r.RoamingAppData, "Claude");
            if (HasProfileFiles(mac)) return new LayoutResult(LayoutKind.AppDataRoaming, mac, false, null);
            return i.Kind == InstallKind.None
                ? new LayoutResult(LayoutKind.NotInstalled, null, false, null)
                : new LayoutResult(LayoutKind.InstalledNotStarted, null, false, null);
        }

        var claudeData = Path.Combine(r.LocalAppData, "Claude-Data");
        if (i.DataFolderName != null)
        {
            var dir = Path.Combine(claudeData, i.DataFolderName);
            if (HasProfileFiles(dir)) return new LayoutResult(LayoutKind.ClaudeData, dir, false, null);
        }
        else if (Directory.Exists(claudeData))
        {
            var any = SafeDirs(claudeData).FirstOrDefault(HasProfileFiles);
            if (any != null) return new LayoutResult(LayoutKind.ClaudeData, any, false, null);
        }

        var roaming = Path.Combine(r.RoamingAppData, "Claude");
        var moved = Directory.Exists(roaming) && SafeFiles(roaming, ".user-data-left.*").Any();
        if (!moved && HasProfileFiles(roaming)) return new LayoutResult(LayoutKind.AppDataRoaming, roaming, false, null);

        if (i.PackageFamily != null)
        {
            var virt = Path.Combine(r.LocalAppData, "Packages", i.PackageFamily, "LocalCache", "Roaming", "Claude");
            if (HasProfileFiles(virt)) return new LayoutResult(LayoutKind.Virtualized, virt, false, null);
        }

        var thirdParty = Path.Combine(r.LocalAppData, "Claude-3p");
        if (HasProfileFiles(thirdParty) || (Directory.Exists(thirdParty) && SafeDirs(thirdParty).Any(HasProfileFiles)))
            return new LayoutResult(LayoutKind.ThirdParty, thirdParty, true,
                L.T("Claude runs as a third-party deployment here. This app only reads it."));

        if (moved)
            return new LayoutResult(LayoutKind.Unknown, null, true,
                L.T("Claude moved its main folder to a place this app does not know yet."));

        return i.Kind == InstallKind.None
            ? new LayoutResult(LayoutKind.NotInstalled, null, false, null)
            : new LayoutResult(LayoutKind.InstalledNotStarted, null, false, null);
    }

    /// <summary>A desktop data folder counts when it holds Chromium's Local State or Claude's config.json.</summary>
    public static bool HasProfileFiles(string dir) =>
        File.Exists(Path.Combine(dir, "Local State")) || File.Exists(Path.Combine(dir, "config.json"));

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}
