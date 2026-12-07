// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.Core.Health.Checks;

/// <summary>
/// Claude bug #90868: an update relaunch can lose CLAUDE_CONFIG_DIR, so an extra profile's new Code-tab session writes
/// its transcript into the main ~/.claude. Its record (in the profile's app data) then points at a transcript the
/// profile's Claude Code folder does not have. Fix copies the transcript (and its &lt;id&gt;\ folder) into the profile's
/// folder and keeps the original: only while the profile is closed and no live session file names the session.
/// </summary>
public sealed class SessionsInWrongConfigCheck : ICheck
{
    private static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public string Id => "sessions-in-wrong-config";

    /// <summary>A session of <paramref name="Profile"/> whose transcript is only in the main Claude Code folder.</summary>
    public sealed record Stray(Profile Profile, string SessionId, string Source);

    public static IReadOnlyList<Stray> Find(HealthContext ctx)
    {
        var main = ctx.Main?.Paths.CodeConfig;
        if (main == null || !Directory.Exists(Path.Combine(main, "projects"))) return Array.Empty<Stray>();
        var list = new List<Stray>();
        foreach (var p in ctx.Discovery.Profiles.Where(p => p.Kind != ProfileKind.Main && p.Paths.DesktopData != null && p.Paths.CodeConfig != null))
        {
            if (string.Equals(Full(p.Paths.CodeConfig!), Full(main), StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var id in CliIdsOf(p.Paths.DesktopData!))
            {
                if (TranscriptIn(p.Paths.CodeConfig!, id) != null) continue;
                if (TranscriptIn(main, id) is { } source) list.Add(new Stray(p, id, source));
            }
        }
        return list;
    }

    private static string Full(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    // The CLI session ids the profile's Code-tab records point at.
    private static IEnumerable<string> CliIdsOf(string desktopData)
    {
        var records = Path.Combine(desktopData, "claude-code-sessions");
        if (!Directory.Exists(records)) yield break;
        List<string> files;
        try { files = Directory.EnumerateFiles(records, "local_*.json", Deep).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files)
        {
            string? id = null;
            try
            {
                using var s = SafeFs.OpenShared(f);
                using var doc = JsonDocument.Parse(s);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("cliSessionId", out var v) && v.ValueKind == JsonValueKind.String)
                    id = v.GetString();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            // Only an id that can be a file name: a record could hold anything.
            if (id is { Length: > 0 } && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id != "." && id != "..") yield return id;
        }
    }

    private static string? TranscriptIn(string config, string id)
    {
        var projects = Path.Combine(config, "projects");
        if (!Directory.Exists(projects)) return null;
        try
        {
            return Directory.EnumerateDirectories(projects).Select(d => Path.Combine(d, id + ".jsonl")).FirstOrDefault(File.Exists);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public HealthCheck Run(HealthContext ctx)
    {
        var found = Find(ctx);
        var title = L.T("Sessions in the wrong Claude Code folder");
        if (found.Count == 0) return new HealthCheck(Id, HealthStatus.Ok, title, L.T("None: every profile's sessions are in its own folder."), null);
        var names = string.Join(", ", found.Select(f => f.Profile.DisplayName).Distinct());
        return new HealthCheck(Id, HealthStatus.Attention, title,
            L.F("{0} sessions of {1} were saved in the main Claude Code folder (a Claude update can do that), so the profile cannot open them. Fix copies them into the profile's own folder and keeps the originals.", found.Count, names), Id);
    }

    public bool Fix(HealthContext ctx)
    {
        var found = Find(ctx);
        var main = ctx.Main;
        // Nothing is copied unless every session can be: closed profiles, no session file of a live process naming it.
        foreach (var f in found)
        {
            ctx.RequireNoRestore(f.Profile);
            if (ctx.Running.GetState(f.Profile) != RunState.Closed)
                throw new InvalidOperationException(L.F("Close Claude and Claude Code in {0} first, then try again.", f.Profile.DisplayName));
            if (ctx.Running.IsCliSessionLive(f.Profile, f.SessionId) || (main != null && ctx.Running.IsCliSessionLive(main, f.SessionId)))
                throw new InvalidOperationException(L.T("A session to copy is open in Claude Code. Close it, then try again."));
        }
        foreach (var f in found) Copy(ctx, f);
        return true;
    }

    // The <id>\ folder first and the transcript last, each file under a .cpm-partial name that becomes the real one
    // only when complete (R5): the profile has the transcript only once everything of it is there, so a copy that
    // stopped is still found by the check and can be done again; what this run left half-written is taken away.
    private static void Copy(HealthContext ctx, Stray f)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(f.Source)!);
        var targetDir = Path.Combine(f.Profile.Paths.CodeConfig!, "projects", folder);
        var target = Path.Combine(targetDir, f.SessionId + ".jsonl");
        var partials = new List<string>();
        try
        {
            var sourceFolder = Path.Combine(Path.GetDirectoryName(f.Source)!, f.SessionId);
            if (Directory.Exists(sourceFolder))
                foreach (var file in Directory.EnumerateFiles(sourceFolder, "*", Deep))
                {
                    var to = Path.Combine(targetDir, f.SessionId, Path.GetRelativePath(sourceFolder, file));
                    if (File.Exists(to)) continue;   // copied by an earlier run, or already there: never overwritten
                    Write(ctx, to, partials, dest =>
                    {
                        using var src = SafeFs.OpenShared(file);
                        src.CopyTo(dest);
                    });
                }
            Write(ctx, target, partials, dest => LiveCopy.CopyCompleteLines(f.Source, dest));   // complete lines only
        }
        catch
        {
            foreach (var p in partials)
                try { if (File.Exists(p)) File.Delete(p); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void Write(HealthContext ctx, string to, List<string> partials, Action<Stream> copy)
    {
        var partial = to + ".cpm-partial";
        Require(ctx, to);
        Require(ctx, partial);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        partials.Add(partial);
        using (var dest = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            copy(dest);
            dest.Flush(flushToDisk: true);
        }
        File.Move(partial, to, overwrite: false);
        partials.Remove(partial);
    }

    private static void Require(HealthContext ctx, string path)
    {
        var check = ctx.Guard.Check(path, GuardIntent.Write);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
    }
}
