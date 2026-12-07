// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;

namespace Cpm.Core.Platform;

/// <summary>Reads process command lines, including the odd ones Claude's helper processes have.</summary>
public static class CommandLine
{
    private const string Flag = "--user-data-dir";

    /// <summary>Splits a command line the way Windows (CommandLineToArgvW) does.</summary>
    public static IReadOnlyList<string> Split(string commandLine)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        var i = 0;
        while (i < commandLine.Length)
        {
            var c = commandLine[i];
            if (c == '\\')
            {
                var start = i;
                while (i < commandLine.Length && commandLine[i] == '\\') i++;
                var count = i - start;
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    current.Append('\\', count / 2);
                    if (count % 2 == 1) { current.Append('"'); i++; }
                }
                else current.Append('\\', count);
                hasToken = true;
                continue;
            }
            if (c == '"')
            {
                if (inQuotes && i + 1 < commandLine.Length && commandLine[i + 1] == '"') { current.Append('"'); i += 2; continue; }
                inQuotes = !inQuotes;
                hasToken = true;
                i++;
                continue;
            }
            if ((c == ' ' || c == '\t') && !inQuotes)
            {
                if (hasToken) { args.Add(current.ToString()); current.Clear(); hasToken = false; }
                i++;
                continue;
            }
            current.Append(c);
            hasToken = true;
            i++;
        }
        if (hasToken) args.Add(current.ToString());
        return args;
    }

    /// <summary>
    /// The --user-data-dir value. Handles "--user-data-dir=X", "--user-data-dir X", quoted or not. Chromium's
    /// crashpad handler passes the value unquoted even when it has a space, so an unquoted value runs to the next " --".
    /// </summary>
    public static string? UserDataDir(string? commandLine)
    {
        if (string.IsNullOrEmpty(commandLine)) return null;
        var idx = commandLine.IndexOf(Flag, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var flagQuoted = idx > 0 && commandLine[idx - 1] == '"';
        var rest = commandLine[(idx + Flag.Length)..];
        if (rest.StartsWith('=')) rest = rest[1..];
        else if (rest.Length > 0 && (rest[0] == ' ' || rest[0] == '\t')) rest = rest.TrimStart();
        else if (rest.Length > 0 && rest[0] != '"') return null;   // a longer flag name, not ours

        string value;
        if (rest.StartsWith('"'))
        {
            var end = rest.IndexOf('"', 1);
            value = end < 0 ? rest[1..] : rest[1..end];
        }
        else if (flagQuoted)
        {
            var end = rest.IndexOf('"');
            value = end < 0 ? rest : rest[..end];
        }
        else
        {
            var end = rest.IndexOf(" --", StringComparison.Ordinal);
            value = end < 0 ? rest : rest[..end];
        }
        value = value.Trim().TrimEnd('\\');
        return value.Length == 0 ? null : value;
    }
}
