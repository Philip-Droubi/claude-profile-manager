// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Platform.Windows;

namespace Cpm.Core.Claude;

public enum CliSignInState { SignedIn, NotSignedIn }

/// <summary>
/// "Open a terminal as this profile" (SPEC P7): a PowerShell window where `claude` runs in the profile's account.
/// CLAUDE_CONFIG_DIR is set inside the shell command (Windows Terminal does not reliably pass its environment to a new
/// tab); when `claude` is not on PATH, the folder of Claude's own claude.exe is added in front.
/// </summary>
public sealed class TerminalLauncher
{
    private readonly IPlatform _p;
    private readonly string? _mainData;
    private readonly Func<string, bool> _onPath;

    public TerminalLauncher(IPlatform p, string? mainDesktopData, Func<string, bool>? isOnPath = null)
    {
        _p = p;
        _mainData = mainDesktopData;
        _onPath = isOnPath ?? OnPath;
    }

    /// <summary>Whether Claude Code in a terminal has its own sign-in for this profile. Reads only the key names of
    /// .credentials.json (a "claudeAiOauth" key); values are skipped unread.</summary>
    public CliSignInState SignInState(Profile p)
    {
        if (p.Paths.CodeConfig == null) return CliSignInState.NotSignedIn;
        var file = Path.Combine(p.Paths.CodeConfig, ".credentials.json");
        try
        {
            if (!File.Exists(file)) return CliSignInState.NotSignedIn;
            var reader = new Utf8JsonReader(File.ReadAllBytes(file), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return CliSignInState.NotSignedIn;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("claudeAiOauth")) return CliSignInState.SignedIn;
                reader.Read();
                reader.Skip();
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return CliSignInState.NotSignedIn;
    }

    public void Open(Profile p, string folder, string? command)
    {
        var env = new Dictionary<string, string?>
        {
            [Launcher.ConfigDirVariable] = p.Kind == ProfileKind.Main ? null : p.Paths.CodeConfig,
        };
        var parts = new List<string>();
        if (!_onPath("claude") && CliDir() is { } dir)
            parts.Add(_p.Os == OsKind.Windows
                ? "$env:PATH=" + TerminalCommand.Quote(dir + ";") + "+$env:PATH"
                // A Mac app's own PATH lacks the user's tools, so Desktop's copy is added - after the user's PATH, so a
                // Claude Code the user installed still comes first.
                : "export PATH=\"$PATH\"':" + dir.Replace("'", "'\\''") + "'");
        if (!string.IsNullOrWhiteSpace(command)) parts.Add(command);
        _p.OpenTerminal(folder, env, parts.Count == 0 ? null : string.Join("; ", parts), "Claude " + p.DisplayName);
    }

    /// <summary>The folder of the newest complete Claude Code that Claude Desktop keeps in &lt;main data&gt;\claude-code
    /// (claude.exe on Windows, claude on a Mac; in the version folder or one level down). A version whose file is not
    /// there yet is still downloading and is skipped.</summary>
    public string? CliDir()
    {
        if (_mainData == null) return null;
        var root = Path.Combine(_mainData, "claude-code");
        try
        {
            if (!Directory.Exists(root)) return null;
            foreach (var ver in Directory.GetDirectories(root)
                         .Select(d => (Dir: d, Ver: Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
                         .Where(x => x.Ver != null).OrderByDescending(x => x.Ver))
            {
                var name = _p.Os == OsKind.Windows ? "claude.exe" : "claude";
                var exe = new[] { ver.Dir }.Concat(Directory.GetDirectories(ver.Dir)).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
                if (exe != null) return Path.GetDirectoryName(exe);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static bool OnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var names = OperatingSystem.IsWindows() ? new[] { name + ".exe", name + ".cmd", name + ".bat" } : new[] { name };
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (names.Any(n => File.Exists(Path.Combine(dir.Trim('"'), n)))) return true;
            }
            catch (ArgumentException) { }
        }
        return false;
    }
}
