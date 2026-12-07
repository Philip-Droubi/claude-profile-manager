// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;
using Cpm.Core.Platform;

namespace Cpm.Core.Claude;

/// <summary>
/// Waits for the user to close Claude in one profile, and force-closes it only when the user asks (SPEC R15): the
/// processes of that profile, never another profile's.
/// </summary>
public sealed class ClaudeCloser
{
    private readonly RunningDetector _run;
    private readonly IPlatform _p;
    private readonly TimeSpan _poll;

    public ClaudeCloser(RunningDetector run, IPlatform p, TimeSpan? pollInterval = null)
    {
        _run = run;
        _p = p;
        _poll = pollInterval ?? TimeSpan.FromSeconds(1);
    }

    /// <summary>True once the profile's Claude window has closed (Claude Code may still run); false on timeout or cancel.</summary>
    public async Task<bool> WaitUntilClosedAsync(Profile p, TimeSpan timeout, CancelFlag c)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!c.IsSet)
        {
            var state = await Task.Run(() => _run.GetState(p));
            if (state is RunState.Closed or RunState.CodeRunning) return true;
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(_poll);
        }
        return false;
    }

    public void ForceClose(Profile p)
    {
        foreach (var proc in _run.ProcessesOf(p))
        {
            try { _p.KillProcess(proc.Pid); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
}
