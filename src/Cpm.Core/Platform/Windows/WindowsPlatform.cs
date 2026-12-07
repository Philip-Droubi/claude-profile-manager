// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Runtime.Versioning;
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Microsoft.Win32;

namespace Cpm.Core.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsPlatform : IPlatform
{
    private const string PackageRepository =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private readonly UserRoots _r;

    public WindowsPlatform(UserRoots roots) => _r = roots;

    public OsKind Os => OsKind.Windows;
    public bool CanClean => true;

    public ClaudeInstall DetectClaude()
    {
        var alias = Path.Combine(_r.LocalAppData, "Microsoft", "WindowsApps", "claude-desktop.exe");
        try
        {
            using var repo = Registry.CurrentUser.OpenSubKey(PackageRepository);
            var names = repo?.GetSubKeyNames().Where(n => n.StartsWith("Claude_", StringComparison.OrdinalIgnoreCase)).ToArray() ?? Array.Empty<string>();
            var best = ClaudeInstall.Best(names);
            if (best != null)
            {
                var fullName = names.First(n => ClaudeInstall.ParsePackageKey(n)?.Version == best.Version);
                var installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps", fullName);
                return best with
                {
                    LauncherPath = File.Exists(alias) ? alias : null,
                    PackageInstallDir = Directory.Exists(installDir) ? installDir : null,
                };
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }

        // The standalone installer's usual places (legacy/Create/Add-Claude-Profile.ps1, lines 33-39).
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var candidate in new[]
                 {
                     Path.Combine(_r.LocalAppData, "Programs", "Claude", "Claude.exe"),
                     Path.Combine(_r.LocalAppData, "Programs", "claude-desktop", "Claude.exe"),
                     Path.Combine(_r.LocalAppData, "AnthropicClaude", "Claude.exe"),
                     Path.Combine(programFiles, "Claude", "Claude.exe"),
                     Path.Combine(programFiles, "Anthropic", "Claude", "Claude.exe"),
                 })
        {
            if (!File.Exists(candidate)) continue;
            var version = FileVersionInfo.GetVersionInfo(candidate).ProductVersion;
            return new ClaudeInstall(InstallKind.Standalone, version, candidate, null, Path.GetDirectoryName(candidate));
        }
        return ClaudeInstall.None;
    }

    public bool IsInsideClaudePackageView()
    {
        var pfn = DetectClaude().PackageFamily ?? "Claude_pzs8sxrjxfjjc";
        return PackageView.IsInside(_r.RoamingAppData, _r.LocalAppData, pfn);
    }

    public bool RelaunchOutsideClaude(string exePath, string arguments) => PackageView.Relaunch(exePath, arguments);

    public IReadOnlyList<ProcInfo> ClaudeProcesses(TimeSpan timeout, out bool timedOut) => ProcessList.Claude(timeout, out timedOut);

    public int StartProcess(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string?> env)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var (name, value) in env)
        {
            if (value == null) psi.Environment.Remove(name);
            else psi.Environment[name] = value;
        }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(Localization.L.F("Could not start {0}", exe));
        return p.Id;
    }

    public int StartHidden(string exe, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(Localization.L.F("Could not start {0}", exe));
        return p.Id;
    }

    public void KillProcess(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill();
        }
        catch (ArgumentException) { }          // already gone
        catch (InvalidOperationException) { }
    }

    public bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void CreateShortcut(ShortcutSpec s) => ShellLink.Write(s);

    public ShortcutSpec? ReadShortcut(string linkPath) => ShellLink.Read(linkPath);

    public void OpenFolder(string path)
    {
        var args = File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + path + "\"";
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = false });
    }

    public void OpenTerminal(string folder, IReadOnlyDictionary<string, string?> env, string? command, string title)
    {
        var wt = Path.Combine(_r.LocalAppData, "Microsoft", "WindowsApps", "wt.exe");
        var (exe, args) = TerminalCommand.Build(folder, env, command, title, File.Exists(wt) ? wt : null);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var _ = Process.Start(psi);
    }

    public string? UserEnvironmentVariable(string name) =>
        Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
}
