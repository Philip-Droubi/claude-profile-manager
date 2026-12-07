// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cpm.Core.Claude;
using Cpm.Core.Paths;

namespace Cpm.Core.Health;

/// <summary>
/// The Health tab's "Copy report": what the app sees (Claude, the layout, the profiles, the checks) as plain text for
/// a support request. Masked, the home folder becomes %USERPROFILE%, e-mail addresses become a***@*** and the user
/// name is taken out wherever it appears. Sign-in values are never read, so they cannot be in it.
/// </summary>
public static partial class Report
{
    public static string Build(HealthContext ctx, IReadOnlyList<HealthCheck> checks, bool maskPersonal)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.AppendLine(s);
        Line("Profile Manager for Claude - health report");
        Line("Made: " + ctx.Now.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture));
        Line("OS: " + Environment.OSVersion.VersionString + " (" + ctx.Platform.Os + ")");
        Line("Claude Desktop: " + ctx.Install.Kind + " " + (ctx.Install.Version ?? "?") + (ctx.Install.LauncherPath == null ? " (no command)" : ""));
        Line("Layout: " + ctx.Discovery.Layout.Kind + (ctx.Discovery.Layout.SafeMode ? " - SAFE MODE: " + ctx.Discovery.Layout.Reason : ""));
        Line("");
        Line("Profiles:");
        foreach (var p in ctx.Discovery.Profiles)
        {
            var a = AccountReader.Read(p);
            Line("- " + p.Id + " (" + p.Kind + ")" + (a.Email != null ? " signed in as " + a.Email : ""));
            Line("    app data:    " + (p.Paths.DesktopData ?? "-") + (p.Paths.DesktopDataVirtualized ? " (inside Claude's package folder)" : ""));
            Line("    Claude Code: " + (p.Paths.CodeConfig ?? "-"));
            Line("    launchers:   " + p.Launchers.Count + (p.Launchers.Any(l => l.Broken) ? " (broken: " + string.Join("; ", p.Launchers.Where(l => l.Broken).Select(l => l.Problem)) + ")" : "")
                 + ", shortcuts: " + p.Shortcuts.Count);
        }
        if (ctx.Discovery.Leftovers.Count > 0) Line("Leftovers: " + string.Join("; ", ctx.Discovery.Leftovers.SelectMany(l => l.Paths)));
        Line("");
        Line("Checks:");
        foreach (var c in checks) Line("- [" + c.Status + "] " + c.Id + ": " + c.Detail);
        var text = sb.ToString();
        return maskPersonal ? Mask(text, ctx.Roots) : text;
    }

    /// <summary>The home folder → %USERPROFILE%, any C:\Users\&lt;name&gt; or /Users/&lt;name&gt; too, e-mails → x***@***,
    /// and the user name (also as part of other text) → &lt;user&gt;.</summary>
    public static string Mask(string text, UserRoots roots)
    {
        var home = roots.Home.TrimEnd('\\', '/');
        if (home.Length > 0) text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        text = WindowsUserFolder().Replace(text, "%USERPROFILE%");
        text = UnixUserFolder().Replace(text, "%USERPROFILE%");
        text = Email().Replace(text, m => m.Value[0] + "***@***");
        // Whole words only, so "Al" never takes the "Al" out of "Alpha".
        foreach (var name in UserNames(home))
            text = Regex.Replace(text, @"(?<![\p{L}\p{Nd}])" + Regex.Escape(name) + @"(?![\p{L}\p{Nd}])", "<user>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    // The account name, and the name of the home folder (and of its parent, for homes like D:\Users\<name>\home).
    private static IEnumerable<string> UserNames(string home)
    {
        var names = new List<string>();
        try { names.Add(Environment.UserName); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException) { }
        if (home.Length > 0)
        {
            names.Add(Path.GetFileName(home));
            if (Path.GetDirectoryName(home) is { } parent && Path.GetFileName(parent) is { Length: > 0 } up) names.Add(up);
        }
        // Long names first; never a word the report itself uses (a user named "Claude" keeps "Claude Desktop" readable:
        // the paths with that name are masked as the home folder anyway).
        var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "home", "Users", "user", "root", "Claude", "Desktop", "Code", "Profile", "Profiles", "Manager", "Layout", "Data", "App", "Local",
            "Roaming", "Temp", "Logs", "Main", "Windows", "Checks", "OS",
        };
        return names.Where(n => n.Length >= 2 && !generic.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length);
    }

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\/\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserFolder();

    [GeneratedRegex(@"/(?:Users|home)/[^/\r\n""]+")]
    private static partial Regex UnixUserFolder();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();
}
