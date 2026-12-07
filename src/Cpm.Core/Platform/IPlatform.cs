// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;

namespace Cpm.Core.Platform;

public sealed record ProcInfo(int Pid, int ParentPid, string? ExePath, string? CommandLine, DateTime? StartUtc);

public sealed record ShortcutSpec(string LinkPath, string Target, string Arguments, string IconPath, string Description, string WorkingDir);

/// <summary>Everything that differs between Windows and Mac. Logic never calls the system directly; tests use a fake.</summary>
public interface IPlatform
{
    OsKind Os { get; }
    ClaudeInstall DetectClaude();

    /// <summary>True when this process sees Claude's MSIX package view of AppData (started from inside Claude).</summary>
    bool IsInsideClaudePackageView();

    bool RelaunchOutsideClaude(string exePath, string arguments);
    IReadOnlyList<ProcInfo> ClaudeProcesses(TimeSpan timeout, out bool timedOut);

    /// <summary>Starts a program with these environment changes (a null value removes the variable). Returns its id.</summary>
    int StartProcess(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string?> env);

    /// <summary>Starts a program with no window (the uninstall's clean-up after the app exits).</summary>
    int StartHidden(string exe, IReadOnlyList<string> args) => StartProcess(exe, args, new Dictionary<string, string?>());

    void KillProcess(int pid);
    void CreateShortcut(ShortcutSpec s);
    ShortcutSpec? ReadShortcut(string linkPath);
    void OpenFolder(string path);
    void OpenTerminal(string folder, IReadOnlyDictionary<string, string?> env, string? command, string title);
    string? UserEnvironmentVariable(string name);
    bool IsProcessAlive(int pid);

    /// <summary>Makes a folder. Through the platform so tests can play Windows' package virtualization (a private
    /// copy of the folder appearing in Claude's LocalCache).</summary>
    void CreateDirectory(string path);

    /// <summary>False on Mac in 1.0: Clean up and Health only show Mac paths until a real Mac has been tested.</summary>
    bool CanClean { get; }
}
