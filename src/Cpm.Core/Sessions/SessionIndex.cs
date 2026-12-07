// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Safety;

namespace Cpm.Core.Sessions;

/// <summary>
/// Lists a profile's sessions (SPEC S1): Code-tab records with their transcripts, Cowork records, and transcripts no
/// record points to (CLI sessions). A record owns every transcript it names through cliSessionId,
/// lastAssistantCliSessionId and priorCliSessionIds. Transcripts are streamed, never loaded whole.
/// </summary>
public sealed partial class SessionIndex
{
    private static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private readonly Func<DateTime> _now;
    private readonly Dictionary<string, Dictionary<string, List<string>>> _transcriptIndex = new(StringComparer.OrdinalIgnoreCase);

    public SessionIndex(UserRoots r, Func<DateTime>? utcNow = null)
    {
        Roots = r;
        _now = utcNow ?? (() => DateTime.UtcNow);
    }

    public UserRoots Roots { get; }

    public IReadOnlyList<SessionInfo> Build(Profile p, AccountInfo a, CancelFlag c)
    {
        var list = new List<SessionInfo>();
        var config = p.Paths.CodeConfig;
        var retention = config != null ? RetentionSettings.Read(config) : Retention.Default;
        var transcripts = config != null ? Transcripts(config, c) : new Dictionary<string, List<string>>();
        var referenced = new HashSet<string>(StringComparer.Ordinal);

        if (p.Paths.DesktopData != null)
        {
            ReadRecords(p, a, Path.Combine(p.Paths.DesktopData, "claude-code-sessions"), SessionKind.DesktopCode, config, transcripts, referenced, retention, list, c);
            ReadRecords(p, a, Path.Combine(p.Paths.DesktopData, "local-agent-mode-sessions"), SessionKind.Cowork, config, transcripts, referenced, retention, list, c);
        }

        foreach (var (id, paths) in transcripts)
        {
            c.ThrowIfSet();
            if (referenced.Contains(id)) continue;
            var path = paths.OrderByDescending(File.GetLastWriteTimeUtc).First();   // a relocated copy: the newest
            var facts = Scan(path, full: true, c);
            var last = File.GetLastWriteTimeUtc(path);
            var title = facts.CustomTitle ?? CustomTitleFile(path, id) ?? Short(facts.FirstUserText);
            list.Add(new SessionInfo(p.Id, SessionKind.Cli, id, id, facts.Cwd, title, facts.Created, last, null, false, false, null,
                path, Size(path), false, facts.Cwd != null && !Directory.Exists(facts.Cwd), DeletesIn(facts.Entrypoint, last, retention))
                { TranscriptPaths = paths.ToArray() });
        }
        return list.OrderByDescending(s => s.LastActivityUtc ?? DateTime.MinValue).ToList();
    }

    private void ReadRecords(Profile p, AccountInfo a, string root, SessionKind kind, string? config,
        Dictionary<string, List<string>> transcripts, HashSet<string> referenced, Retention retention, List<SessionInfo> list, CancelFlag c)
    {
        if (!Directory.Exists(root) || SafeFs.IsReparsePoint(root)) return;
        var archivedByFolder = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, kind == SessionKind.Cowork ? "*.json" : "local_*.json", Deep).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
        {
            c.ThrowIfSet();
            var rel = Path.GetRelativePath(root, file);
            var segments = rel.Split('\\', '/');
            if (kind == SessionKind.Cowork && segments.Any(s => s is "skills-plugin" or "rpm")) continue;
            var rec = DesktopRecordReader.Read(file);
            if (rec == null) continue;
            var dir = Path.GetDirectoryName(file)!;
            if (!archivedByFolder.TryGetValue(dir, out var archivedSet))
                archivedByFolder[dir] = archivedSet = DesktopRecordReader.ReadArchived(Path.Combine(dir, "archived-sessions.idx"));
            var folder = segments.Length > 1 ? string.Join(Path.DirectorySeparatorChar, segments[..^1]) : null;

            string? primary = null;
            long bytes = 0;
            var found = new List<string>();
            var located = new List<string>();
            if (config != null)
                foreach (var id in rec.TranscriptIds)
                {
                    referenced.Add(id);
                    var path = Locate(config, id, rec.Cwd, rec.OriginCwd, transcripts);
                    if (path == null) continue;
                    primary ??= path;
                    found.Add(id);
                    if (transcripts.TryGetValue(id, out var copies)) located.AddRange(copies);
                    else located.Add(path);
                    bytes += Size(path);
                }
            var entry = primary != null ? Scan(primary, full: false, c).Entrypoint : null;
            var cwd = rec.Cwd ?? rec.OriginCwd;
            int? deletes = kind == SessionKind.Cowork
                ? (retention.DesktopSessionCleanupPeriodDays > 0 ? Days(retention.DesktopSessionCleanupPeriodDays, rec.LastActivityUtc) : null)
                : primary != null ? DeletesIn(entry, rec.LastActivityUtc, retention) : null;
            list.Add(new SessionInfo(p.Id, kind, rec.SessionId, rec.CliSessionId, cwd, rec.Title, rec.CreatedUtc, rec.LastActivityUtc, rec.Model,
                rec.IsArchived || archivedSet.Contains(rec.SessionId), IsHidden(folder, a), folder, primary, bytes,
                kind == SessionKind.DesktopCode && primary == null, cwd != null && !Directory.Exists(cwd), deletes, found) { RecordPath = file, TranscriptPaths = located });
        }
    }

    // <config>\projects\<Encode(cwd)>\<id>.jsonl, else <Encode(originCwd)>, else wherever the index found that file name.
    private static string? Locate(string config, string id, string? cwd, string? origin, Dictionary<string, List<string>> index)
    {
        foreach (var folder in new[] { cwd, origin })
        {
            if (string.IsNullOrEmpty(folder)) continue;
            var path = Path.Combine(config, "projects", ProjectFolderName.Encode(folder), id + ".jsonl");
            if (File.Exists(path)) return path;
        }
        return index.TryGetValue(id, out var found) ? found.OrderByDescending(File.GetLastWriteTimeUtc).First() : null;
    }

    // Every <config>\projects\<folder>\<id>.jsonl (not subagent files deeper down), built once per run.
    private Dictionary<string, List<string>> Transcripts(string config, CancelFlag c)
    {
        if (_transcriptIndex.TryGetValue(config, out var cached)) return cached;
        var index = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var projects = Path.Combine(config, "projects");
        try
        {
            if (Directory.Exists(projects))
                foreach (var folder in Directory.EnumerateDirectories(projects, "*", Flat))
                {
                    c.ThrowIfSet();
                    foreach (var file in Directory.EnumerateFiles(folder, "*.jsonl", Flat))
                    {
                        var id = Path.GetFileNameWithoutExtension(file);
                        if (!index.TryGetValue(id, out var paths)) index[id] = paths = new List<string>();
                        paths.Add(file);
                    }
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _transcriptIndex[config] = index;
        return index;
    }

    // The transcript and its session folder (subagents, tool results).
    private static long Size(string transcript)
    {
        try
        {
            var size = new FileInfo(transcript).Length;
            var folder = Path.Combine(Path.GetDirectoryName(transcript)!, Path.GetFileNameWithoutExtension(transcript));
            if (Directory.Exists(folder)) size += SafeFs.SizeOf(folder, new CancelFlag());
            return size;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static bool IsHidden(string? folder, AccountInfo a)
    {
        if (a.AccountId == null || folder == null) return false;
        var parts = folder.Split('\\', '/');
        if (!string.Equals(parts[0], a.AccountId, StringComparison.OrdinalIgnoreCase)) return true;
        return a.OrgId != null && parts.Length > 1 && !string.Equals(parts[1], a.OrgId, StringComparison.OrdinalIgnoreCase);
    }

    // Retention follows the transcript's entrypoint: Desktop and Cowork sessions are kept unless the desktop setting
    // is above 0; everything else is a CLI session, kept for cleanupPeriodDays after its last activity.
    private int? DeletesIn(string? entrypoint, DateTime? last, Retention r)
    {
        var desktop = entrypoint != null && (entrypoint.Equals("claude-desktop", StringComparison.OrdinalIgnoreCase)
                                             || entrypoint.Contains("cowork", StringComparison.OrdinalIgnoreCase)
                                             || entrypoint.Contains("local-agent", StringComparison.OrdinalIgnoreCase));
        if (desktop) return r.DesktopSessionCleanupPeriodDays > 0 ? Days(r.DesktopSessionCleanupPeriodDays, last) : null;
        return Days(r.CleanupPeriodDays, last);
    }

    private int? Days(int period, DateTime? last) =>
        last == null ? null : Math.Max(0, period - (int)Math.Floor((_now() - last.Value).TotalDays));

    private static string? CustomTitleFile(string transcript, string id)
    {
        var path = Path.Combine(Path.GetDirectoryName(transcript)!, id, "custom-title.json");
        try
        {
            if (!File.Exists(path)) return null;
            var r = new Utf8JsonReader(File.ReadAllBytes(path));
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return null;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var isTitle = r.ValueTextEquals("customTitle");
                r.Read();
                if (isTitle && r.TokenType == JsonTokenType.String) return r.GetString();
                r.Skip();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string? Short(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = Spaces().Replace(text, " ").Trim();
        if (s.Length <= 80) return s;
        var cut = char.IsHighSurrogate(s[79]) ? 79 : 80;
        return s[..cut];
    }

    // ------------------------------------------------------------------ transcript facts

    private sealed class Facts
    {
        public string? Cwd, Entrypoint, CustomTitle, FirstUserText;
        public DateTime? Created;
    }

    /// <summary>The first cwd, entrypoint and time, the first user text and the last custom title. A quick scan stops
    /// once the entrypoint and cwd are known (or after 200 lines); a full scan reads every line for the title.</summary>
    private static Facts Scan(string path, bool full, CancelFlag c)
    {
        var f = new Facts();
        var n = 0;
        try
        {
            foreach (var line in JsonlReader.ReadLines(path))
            {
                if (++n % 256 == 0) c.ThrowIfSet();
                ReadLine(line.Bytes.Span, f);
                if (!full && ((f.Entrypoint != null && f.Cwd != null) || n >= 200)) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return f;
    }

    private static void ReadLine(ReadOnlySpan<byte> json, Facts f)
    {
        try
        {
            var r = new Utf8JsonReader(json);
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return;
            string? type = null, cwd = null, entry = null, title = null, text = null;
            DateTime? time = null;
            var meta = false;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var name = r.GetString();
                r.Read();
                switch (name)
                {
                    case "type" when r.TokenType == JsonTokenType.String: type = r.GetString(); break;
                    case "cwd" when r.TokenType == JsonTokenType.String && f.Cwd == null: cwd = r.GetString(); break;
                    case "entrypoint" when r.TokenType == JsonTokenType.String && f.Entrypoint == null: entry = r.GetString(); break;
                    case "timestamp" when r.TokenType == JsonTokenType.String && f.Created == null:
                        if (r.TryGetDateTimeOffset(out var dto)) time = dto.UtcDateTime;
                        break;
                    case "customTitle" when r.TokenType == JsonTokenType.String: title = r.GetString(); break;
                    case "isMeta": meta = r.TokenType == JsonTokenType.True; break;
                    case "message" when r.TokenType == JsonTokenType.StartObject && f.FirstUserText == null: text = MessageText(ref r); break;
                    default: r.Skip(); break;
                }
            }
            f.Cwd ??= cwd;
            f.Entrypoint ??= entry;
            f.Created ??= time;
            if (type == "custom-title" && title != null) f.CustomTitle = title;
            if (type == "user" && !meta && f.FirstUserText == null && !string.IsNullOrWhiteSpace(text)) f.FirstUserText = text;
        }
        catch (JsonException) { }
    }

    // The message's text: "content" as a string, or the first {"type":"text","text":…} in a content array.
    private static string? MessageText(ref Utf8JsonReader r)
    {
        string? text = null;
        var depth = r.CurrentDepth;
        while (r.Read() && !(r.TokenType == JsonTokenType.EndObject && r.CurrentDepth == depth))
        {
            if (r.TokenType != JsonTokenType.PropertyName) continue;
            var isContent = r.CurrentDepth == depth + 1 && r.ValueTextEquals("content");
            var isText = r.CurrentDepth > depth + 1 && r.ValueTextEquals("text");
            r.Read();
            if ((isContent || isText) && r.TokenType == JsonTokenType.String) text ??= Prefix(ref r);
            else if (!isContent || r.TokenType != JsonTokenType.StartArray) r.Skip();
        }
        return text;
    }

    // A string value, or only its start when it is long (a huge pasted text must not become a huge string).
    private static string? Prefix(ref Utf8JsonReader r)
    {
        var raw = r.ValueSpan;
        if (raw.Length <= 4096) return r.GetString();
        var cut = 2048;
        while (cut > 0 && (raw[cut - 1] & 0xC0) == 0x80) cut--;      // not inside a UTF-8 sequence
        if (cut > 0 && raw[cut - 1] >= 0xC0) cut--;
        var slash = 0;
        while (slash < cut && raw[cut - 1 - slash] == (byte)'\\') slash++;
        if (slash % 2 == 1) cut--;                                    // not after a lone escape backslash
        var bytes = new byte[cut + 2];
        bytes[0] = (byte)'"';
        raw[..cut].CopyTo(bytes.AsSpan(1));
        bytes[^1] = (byte)'"';
        try
        {
            var inner = new Utf8JsonReader(bytes);
            inner.Read();
            return inner.GetString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return Encoding.UTF8.GetString(raw[..cut]);
        }
    }
}
