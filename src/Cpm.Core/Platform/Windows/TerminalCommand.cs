// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;

namespace Cpm.Core.Platform.Windows;

/// <summary>
/// Builds the terminal command for "open a terminal as this profile". The variables are set inside the PowerShell
/// command, because Windows Terminal does not reliably pass its own environment to a new tab.
/// </summary>
public static class TerminalCommand
{
    public static (string Exe, IReadOnlyList<string> Args) Build(string folder, IReadOnlyDictionary<string, string?> env,
        string? command, string title, string? windowsTerminal)
    {
        var script = new StringBuilder();
        foreach (var (name, value) in env.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (value == null) script.Append("Remove-Item Env:").Append(name).Append(" -ErrorAction SilentlyContinue; ");
            else script.Append("$env:").Append(name).Append("=").Append(Quote(value)).Append("; ");
        }
        script.Append("Set-Location -LiteralPath ").Append(Quote(folder)).Append("; ");
        script.Append("$Host.UI.RawUI.WindowTitle=").Append(Quote(title));
        if (!string.IsNullOrWhiteSpace(command)) script.Append("; ").Append(command);
        var ps = new List<string> { "powershell.exe", "-NoLogo", "-NoExit", "-Command", script.ToString() };
        if (windowsTerminal == null) return ("powershell.exe", ps.Skip(1).ToList());
        var args = new List<string> { "-w", "new", "-d", folder, "--title", title };
        args.AddRange(ps);
        return (windowsTerminal, args);
    }

    /// <summary>A PowerShell single-quoted string: the only special character is the single quote, written twice.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
}
