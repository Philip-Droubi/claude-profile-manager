// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;

namespace Cpm.Core.Sessions;

/// <summary>The fields the app uses from a Code-tab record (local_*.json) or a Cowork record.</summary>
public sealed record DesktopRecord(string SessionId, string? CliSessionId, string? LastAssistantCliSessionId,
    IReadOnlyList<string> PriorCliSessionIds, string? Cwd, string? OriginCwd, string? Title, DateTime? CreatedUtc,
    DateTime? LastActivityUtc, string? Model, bool IsArchived)
{
    /// <summary>Every transcript id the record points to: current, last assistant, then earlier ones.</summary>
    public IEnumerable<string> TranscriptIds =>
        new[] { CliSessionId, LastAssistantCliSessionId }.Concat(PriorCliSessionIds)
            .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).Distinct(StringComparer.Ordinal);
}

/// <summary>Reads records with Utf8JsonReader: only the listed top-level fields, every other value skipped unread.</summary>
public static class DesktopRecordReader
{
    private static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static DesktopRecord? Read(string path)
    {
        try { return Parse(File.ReadAllBytes(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static DesktopRecord? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var r = new Utf8JsonReader(json, Options);
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return null;
            string? id = null, cli = null, lastCli = null, cwd = null, origin = null, title = null, model = null;
            DateTime? created = null, last = null;
            var archived = false;
            var prior = new List<string>();
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var name = r.GetString();
                r.Read();
                switch (name)
                {
                    case "sessionId": id = Str(ref r); break;
                    case "cliSessionId": cli = Str(ref r); break;
                    case "lastAssistantCliSessionId": lastCli = Str(ref r); break;
                    case "cwd": cwd = Str(ref r); break;
                    case "originCwd": origin = Str(ref r); break;
                    case "title": title = Str(ref r); break;
                    case "model": model = Str(ref r); break;
                    case "createdAt": created = Time(ref r); break;
                    case "lastActivityAt": last = Time(ref r); break;
                    case "isArchived": archived = r.TokenType == JsonTokenType.True; break;
                    case "priorCliSessionIds":
                        if (r.TokenType == JsonTokenType.StartArray)
                        {
                            while (r.Read() && r.TokenType != JsonTokenType.EndArray)
                                if (r.TokenType == JsonTokenType.String && r.GetString() is { Length: > 0 } p) prior.Add(p);
                                else r.Skip();
                        }
                        else r.Skip();
                        break;
                    default: r.Skip(); break;
                }
            }
            return id == null ? null : new DesktopRecord(id, cli, lastCli, prior, cwd, origin, title, created, last, model, archived);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The record ids listed in archived-sessions.idx ({"v":1,"archived":["local_…"]}).</summary>
    public static IReadOnlySet<string> ReadArchived(string idxPath)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(idxPath)) return set;
            var r = new Utf8JsonReader(File.ReadAllBytes(idxPath), Options);
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return set;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var isList = r.ValueTextEquals("archived");
                r.Read();
                if (isList && r.TokenType == JsonTokenType.StartArray)
                {
                    while (r.Read() && r.TokenType != JsonTokenType.EndArray)
                        if (r.TokenType == JsonTokenType.String) set.Add(r.GetString()!);
                        else r.Skip();
                }
                else r.Skip();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return set;
    }

    private static string? Str(ref Utf8JsonReader r)
    {
        if (r.TokenType == JsonTokenType.String) return r.GetString();
        r.Skip();
        return null;
    }

    // Times are Unix milliseconds; an ISO string is accepted too.
    private static DateTime? Time(ref Utf8JsonReader r)
    {
        if (r.TokenType == JsonTokenType.Number && r.TryGetInt64(out var ms))
            return ms is > 0 and < 253402300799999 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : null;
        if (r.TokenType == JsonTokenType.String && r.TryGetDateTimeOffset(out var dto)) return dto.UtcDateTime;
        r.Skip();
        return null;
    }
}
