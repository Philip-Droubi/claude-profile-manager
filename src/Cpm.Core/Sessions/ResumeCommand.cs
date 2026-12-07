// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Platform.Windows;

namespace Cpm.Core.Sessions;

/// <summary>"Resume in terminal" (SPEC S4): `claude --resume` in the session's folder, or by transcript path from the
/// home folder when the session's folder is gone.</summary>
public static class ResumeCommand
{
    /// <param name="home">The folder to start in when the session's own folder no longer exists.</param>
    public static (string Folder, string Command) For(SessionInfo s, string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (s.Cwd != null && Directory.Exists(s.Cwd) && !string.IsNullOrEmpty(s.CliSessionId))
            return (s.Cwd, "claude --resume " + s.CliSessionId);
        if (s.TranscriptPath != null)
            return (home, "claude --resume " + TerminalCommand.Quote(s.TranscriptPath));
        return (home, "claude --resume " + s.CliSessionId);
    }

    /// <summary>Why the session cannot be resumed now, or null: it is open in a running Claude Code, or (a Desktop or
    /// Cowork session) Claude runs in its profile and owns it.</summary>
    public static string? BlockedReason(SessionInfo s, Profile p, RunningDetector run)
    {
        if (s.CliSessionId != null && run.IsCliSessionLive(p, s.CliSessionId))
            return L.T("This session is open in Claude Code right now. Close it there first.");
        if (s.Kind != SessionKind.Cli && run.GetState(p) == RunState.Running)
            return L.F("Claude ({0}) is open and owns this session. Use Open in Claude, or close Claude first.", p.DisplayName);
        return null;
    }
}
