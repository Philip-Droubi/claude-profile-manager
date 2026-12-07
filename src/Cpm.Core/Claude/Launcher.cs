// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Safety;

namespace Cpm.Core.Claude;

/// <summary>What to start: the program, its arguments (each passed as one argument) and environment changes
/// (a null value removes the variable).</summary>
public sealed record LaunchSpec(string Exe, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string?> Env);

public static class Launcher
{
    public const string ConfigDirVariable = "CLAUDE_CONFIG_DIR";

    /// <summary>
    /// How to open Claude as a profile. Main: Claude's own launcher with no arguments, and CLAUDE_CONFIG_DIR removed
    /// (so a value inherited from an extra profile never leaks in) unless the user set one for their account, which
    /// is kept. Extra: "--user-data-dir=&lt;desktop data&gt;" and CLAUDE_CONFIG_DIR = its Claude Code folder.
    /// </summary>
    /// <param name="userConfigDir">The user-wide CLAUDE_CONFIG_DIR, if the user set one.</param>
    public static LaunchSpec Build(Profile p, ClaudeInstall i, OsKind os, string? userConfigDir = null)
    {
        if (i.LauncherPath == null) throw new InvalidOperationException(Localization.L.T("Claude is not installed."));
        if (p.Kind != ProfileKind.Main && p.Paths.DesktopData == null)
            throw new InvalidOperationException(Localization.L.T("This profile has no Claude desktop folder."));

        var config = p.Kind == ProfileKind.Main
            ? (string.IsNullOrWhiteSpace(userConfigDir) ? null : userConfigDir)
            : p.Paths.CodeConfig;
        var claudeArgs = p.Kind == ProfileKind.Main ? Array.Empty<string>() : new[] { "--user-data-dir=" + p.Paths.DesktopData };
        var env = new Dictionary<string, string?> { [ConfigDirVariable] = config };

        if (os == OsKind.Mac)
        {
            // A second copy of the app needs "open -n"; the environment travels with --env (macOS 13 and later).
            var args = new List<string> { "-n", "-a", i.LauncherPath };
            if (config != null) { args.Add("--env"); args.Add(ConfigDirVariable + "=" + config); }
            if (claudeArgs.Length > 0) { args.Add("--args"); args.AddRange(claudeArgs); }
            return new LaunchSpec("/usr/bin/open", args, env);
        }
        return new LaunchSpec(i.LauncherPath, claudeArgs, env);
    }

    /// <summary>
    /// SPEC R14, Windows: an extra profile's folders exist before Claude starts, so Windows keeps them in the user's
    /// folders and not in Claude's private package copy — the desktop data folder (unless Windows already keeps it
    /// in the package copy), the logs folder and the Claude Code folder. The main profile and Mac are left alone.
    /// </summary>
    public static void EnsureFolders(Profile p, UserRoots r, PathGuard g, OsKind os)
    {
        if (os != OsKind.Windows || p.Kind == ProfileKind.Main) return;
        var folders = new List<string>();
        if (p.Paths.DesktopData != null && !p.Paths.DesktopDataVirtualized)
        {
            folders.Add(p.Paths.DesktopData);
            folders.Add(Path.Combine(r.LocalAppData, Path.GetFileName(p.Paths.DesktopData.TrimEnd('\\', '/')), "logs"));
        }
        if (p.Paths.CodeConfig != null) folders.Add(p.Paths.CodeConfig);

        foreach (var dir in folders)
        {
            if (Directory.Exists(dir)) continue;
            var check = g.Check(dir, GuardIntent.CreateProfile);
            if (!check.Allowed) throw new GuardRefusedException(dir, check.Reason ?? "refused");
            Directory.CreateDirectory(dir);
        }
    }
}
