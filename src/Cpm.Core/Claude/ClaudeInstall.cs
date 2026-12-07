// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Claude;

public enum InstallKind { Msix, Standalone, None }

/// <summary>How Claude Desktop is installed on this computer.</summary>
public sealed record ClaudeInstall(InstallKind Kind, string? Version, string? LauncherPath, string? PackageFamily,
    string? PackageInstallDir)
{
    public static readonly ClaudeInstall None = new(InstallKind.None, null, null, null, null);

    /// <summary>Claude's data folder name under %LOCALAPPDATA%\Claude-Data: the package family in lower case.</summary>
    public string? DataFolderName => PackageFamily?.ToLowerInvariant();

    /// <summary>Reads a package repository key name such as "Claude_6.6395.0.0_x64__pzs8sxrjxfjjc".</summary>
    public static ClaudeInstall? ParsePackageKey(string keyName)
    {
        // Name_Version_Architecture_ResourceId_PublisherId
        var parts = keyName.Split('_');
        if (parts.Length != 5 || !parts[0].Equals("Claude", StringComparison.OrdinalIgnoreCase)) return null;
        if (!System.Version.TryParse(parts[1], out _) || parts[4].Length == 0) return null;
        return new ClaudeInstall(InstallKind.Msix, parts[1], null, parts[0] + "_" + parts[4], null);
    }

    /// <summary>The highest version among the registered package keys, or null.</summary>
    public static ClaudeInstall? Best(IEnumerable<string> keyNames) =>
        keyNames.Select(ParsePackageKey).Where(i => i != null)
            .OrderByDescending(i => System.Version.Parse(i!.Version!)).FirstOrDefault();
}
