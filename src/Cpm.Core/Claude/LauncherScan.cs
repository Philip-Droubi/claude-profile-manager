// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.RegularExpressions;
using Cpm.Core.Paths;

namespace Cpm.Core.Claude;

public enum LauncherKind { OldVbs, OurShortcut }

/// <summary>A launcher for a profile: an old VBS script made by the legacy setup script, or one of our shortcuts.</summary>
public sealed record LauncherRef(string Path, LauncherKind Kind, string? UserDataDir, string? ConfigDir, bool Broken, string? Problem);

/// <summary>Reads the old VBS launchers in %LOCALAPPDATA%\ClaudeProfileShortcuts and ClaudeShortcuts.</summary>
public static partial class LauncherScan
{
    public static readonly string[] Folders = { "ClaudeProfileShortcuts", "ClaudeShortcuts" };

    public static IReadOnlyList<LauncherRef> Scan(UserRoots r)
    {
        var list = new List<LauncherRef>();
        foreach (var folder in Folders)
        {
            var dir = Path.Combine(r.LocalAppData, folder);
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.vbs").ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files) list.Add(ReadVbs(file));
        }
        return list;
    }

    public static LauncherRef ReadVbs(string file)
    {
        string text;
        try
        {
            var bytes = File.ReadAllBytes(file);
            text = bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE
                ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
                : Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LauncherRef(file, LauncherKind.OldVbs, null, null, true, "cannot be read");
        }

        var config = ConfigDir().Match(text) is { Success: true } c ? c.Groups[1].Value : null;
        var data = ProfileVar().Match(text) is { Success: true } p ? p.Groups[1].Value
            : UserDataDirArg().Match(text) is { Success: true } u ? u.Groups[1].Value : null;

        string? problem = null;
        foreach (var value in new[] { config, data })
            if (value != null && value.Contains('%')) { problem = "unexpanded variable: " + value; break; }
        if (problem == null && data != null && !Directory.Exists(data)) problem = "target folder missing: " + data;
        if (problem == null && data == null) problem = "no profile folder in this launcher";
        return new LauncherRef(file, LauncherKind.OldVbs, data, config, problem != null, problem);
    }

    [GeneratedRegex(@"env\(""CLAUDE_CONFIG_DIR""\)\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex ConfigDir();

    [GeneratedRegex(@"^\s*profile\s*=\s*""([^""]*)""\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ProfileVar();

    [GeneratedRegex(@"--user-data-dir=(?:""{1,2})?([^""&\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UserDataDirArg();
}
