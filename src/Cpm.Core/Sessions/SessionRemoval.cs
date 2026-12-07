// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.Core.Sessions;

public static class SessionRemoval
{
    public static void Remove(Profile profile, SessionInfo selected, SessionIndex index, RunningDetector running,
        PathGuard guard, Quarantine quarantine, CancelFlag cancel)
    {
        var current = index.Build(profile, AccountReader.Read(profile), cancel);
        var session = current.SingleOrDefault(s => s.Kind == selected.Kind && s.Id == selected.Id &&
            s.AccountFolder == selected.AccountFolder && s.RecordPath == selected.RecordPath &&
            (s.Kind != SessionKind.Cli || s.TranscriptPath == selected.TranscriptPath))
            ?? throw new IOException(L.T("The chosen session was not found any more. Press F5 to see the sessions as they are now."));
        var paths = new List<string>();
        void Add(string root, string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return;
            var relative = Path.GetRelativePath(root, path);
            if (relative == "." || relative.StartsWith("..") || Path.IsPathRooted(relative) || SafeFs.IsReparsePoint(path))
                throw new GuardRefusedException(path, "invalid path");
            guard.AllowForClean(root, new[] { relative.Replace(Path.DirectorySeparatorChar, '/') });
            paths.Add(path);
        }

        if (session.RecordPath is { } record && profile.Paths.DesktopData is { } desktop)
        {
            var area = session.Kind == SessionKind.Cowork ? "local-agent-mode-sessions" : "claude-code-sessions";
            Add(Path.Combine(desktop, area), record);
            // A record can contain arbitrary text. Only the observed filename identifies its companion directory.
            if (Path.GetFileNameWithoutExtension(record) == session.Id && session.Id.Length > 0 &&
                session.Id is not ("." or ".." or "skills-plugin" or "rpm"))
            {
                if (session.Kind == SessionKind.Cowork)
                    Add(Path.Combine(desktop, area), Path.Combine(Path.GetDirectoryName(record)!, session.Id));
                var notes = Path.Combine(desktop, "side-session-notes");
                Add(notes, Path.Combine(notes, session.Id));
            }
        }
        if (profile.Paths.CodeConfig is { } config)
        {
            IEnumerable<string> Transcripts(SessionInfo s) => s.TranscriptPaths.Count > 0 ? s.TranscriptPaths
                : s.TranscriptPath is { } file ? new[] { file } : Array.Empty<string>();
            var shared = current.Where(s => !ReferenceEquals(s, session)).SelectMany(Transcripts).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var projects = Path.Combine(config, "projects");
            foreach (var file in Transcripts(session).Distinct().Where(f => !shared.Contains(f)))
            {
                var rel = Path.GetRelativePath(projects, file).Split(Path.DirectorySeparatorChar);
                if (rel.Length != 2 || rel[0] == ".." || !file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                    throw new GuardRefusedException(file, "invalid path");
                var id = Path.GetFileNameWithoutExtension(file);
                if (id.Length == 0 || id is "." or "..") throw new GuardRefusedException(file, "invalid path");
                Add(projects, file);
                if (!id.Equals("memory", StringComparison.OrdinalIgnoreCase))
                    Add(projects, Path.Combine(Path.GetDirectoryName(file)!, id));
                var history = Path.Combine(config, "file-history");
                if (!shared.Any(f => Path.GetFileNameWithoutExtension(f) == id)) Add(history, Path.Combine(history, id));
            }
        }
        foreach (var path in paths)
        {
            var check = guard.Check(path, GuardIntent.Clean);
            if (!check.Allowed) throw new GuardRefusedException(path, check.Reason!);
            if (!quarantine.CanTake(path)) throw new QuarantineVolumeException(path);
        }
        cancel.ThrowIfSet();
        if (running.GetState(profile) != RunState.Closed || running.HasLiveCliSession(profile))
            throw new IOException(L.F("Close Claude and the Claude Code sessions of {0} first.", profile.DisplayName));
        var group = Guid.NewGuid().ToString("N");
        QuarantineEntry? moved = null;
        try
        {
            foreach (var path in paths.Distinct())
                moved = quarantine.Move(path, L.F("the session \"{0}\"", session.Title ?? session.Id), GuardIntent.Clean, groupId: group);
        }
        catch
        {
            if (moved != null) quarantine.Undo(moved);
            throw;
        }
    }
}
