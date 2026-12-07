// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Text;
using Cpm.Core.Claude;
using Cpm.Core.Paths;

namespace Cpm.Core.Platform.Mac;

/// <summary>
/// The Mac (preview in 1.0): Claude.app from /Applications or ~/Applications, processes from ps, folders and Terminal
/// through "open". No shortcuts, and Clean up and Health only show Mac paths until a real Mac has been tested (E8).
/// </summary>
public sealed class MacPlatform : IPlatform
{
    private readonly MacPaths _paths;

    public MacPlatform(UserRoots roots) => _paths = MacPaths.For(roots);

    public OsKind Os => OsKind.Mac;
    public bool CanClean => false;

    public ClaudeInstall DetectClaude()
    {
        foreach (var app in _paths.ClaudeApps)
            if (Directory.Exists(app)) return new ClaudeInstall(InstallKind.Standalone, MacPaths.ClaudeVersion(app), app, null, null);
        return ClaudeInstall.None;
    }

    public bool IsInsideClaudePackageView() => false;
    public bool RelaunchOutsideClaude(string exePath, string arguments) => false;

    public IReadOnlyList<ProcInfo> ClaudeProcesses(TimeSpan timeout, out bool timedOut)
    {
        timedOut = false;
        try
        {
            var psi = new ProcessStartInfo("/bin/ps") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (var a in new[] { "-axo", "pid=,ppid=,lstart=,command=" }) psi.ArgumentList.Add(a);
            psi.Environment["LC_ALL"] = "C";   // lstart follows the locale ("%c"): the parser reads the C format only
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit((int)timeout.TotalMilliseconds) || !output.Wait(timeout))
            {
                timedOut = true;
                try { p.Kill(); } catch (InvalidOperationException) { }
                return Array.Empty<ProcInfo>();
            }
            return PsParser.ClaudeOnly(PsParser.Parse(output.Result));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            timedOut = true;   // not readable: the caller treats it as unknown, which blocks changes
            return Array.Empty<ProcInfo>();
        }
    }

    public int StartProcess(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string?> env)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var (name, value) in env)
        {
            if (value == null) psi.Environment.Remove(name);
            else psi.Environment[name] = value;
        }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(Localization.L.F("Could not start {0}", exe));
        return p.Id;
    }

    public void KillProcess(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.Kill(); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void CreateShortcut(ShortcutSpec s) { }   // no shortcuts on a Mac in 1.0
    public ShortcutSpec? ReadShortcut(string linkPath) => null;

    public void OpenFolder(string path) => StartProcess("/usr/bin/open", File.Exists(path) ? new[] { "-R", path } : new[] { path }, new Dictionary<string, string?>());

    /// <summary>A temporary .command file that sets the environment and the folder, opened with Terminal.</summary>
    public void OpenTerminal(string folder, IReadOnlyDictionary<string, string?> env, string? command, string title)
    {
        var sb = new StringBuilder("#!/bin/zsh\n");
        sb.Append("printf '\\e]0;%s\\a' ").Append(Quote(title)).Append('\n');
        foreach (var (name, value) in env)
            sb.Append(value == null ? "unset " + name : "export " + name + "=" + Quote(value)).Append('\n');
        sb.Append("cd ").Append(Quote(folder)).Append('\n');
        if (!string.IsNullOrEmpty(command)) sb.Append(command).Append('\n');
        sb.Append("exec \"${SHELL:-/bin/zsh}\" -l\n");   // a shell stays open with the profile's settings, as -NoExit does on Windows
        var file = Path.Combine(Path.GetTempPath(), "cpm-terminal-" + Guid.NewGuid().ToString("N")[..8] + ".command");
        File.WriteAllText(file, sb.ToString());
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        StartProcess("/usr/bin/open", new[] { "-a", "Terminal", file }, new Dictionary<string, string?>());
    }

    // A shell word in single quotes; a quote inside becomes '\''.
    private static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    /// <summary>Windows reads the user's saved variable; a Mac has no such store, and the app's own environment may come
    /// from a shell that exported another profile's CLAUDE_CONFIG_DIR, which would then become the main profile's. So
    /// none is read on a Mac.</summary>
    public string? UserEnvironmentVariable(string name) => null;

    public bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);
}
