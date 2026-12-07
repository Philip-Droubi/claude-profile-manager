// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;
using Cpm.Core.Safety;

namespace Cpm.Core.Claude;

/// <summary>What one profile holds on disk. SessionCount is the number of Code-tab records (local_*.json).</summary>
public sealed record ProfileSize(long DesktopBytes, long CodeBytes, long SessionCount);

public static class ProfileSizes
{
    /// <summary>
    /// Measures a profile without following links: the desktop data folder, the Claude Code folder, and the Claude
    /// Code state file when it lives outside that folder (the main profile's ~/.claude.json). Slow on big profiles;
    /// call it off the UI thread. Throws OperationCanceledException when <paramref name="c"/> is set.
    /// </summary>
    public static ProfileSize Measure(Profile p, CancelFlag c)
    {
        var desktop = p.Paths.DesktopData != null ? SafeFs.SizeOf(p.Paths.DesktopData, c) : 0;
        var code = p.Paths.CodeConfig != null ? SafeFs.SizeOf(p.Paths.CodeConfig, c) : 0;
        var global = p.Paths.CodeGlobalState;
        if (global != null && File.Exists(global) && !Inside(global, p.Paths.CodeConfig))
            code += new FileInfo(global).Length;
        c.ThrowIfSet();
        return new ProfileSize(desktop, code, CountRecords(p.Paths.DesktopData, c));
    }

    /// <summary>The Code-tab records: &lt;data&gt;\claude-code-sessions\&lt;account&gt;\&lt;org&gt;\local_*.json.</summary>
    public static long CountRecords(string? desktopData, CancelFlag c)
    {
        if (desktopData == null) return 0;
        var root = Path.Combine(desktopData, "claude-code-sessions");
        if (!Directory.Exists(root) || SafeFs.IsReparsePoint(root)) return 0;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        long n = 0;
        try
        {
            foreach (var account in Directory.EnumerateDirectories(root, "*", opts))
                foreach (var org in Directory.EnumerateDirectories(account, "*", opts))
                {
                    c.ThrowIfSet();
                    n += Directory.EnumerateFiles(org, "local_*.json", opts).LongCount();
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return n;
    }

    private static bool Inside(string file, string? folder)
    {
        if (folder == null) return false;
        var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(file).StartsWith(f, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
