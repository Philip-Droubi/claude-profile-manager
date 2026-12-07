// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Safety;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;

namespace Cpm.Core.Restore;

/// <summary>
/// The "keep longer" choices made on first run (settings.ini "keepLonger.&lt;id&gt;=1", Task 11) are written through
/// RetentionWriter once each profile is closed (R5), then marked "done" so they run only once.
/// </summary>
public static class PendingKeepLonger
{
    public const string Prefix = "keepLonger.";

    /// <summary>Applies the saved choices of the profiles that are closed now (and not in an unfinished restore); returns their ids.</summary>
    public static IReadOnlyList<string> Apply(AppSettings s, IEnumerable<Profile> profiles, Func<Profile, int> oldestAgeDays, RunningDetector run, PathGuard g,
        string? journalDir = null)
    {
        var done = new List<string>();
        foreach (var p in profiles)
        {
            if (s.Read(Prefix + p.Id) != "1" || p.Paths.CodeConfig == null) continue;
            if (run.GetState(p) != RunState.Closed) continue;   // the next time it is closed
            if (journalDir != null && RestoreJournal.IsBusy(journalDir, p.Id)) continue;   // its files are half moved: after Finish or Undo
            try { RetentionWriter.KeepLonger(p, oldestAgeDays(p), run, g); }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { continue; }
            s.Write(Prefix + p.Id, "done");
            done.Add(p.Id);
        }
        return done;
    }

    /// <summary>How many days ago the profile's oldest session was last used (0 when there are none).</summary>
    public static int OldestAgeDays(IEnumerable<SessionInfo> sessions, DateTime nowUtc) =>
        (int)Math.Ceiling(sessions.Where(x => x.LastActivityUtc != null)
            .Select(x => (nowUtc - x.LastActivityUtc!.Value.ToUniversalTime()).TotalDays).DefaultIfEmpty(0).Max() is var d && d > 0 ? d : 0);
}
