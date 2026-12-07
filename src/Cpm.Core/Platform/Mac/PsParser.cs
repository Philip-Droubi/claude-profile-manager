// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text.RegularExpressions;

namespace Cpm.Core.Platform.Mac;

/// <summary>
/// Reads "ps -axo pid=,ppid=,lstart=,command=": the pid, the parent, the start ("Sat Nov 29 14:10:22 2026", local
/// time) and the command. ps joins the arguments with spaces, so a path with a space is not quoted: an app's executable
/// ends where its arguments begin (" -"), other commands at their first space.
/// </summary>
public static partial class PsParser
{
    [GeneratedRegex(@"^\s*(\d+)\s+(\d+)\s+\w{3}\s+(\w{3})\s+(\d{1,2})\s+(\d{1,2}:\d{2}:\d{2})\s+(\d{4})\s+(.+?)\s*$")]
    private static partial Regex Line();

    public static IReadOnlyList<ProcInfo> Parse(string output)
    {
        var list = new List<ProcInfo>();
        foreach (var raw in output.Split('\n'))
        {
            var m = Line().Match(raw);
            if (!m.Success) continue;
            DateTime? start = DateTime.TryParseExact($"{m.Groups[3].Value} {m.Groups[4].Value} {m.Groups[6].Value} {m.Groups[5].Value}",
                "MMM d yyyy H:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local) ? local.ToUniversalTime() : null;
            var command = m.Groups[7].Value;
            list.Add(new ProcInfo(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                ExeOf(command), command, start));
        }
        return list;
    }

    /// <summary>The executable at the start of a command: up to the arguments for an app or a Claude Code binary (whose
    /// paths may hold spaces), up to the first space otherwise.</summary>
    public static string ExeOf(string command)
    {
        if (command.Contains(".app/Contents/MacOS/", StringComparison.Ordinal) || command.Contains("/claude-code/", StringComparison.Ordinal))
        {
            var args = command.IndexOf(" -", StringComparison.Ordinal);
            return (args < 0 ? command : command[..args]).TrimEnd();
        }
        var space = command.IndexOf(' ');
        return space < 0 ? command : command[..space];
    }

    /// <summary>Claude's own processes: the app and its helpers, and Claude Code.</summary>
    public static IReadOnlyList<ProcInfo> ClaudeOnly(IEnumerable<ProcInfo> all) =>
        all.Where(p => p.ExePath is { } exe
                       && (exe.Contains("/Claude.app/", StringComparison.Ordinal) || exe.Contains("/claude-code/", StringComparison.Ordinal)
                           || Path.GetFileName(exe) == "claude"))
            .ToList();
}
