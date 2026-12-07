// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Json;
using Cpm.Core.Paths;

namespace Cpm.Core.Sessions;

/// <summary>
/// Saves a transcript as readable Markdown (SPEC S6): "## You" and "## Claude" blocks with the text, one line per tool
/// call ("Used Edit · &lt;path&gt;"), "[image]" for images. Thinking, tool results, side chains and base64 data are
/// never written. Streams the transcript line by line.
/// </summary>
public static class MarkdownExport
{
    private const int MaxText = 256 * 1024;
    private static readonly string[] TargetKeys = { "file_path", "path", "notebook_path", "command", "pattern", "url", "query", "description" };

    public static void Write(string transcriptPath, Stream output, bool maskHome, UserRoots r)
    {
        using var w = new StreamWriter(output, new UTF8Encoding(false), 64 * 1024, leaveOpen: true) { NewLine = "\n" };
        string? lastRole = null;
        string Mask(string s) => maskHome && r.Home.Length > 0 ? s.Replace(r.Home, "~", StringComparison.OrdinalIgnoreCase) : s;
        foreach (var line in JsonlReader.ReadLines(transcriptPath))
        {
            var (role, parts) = Read(line.Bytes.Span);
            if (role == null || parts.Count == 0) continue;
            if (role != lastRole)
            {
                w.WriteLine(role == "user" ? "## You" : "## Claude");
                w.WriteLine();
                lastRole = role;
            }
            foreach (var part in parts)
            {
                w.WriteLine(Mask(part));
                w.WriteLine();
            }
        }
        w.Flush();
        // One newline at the very end, not two.
        if (output.CanSeek && output.Length >= 2)
        {
            output.Position = output.Length - 1;
            output.SetLength(output.Length - 1);
        }
    }

    // A record's role and printable parts; nothing for meta, side-chain and tool-result-only records.
    private static (string? Role, List<string> Parts) Read(ReadOnlySpan<byte> json)
    {
        var parts = new List<string>();
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return (null, parts);
            string? type = null;
            bool meta = false, side = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "type" when reader.TokenType == JsonTokenType.String: type = reader.GetString(); break;
                    case "isMeta": meta = reader.TokenType == JsonTokenType.True; break;
                    case "isSidechain": side = reader.TokenType == JsonTokenType.True; break;
                    case "message" when reader.TokenType == JsonTokenType.StartObject: Message(ref reader, parts); break;
                    default: reader.Skip(); break;
                }
            }
            if (meta || side || (type != "user" && type != "assistant")) return (null, new List<string>());
            return (type, parts);
        }
        catch (JsonException) { return (null, parts); }
    }

    private static void Message(ref Utf8JsonReader r, List<string> parts)
    {
        var depth = r.CurrentDepth;
        while (r.Read() && !(r.TokenType == JsonTokenType.EndObject && r.CurrentDepth == depth))
        {
            if (r.TokenType != JsonTokenType.PropertyName || r.CurrentDepth != depth + 1) continue;
            var isContent = r.ValueTextEquals("content");
            r.Read();
            if (!isContent) { r.Skip(); continue; }
            if (r.TokenType == JsonTokenType.String) { Add(parts, Text(ref r)); continue; }
            if (r.TokenType != JsonTokenType.StartArray) { r.Skip(); continue; }
            while (r.Read() && r.TokenType != JsonTokenType.EndArray)
            {
                if (r.TokenType == JsonTokenType.StartObject) Block(ref r, parts);
                else r.Skip();
            }
        }
    }

    // One content block: text, tool_use, image; anything else (thinking, tool_result) is left out.
    private static void Block(ref Utf8JsonReader r, List<string> parts)
    {
        string? type = null, text = null, tool = null, target = null;
        var depth = r.CurrentDepth;
        while (r.Read() && !(r.TokenType == JsonTokenType.EndObject && r.CurrentDepth == depth))
        {
            if (r.TokenType != JsonTokenType.PropertyName || r.CurrentDepth != depth + 1) continue;
            var name = r.GetString();
            r.Read();
            switch (name)
            {
                case "type" when r.TokenType == JsonTokenType.String: type = r.GetString(); break;
                case "text" when r.TokenType == JsonTokenType.String: text = Text(ref r); break;
                case "name" when r.TokenType == JsonTokenType.String: tool = r.GetString(); break;
                case "input" when r.TokenType == JsonTokenType.StartObject: target = Target(ref r); break;
                default: r.Skip(); break;
            }
        }
        switch (type)
        {
            case "text": Add(parts, text); break;
            case "image": parts.Add("[image]"); break;
            case "tool_use" when tool != null: parts.Add(target != null ? "Used " + tool + " · " + target : "Used " + tool); break;
        }
    }

    // The first of file_path, path, command, … in a tool's input, on one line.
    private static string? Target(ref Utf8JsonReader r)
    {
        var found = new Dictionary<string, string>();
        var depth = r.CurrentDepth;
        while (r.Read() && !(r.TokenType == JsonTokenType.EndObject && r.CurrentDepth == depth))
        {
            if (r.TokenType != JsonTokenType.PropertyName || r.CurrentDepth != depth + 1) continue;
            var name = r.GetString()!;
            r.Read();
            if (TargetKeys.Contains(name) && r.TokenType == JsonTokenType.String && r.ValueSpan.Length < 2000) found[name] = r.GetString()!;
            else r.Skip();
        }
        foreach (var key in TargetKeys)
            if (found.TryGetValue(key, out var v))
            {
                var one = v.ReplaceLineEndings(" ").Trim();
                return one.Length > 160 ? one[..160] + "…" : one;
            }
        return null;
    }

    private static string? Text(ref Utf8JsonReader r)
    {
        if (r.ValueSpan.Length <= MaxText) return r.GetString();
        var cut = MaxText;
        while (cut > 0 && (r.ValueSpan[cut - 1] & 0xC0) == 0x80) cut--;
        if (cut > 0 && r.ValueSpan[cut - 1] >= 0xC0) cut--;
        return Encoding.UTF8.GetString(r.ValueSpan[..cut]).Replace("\\n", "\n") + "\n\n[…]";
    }

    private static void Add(List<string> parts, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) parts.Add(text.Trim());
    }
}
