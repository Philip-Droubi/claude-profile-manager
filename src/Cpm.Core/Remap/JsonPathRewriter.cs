// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Cpm.Core.Claude;

namespace Cpm.Core.Remap;

/// <summary>
/// Rewrites the paths in Claude's JSON and JSONL files for a move (SPEC §11) without touching anything else: a small
/// byte-level tokenizer walks the text, keeps a stack of containers and the current key, and copies every byte it does
/// not change. A string is decoded only when its key, or its first characters, could make it a path. A changed string
/// is re-escaped in the original's style (\u escapes stay \u escapes, "\/" stays "\/"). An identity map gives
/// byte-identical files. Lines that are not valid JSON are copied as they are.
/// </summary>
public static class JsonPathRewriter
{
    /// <summary>Keys whose string value is a path wherever they appear.</summary>
    private static readonly HashSet<string> StructuralKeys = new(StringComparer.Ordinal)
    {
        "cwd", "originCwd", "relocatedCwd", "trackingPath", "coworkUserFilesPath", "gitAnchorsFolderRealpath",
        "worktreePath", "realPath", "live_cwd", "workingDirectory", "scratchpadDirectory",
        "baseRepo", "originTopLevel",   // git-worktrees.json
    };

    /// <summary>Containers whose every string value (at any depth) is a path.</summary>
    private static readonly HashSet<string> StructuralContainers = new(StringComparer.Ordinal)
    {
        "wireIngestContext", "folderPlace", "gitAnchors", "shellFolders",
    };

    // The tokenizer has no depth limit, so neither has the check (deep tool output must not skip a line's cwd).
    private static readonly JsonReaderOptions Strict = new() { CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 100_000 };
    private static readonly JsonDocumentOptions Deep = new() { MaxDepth = 100_000 };

    /// <summary>Rewrites a JSONL stream line by line, keeping every line ending; returns how many strings changed.</summary>
    public static int RewriteJsonl(Stream input, Stream output, PathMap map, RemapOptions o)
    {
        var changed = 0;
        var chunk = ArrayPool<byte>.Shared.Rent(256 * 1024);
        var line = ArrayPool<byte>.Shared.Rent(256 * 1024);
        var len = 0;
        try
        {
            int n;
            while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                var start = 0;
                while (start < n)
                {
                    var nl = Array.IndexOf(chunk, (byte)'\n', start, n - start);
                    var end = nl < 0 ? n : nl;
                    Append(ref line, ref len, chunk.AsSpan(start, end - start));
                    if (nl < 0) break;
                    WriteLine(line.AsSpan(0, len), output, map, o, ref changed);
                    output.WriteByte((byte)'\n');
                    len = 0;
                    start = nl + 1;
                }
            }
            if (len > 0) WriteLine(line.AsSpan(0, len), output, map, o, ref changed);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
            ArrayPool<byte>.Shared.Return(line);
        }
        return changed;
    }

    /// <summary>Rewrites one JSON document. <paramref name="rewriteKeysUnder"/> names a top-level object whose keys are
    /// paths: "projects" (.claude.json), "originUrls" (git-worktrees.json); "" means the root object's own keys (a
    /// backup's projects.json). Keys that would end up equal to another key are left as they were and listed in
    /// <paramref name="keyCollisions"/>, so no project's data is lost to a duplicate key.</summary>
    public static int RewriteJson(Stream input, Stream output, PathMap map, RemapOptions o, string? rewriteKeysUnder = null,
        ICollection<string>? keyCollisions = null)
    {
        using var ms = new MemoryStream();
        input.CopyTo(ms);
        var bytes = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        var changed = 0;
        var keep = map.IsEmpty || rewriteKeysUnder == null ? null : CollidingKeys(ms.ToArray(), map, rewriteKeysUnder, keyCollisions);
        var result = map.IsEmpty ? null : Rewrite(bytes, map, o, rewriteKeysUnder, ref changed, keep);
        if (result != null) output.Write(result);
        else output.Write(bytes);
        return changed;
    }

    /// <summary>Project folders that would get the same name under projects\ (Claude turns every non-letter, non-digit
    /// into "-", so C:\a_b and C:\a-b share one folder). Folder names are compared without case, as Windows does.</summary>
    public static IReadOnlyList<(string Folder, IReadOnlyList<string> Cwds)> FindCollisions(IEnumerable<string> cwds) =>
        cwds.Where(c => !string.IsNullOrWhiteSpace(c))
            .GroupBy(ProjectFolderName.Encode, StringComparer.OrdinalIgnoreCase)
            .Select(g => (ProjectFolderName.Encode(g.First()), (IReadOnlyList<string>)g.Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(x => x.Item2.Count > 1)
            .ToList();

    // The keys of the path-keyed object that must stay as they are: those whose new name would equal another key's.
    private static HashSet<string>? CollidingKeys(byte[] json, PathMap map, string keysUnder, ICollection<string>? report)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, Deep);
            var target = doc.RootElement;
            if (target.ValueKind != JsonValueKind.Object) return null;
            if (keysUnder.Length > 0 && !target.TryGetProperty(keysUnder, out target)) return null;
            if (target.ValueKind != JsonValueKind.Object) return null;
            var names = target.EnumerateObject().Select(p => p.Name).ToList();
            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in names.Select(n => (Name: n, Final: map.Map(n) ?? n)).GroupBy(x => x.Final, StringComparer.Ordinal).Where(g => g.Count() > 1))
                foreach (var (name, final) in group)
                    if (!string.Equals(name, final, StringComparison.Ordinal) && keep.Add(name)) report?.Add(name);
            return keep;
        }
        catch (JsonException) { return null; }
    }

    private static void Append(ref byte[] line, ref int len, ReadOnlySpan<byte> part)
    {
        if (len + part.Length > line.Length)
        {
            var bigger = ArrayPool<byte>.Shared.Rent(Math.Max(line.Length * 2, len + part.Length));
            line.AsSpan(0, len).CopyTo(bigger);
            ArrayPool<byte>.Shared.Return(line);
            line = bigger;
        }
        part.CopyTo(line.AsSpan(len));
        len += part.Length;
    }

    private static void WriteLine(ReadOnlySpan<byte> line, Stream output, PathMap map, RemapOptions o, ref int changed)
    {
        var cr = line.Length > 0 && line[^1] == (byte)'\r';
        var body = cr ? line[..^1] : line;
        var result = map.IsEmpty ? null : Rewrite(body, map, o, null, ref changed);
        if (result != null) output.Write(result);
        else output.Write(body);
        if (cr) output.WriteByte((byte)'\r');
    }

    private struct Frame
    {
        public bool IsObject, ExpectKey, Structural, RewriteKeys;
        public string? Key, Owner;
    }

    // The rewritten document, or null when nothing changed or the text is not valid JSON.
    private static byte[]? Rewrite(ReadOnlySpan<byte> s, PathMap map, RemapOptions o, string? keysUnder, ref int changed,
        HashSet<string>? keepKeys = null)
    {
        var stack = new List<Frame>(16);
        ArrayBufferWriter<byte>? outBuf = null;
        var copied = 0;
        var count = 0;
        string? rootKey = null;   // the current key of the root object, for "projects"
        for (var i = 0; i < s.Length; i++)
        {
            var b = s[i];
            switch (b)
            {
                case (byte)'"':
                {
                    var j = i + 1;
                    while (j < s.Length && s[j] != (byte)'"') j += s[j] == (byte)'\\' ? 2 : 1;
                    if (j >= s.Length) return null;   // a string that never ends: not JSON
                    var raw = s.Slice(i + 1, j - i - 1);
                    var top = stack.Count > 0 ? stack[^1] : default;
                    byte[]? replacement = null;
                    if (stack.Count > 0 && top.IsObject && top.ExpectKey)
                    {
                        var key = Decode(raw, out var keyStyle);
                        if (top.RewriteKeys && keepKeys?.Contains(key) != true) replacement = Splice(raw, key, keyStyle, map);
                        top.Key = key;
                        top.ExpectKey = false;
                        stack[^1] = top;
                        if (stack.Count == 1) rootKey = key;
                    }
                    else
                    {
                        var key = stack.Count == 0 ? null : top.IsObject ? top.Key : top.Owner;
                        var structural = stack.Count > 0 && (top.Structural || (top.IsObject && key != null && StructuralKeys.Contains(key)));
                        if (structural || (o.WholeValuePaths && MayStartPath(raw)) || (o.PathsInText && MayHoldPath(raw)))
                        {
                            var text = Decode(raw, out var style);
                            if (structural || o.WholeValuePaths) replacement = Splice(raw, text, style, map);
                            if (replacement == null && o.PathsInText && (!(structural || o.WholeValuePaths) || map.MapPrefix(text) == null))
                            {
                                var mapped = map.MapInText(text);
                                if (!ReferenceEquals(mapped, text) && mapped != text) replacement = Encoding.UTF8.GetBytes(Encode(mapped, style));
                            }
                        }
                    }
                    if (replacement != null)
                    {
                        outBuf ??= new ArrayBufferWriter<byte>(s.Length + 64);
                        outBuf.Write(s[copied..(i + 1)]);
                        outBuf.Write(replacement);
                        copied = j;
                        count++;
                    }
                    i = j;
                    break;
                }
                case (byte)'{':
                case (byte)'[':
                {
                    var parent = stack.Count > 0 ? stack[^1] : default;
                    var owner = stack.Count == 0 ? null : parent.IsObject ? parent.Key : parent.Owner;
                    var isObject = b == (byte)'{';
                    stack.Add(new Frame
                    {
                        IsObject = isObject,
                        ExpectKey = isObject,
                        Owner = owner,
                        Structural = stack.Count > 0 && (parent.Structural || (owner != null && StructuralContainers.Contains(owner))),
                        RewriteKeys = isObject && keysUnder != null &&
                                      (keysUnder.Length == 0 ? stack.Count == 0 : stack.Count == 1 && rootKey == keysUnder),
                    });
                    break;
                }
                case (byte)'}':
                case (byte)']':
                    if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                    break;
                case (byte)',':
                    if (stack.Count > 0 && stack[^1].IsObject)
                    {
                        var f = stack[^1];
                        f.ExpectKey = true;
                        stack[^1] = f;
                    }
                    break;
            }
        }
        if (outBuf == null) return null;
        if (!IsValidJson(s)) return null;   // never "fix" a line that was not JSON to begin with
        outBuf.Write(s[copied..]);
        changed += count;
        return outBuf.WrittenSpan.ToArray();
    }

    private static bool IsValidJson(ReadOnlySpan<byte> s)
    {
        var body = s.StartsWith("\uFEFF"u8) ? s[3..] : s;
        try
        {
            var r = new Utf8JsonReader(body, Strict);
            while (r.Read()) { }
            return r.BytesConsumed > 0;
        }
        catch (JsonException) { return false; }
    }

    // "C:", "c:", "/c/" at the start (or an escape that might decode to one). A lone "/c" is cmd's switch, not a drive.
    private static bool MayStartPath(ReadOnlySpan<byte> raw) =>
        raw.Length >= 2 && ((IsAsciiLetter(raw[0]) && raw[1] == (byte)':') ||
                            (raw.Length >= 3 && raw[0] == (byte)'/' && IsAsciiLetter(raw[1]) && (raw[2] == (byte)'/' || raw[2] == (byte)'\\')) ||
                            (raw[0] == (byte)'\\' && raw[1] == (byte)'u'));

    // The new string bytes when the whole value maps: only the mapped prefix is re-encoded; the rest of the original
    // bytes (raw non-ASCII, escapes, even invalid UTF-8) is copied as it was. Null when nothing changes.
    private static byte[]? Splice(ReadOnlySpan<byte> raw, string text, EscapeStyle style, PathMap map)
    {
        var r = map.MapPrefix(text);
        if (r == null || r.Value.Consumed < 0) return null;
        var (consumed, prefix) = r.Value;
        var offset = RawOffset(raw, consumed);
        if (offset < 0) return Encoding.UTF8.GetBytes(Encode(prefix + text[consumed..], style));   // the prefix ended inside a character
        var head = Encoding.UTF8.GetBytes(Encode(prefix, style));
        var bytes = new byte[head.Length + raw.Length - offset];
        head.CopyTo(bytes, 0);
        raw[offset..].CopyTo(bytes.AsSpan(head.Length));
        return bytes;
    }

    // The byte offset in the raw (escaped) string where the first `chars` UTF-16 characters of its decoded text end.
    private static int RawOffset(ReadOnlySpan<byte> raw, int chars)
    {
        int k = 0, c = 0;
        while (k < raw.Length && c < chars)
        {
            var b = raw[k];
            if (b == (byte)'\\')
            {
                k += k + 1 < raw.Length && raw[k + 1] == (byte)'u' ? 6 : 2;
                c++;
                continue;
            }
            var len = b < 0x80 ? 1 : b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            c += len == 4 ? 2 : 1;
            k += len;
        }
        return c == chars && k <= raw.Length ? k : -1;
    }

    private static bool MayHoldPath(ReadOnlySpan<byte> raw) => raw.IndexOf((byte)':') >= 0 || raw.IndexOf((byte)'/') >= 0;

    private static bool IsAsciiLetter(byte c) => (uint)((c | 0x20) - 'a') <= 'z' - 'a';

    // ------------------------------------------------------------------ escaping

    private sealed class EscapeStyle
    {
        public bool UnicodeForNonAscii, EscapedSlash, UpperHex;
        public readonly HashSet<char> EscapedAscii = new();
    }

    private static string Decode(ReadOnlySpan<byte> raw, out EscapeStyle style)
    {
        style = new EscapeStyle();
        if (raw.IndexOf((byte)'\\') < 0) return Encoding.UTF8.GetString(raw);
        var sb = new StringBuilder(raw.Length);
        var k = 0;
        while (k < raw.Length)
        {
            var start = k;
            while (k < raw.Length && raw[k] != (byte)'\\') k++;
            if (k > start) sb.Append(Encoding.UTF8.GetString(raw[start..k]));
            if (k >= raw.Length) break;
            var e = k + 1 < raw.Length ? raw[k + 1] : (byte)0;
            switch (e)
            {
                case (byte)'"': sb.Append('"'); k += 2; break;
                case (byte)'\\': sb.Append('\\'); k += 2; break;
                case (byte)'/': sb.Append('/'); style.EscapedSlash = true; k += 2; break;
                case (byte)'b': sb.Append('\b'); k += 2; break;
                case (byte)'f': sb.Append('\f'); k += 2; break;
                case (byte)'n': sb.Append('\n'); k += 2; break;
                case (byte)'r': sb.Append('\r'); k += 2; break;
                case (byte)'t': sb.Append('\t'); k += 2; break;
                case (byte)'u' when k + 6 <= raw.Length:
                {
                    var hex = Encoding.ASCII.GetString(raw.Slice(k + 2, 4));
                    if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)) { sb.Append('\\'); k++; break; }
                    if (hex.Any(char.IsAsciiLetterUpper)) style.UpperHex = true;
                    var ch = (char)code;
                    if (ch >= 0x80) style.UnicodeForNonAscii = true;
                    else if (ch >= 0x20 && ch != '"' && ch != '\\') style.EscapedAscii.Add(ch);
                    sb.Append(ch);
                    k += 6;
                    break;
                }
                default: sb.Append('\\'); k++; break;
            }
        }
        return sb.ToString();
    }

    // The JSON string body (without quotes) in the original's escaping style.
    private static string Encode(string value, EscapeStyle style)
    {
        var sb = new StringBuilder(value.Length + 8);
        var fmt = style.UpperHex ? "X4" : "x4";
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '/': sb.Append(style.EscapedSlash ? "\\/" : "/"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20 || (c >= 0x80 && style.UnicodeForNonAscii) || style.EscapedAscii.Contains(c))
                        sb.Append("\\u").Append(((int)c).ToString(fmt, CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }
}
