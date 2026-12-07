// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;

namespace Cpm.Tests.TestSupport;

/// <summary>A platform whose answers the test sets, and which records what the code asked it to do.</summary>
public sealed class FakePlatform : IPlatform
{
    public OsKind Os { get; set; } = OsKind.Windows;
    public bool CanClean { get; set; } = true;
    public ClaudeInstall Install { get; set; } = new(InstallKind.Msix, "6.6395.0.0", @"C:\fake\claude-desktop.exe", "Claude_pzs8sxrjxfjjc", null);
    public List<ProcInfo> Processes { get; } = new();
    public bool ProcessesTimeOut { get; set; }

    /// <summary>Answers for the next process queries, one each (true = the query timed out), before ProcessesTimeOut.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<bool> TimeOuts { get; } = new();
    public bool InsideView { get; set; }
    public HashSet<int> AlivePids { get; } = new();
    public Dictionary<string, ShortcutSpec> Shortcuts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Exe, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string?> Env)> Started { get; } = new();
    public List<int> Killed { get; } = new();
    public List<string> OpenedFolders { get; } = new();
    public List<(string Folder, IReadOnlyDictionary<string, string?> Env, string? Command, string Title)> Terminals { get; } = new();
    public Dictionary<string, string> UserEnv { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Exe, string Args)> Relaunched { get; } = new();

    public ClaudeInstall DetectClaude() => Install;
    public bool IsInsideClaudePackageView() => InsideView;

    public bool RelaunchOutsideClaude(string exePath, string arguments)
    {
        Relaunched.Add((exePath, arguments));
        return true;
    }

    public IReadOnlyList<ProcInfo> ClaudeProcesses(TimeSpan timeout, out bool timedOut)
    {
        timedOut = TimeOuts.TryDequeue(out var once) ? once : ProcessesTimeOut;
        return timedOut ? Array.Empty<ProcInfo>() : Processes.ToList();
    }

    public int StartProcess(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string?> env)
    {
        Started.Add((exe, args.ToList(), new Dictionary<string, string?>(env)));
        return 10_000 + Started.Count;
    }

    public void KillProcess(int pid)
    {
        Killed.Add(pid);
        Processes.RemoveAll(p => p.Pid == pid);
        AlivePids.Remove(pid);
    }

    public void CreateShortcut(ShortcutSpec s)
    {
        Shortcuts[s.LinkPath] = s;
        Directory.CreateDirectory(Path.GetDirectoryName(s.LinkPath)!);
        File.WriteAllText(s.LinkPath, "fake lnk -> " + s.Target + " " + s.Arguments);
    }

    public ShortcutSpec? ReadShortcut(string linkPath) => Shortcuts.TryGetValue(linkPath, out var s) && File.Exists(linkPath) ? s : null;
    public void OpenFolder(string path) => OpenedFolders.Add(path);

    public void OpenTerminal(string folder, IReadOnlyDictionary<string, string?> env, string? command, string title) =>
        Terminals.Add((folder, new Dictionary<string, string?>(env), command, title));

    public string? UserEnvironmentVariable(string name) => UserEnv.TryGetValue(name, out var v) ? v : null;
    public bool IsProcessAlive(int pid) => AlivePids.Contains(pid) || Processes.Any(p => p.Pid == pid);

    /// <summary>Runs after every CreateDirectory: a test can make a package twin appear here.</summary>
    public Action<string>? OnCreateDirectory { get; set; }

    public void CreateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        OnCreateDirectory?.Invoke(path);
    }
}
