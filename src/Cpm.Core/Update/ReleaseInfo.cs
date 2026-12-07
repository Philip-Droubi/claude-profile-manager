// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.Core.Update;

/// <summary>A newer release: its tag and version, the exe's address and SHA-256, and its notes.</summary>
public sealed record ReleaseInfo(string Tag, Version Version, string AssetUrl, string Sha256, string Notes);

/// <summary>Versions as the app compares them: major.minor, from "v1.2", "1.2.7" or "1.2+3f2a".</summary>
public static class VersionText
{
    /// <summary>Strips a leading "v" and anything after "+"; null when it is not a version.</summary>
    public static Version? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        var plus = t.IndexOf('+');
        if (plus >= 0) t = t[..plus];
        var parts = t.Split('.');
        if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)) return null;
        var minor = 0;
        if (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor)) return null;
        return new Version(major, minor);
    }
}
