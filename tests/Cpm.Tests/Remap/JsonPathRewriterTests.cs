// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Json;
using Cpm.Core.Remap;
using Xunit;

namespace Cpm.Tests.Remap;

public class JsonPathRewriterTests
{
    private const string Home = @"C:\Users\Alex Smith";
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "TestSupport", "Fixtures", "real-shapes");

    private static PathMap Map(params (string From, string To)[] pairs)
    {
        var m = new PathMap();
        foreach (var (f, t) in pairs) m.Add(f, t);
        return m;
    }

    private static (byte[] Bytes, int Changed) Jsonl(byte[] input, PathMap map, RemapOptions? o = null)
    {
        using var output = new MemoryStream();
        var n = JsonPathRewriter.RewriteJsonl(new MemoryStream(input), output, map, o ?? new RemapOptions());
        return (output.ToArray(), n);
    }

    private static (byte[] Bytes, int Changed) Json(byte[] input, PathMap map, RemapOptions? o = null, string? keysUnder = null)
    {
        using var output = new MemoryStream();
        var n = JsonPathRewriter.RewriteJson(new MemoryStream(input), output, map, o ?? new RemapOptions(), keysUnder);
        return (output.ToArray(), n);
    }

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static string S(byte[] b) => Encoding.UTF8.GetString(b);

    [Fact]
    public void Identity_mapping_is_byte_identical_over_fixture_corpus()
    {
        var files = Directory.GetFiles(Corpus);
        Assert.Equal(5, files.Length);
        var identity = Map((Home, Home), (@"C:\", @"C:\"));
        foreach (var file in files)
        {
            var input = File.ReadAllBytes(file);
            foreach (var o in new[] { new RemapOptions(), new RemapOptions(PathsInText: true), new RemapOptions(false, false) })
            {
                var (output, _) = file.EndsWith(".jsonl") ? Jsonl(input, identity, o)
                    : Json(input, identity, o, Path.GetFileName(file) == "claude.json" ? "projects" : null);
                Assert.True(input.AsSpan().SequenceEqual(output), Path.GetFileName(file) + " changed under an identity map");
            }
        }
    }

    [Fact]
    public void Corpus_maps_every_path_field_and_stays_valid()
    {
        var map = Map((Home, @"D:\Users\Sam"));
        var input = File.ReadAllBytes(Path.Combine(Corpus, "transcript.jsonl"));
        var (output, changed) = Jsonl(input, map);
        var lines = S(output).Split('\n');
        Assert.Equal(S(input).Split('\n').Length, lines.Length);
        JsonElement L(int i) => JsonDocument.Parse(lines[i].TrimEnd('\r').TrimStart('\ufeff')).RootElement;
        const string Shop = @"D:\Users\Sam\Projects\shop";
        Assert.Equal(Shop, L(0).GetProperty("cwd").GetString());
        Assert.Contains("see /c/Users/Alex Smith/Projects/shop/README.md", L(0).GetProperty("message").GetProperty("content").GetString());   // text stays
        var content = L(1).GetProperty("message").GetProperty("content");
        Assert.Equal(Shop + @"\src\a.ts", content[1].GetProperty("input").GetProperty("file_path").GetString());
        Assert.StartsWith("cd \"/c/Users/Alex Smith", content[2].GetProperty("input").GetProperty("command").GetString());          // a command is text
        Assert.Equal(Shop + @"\src\a.ts", L(1).GetProperty("wireToolInputs").GetProperty("t1").GetProperty("file_path").GetString());
        Assert.Equal(Shop, L(2).GetProperty("relocatedCwd").GetString());
        Assert.Equal("D:/Users/Sam/Projects/shop/src/a.ts", L(3).GetProperty("trackingPath").GetString());
        Assert.Equal(Shop + @"\src", L(3).GetProperty("backup").GetProperty("realParentDir").GetString());
        Assert.Equal("/d/Users/Sam/Projects/shop", L(4).GetProperty("wireIngestContext").GetProperty("k1").GetProperty("cwd").GetString());
        Assert.Equal(Shop + @"\notes.md", L(4).GetProperty("attachment").GetProperty("files")[0].GetProperty("path").GetString());
        Assert.Equal(@"D:\Users\Sam\Projects\café", L(5).GetProperty("cwd").GetString());
        Assert.Contains("caf\\u00e9", lines[5]);                                                                                   // still escaped
        Assert.StartsWith(@"D:\Users\Sam\.claude\projects\", L(6).GetProperty("toolUseResult").GetProperty("transcriptDir").GetString());
        Assert.Equal("ok " + Home + @"\Projects\shop", L(6).GetProperty("toolUseResult").GetProperty("stdout").GetString());       // text stays
        Assert.Equal(@"C:\Users\Alex Smithson\elsewhere", L(7).GetProperty("cwd").GetString());                                     // a neighbour folder
        Assert.True(changed >= 12, "changed " + changed);

        var record = Json(File.ReadAllBytes(Path.Combine(Corpus, "local_r1.json")), map);
        using var doc = JsonDocument.Parse(record.Bytes);
        var r = doc.RootElement;
        Assert.Equal(@"D:\Users\Sam\Projects\shop", r.GetProperty("cwd").GetString());
        Assert.Equal(@"D:\Users\Sam\Projects\shop", r.GetProperty("folderPlace").GetProperty("origin").GetProperty("path").GetString());
        Assert.Equal("D:/Users/Sam/Projects/shop/web", r.GetProperty("shellFolders")[1].GetString());
        Assert.Equal(@"D:\Users\Sam\Projects\shop\.git", r.GetProperty("gitAnchors")[0].GetProperty("gitDir").GetString());
        Assert.Equal("Shop checkout in " + Home + @"\Projects\shop", r.GetProperty("title").GetString());   // text: untouched
        Assert.Contains("\r\n", S(record.Bytes));                                                          // CRLF kept
    }

    [Fact]
    public void Structural_keys_are_rewritten_even_with_whole_value_paths_off()
    {
        var map = Map((Home, @"D:\Sam"));
        var line = B("{\"cwd\":\"C:\\\\Users\\\\Alex Smith\\\\p\",\"file_path\":\"C:\\\\Users\\\\Alex Smith\\\\p\\\\a.ts\",\"shellFolders\":[\"C:\\\\Users\\\\Alex Smith\\\\q\"]}\n");
        var (output, changed) = Jsonl(line, map, new RemapOptions(WholeValuePaths: false));
        Assert.Equal("{\"cwd\":\"D:\\\\Sam\\\\p\",\"file_path\":\"C:\\\\Users\\\\Alex Smith\\\\p\\\\a.ts\",\"shellFolders\":[\"D:\\\\Sam\\\\q\"]}\n", S(output));
        Assert.Equal(2, changed);
    }

    [Fact]
    public void Maps_home_with_space_and_arabic_target()
    {
        var map = Map((@"C:\Users\Test User", @"C:\Users\أحمد"));
        var (output, _) = Jsonl(B("{\"cwd\":\"C:\\\\Users\\\\Test User\\\\p\",\"n\":1}\n"), map);
        Assert.Equal("{\"cwd\":\"C:\\\\Users\\\\أحمد\\\\p\",\"n\":1}\n", S(output));
        using var doc = JsonDocument.Parse(output.AsMemory(0, output.Length - 1));
        Assert.Equal(@"C:\Users\أحمد\p", doc.RootElement.GetProperty("cwd").GetString());
    }

    [Fact]
    public void Projects_keys_in_claude_json_map()
    {
        var map = Map((Home, @"D:\Sam"));
        var input = File.ReadAllBytes(Path.Combine(Corpus, "claude.json"));
        var (output, _) = Json(input, map, keysUnder: "projects");
        using var doc = JsonDocument.Parse(output);
        var keys = doc.RootElement.GetProperty("projects").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(new[] { "D:/Sam/Projects/shop", "D:/Sam/Projects/other", "D:/Elsewhere/x" }, keys);
        Assert.Equal(new[] { "numStartups", "projects", "tipsHistory", "oauthAccount" }, doc.RootElement.EnumerateObject().Select(p => p.Name));
        // Without the key option, the keys stay.
        Assert.Contains("C:/Users/Alex Smith/Projects/shop", S(Json(input, map).Bytes));
        // A backup's projects.json is the map itself: its top-level keys.
        var projectsOnly = B("{\"C:/Users/Alex Smith/x\":{\"a\":1},\"E:/y\":{}}");
        Assert.Equal("{\"D:/Sam/x\":{\"a\":1},\"E:/y\":{}}", S(Json(projectsOnly, map, keysUnder: "").Bytes));
    }

    [Fact]
    public void Text_paths_untouched_unless_option_on()
    {
        var map = Map((@"C:\React", @"D:\Code"));
        var line = B("{\"type\":\"user\",\"message\":{\"content\":\"Edited C:\\\\React\\\\x\\\\a.ts today\"}}\n");
        Assert.Equal(line, Jsonl(line, map).Bytes);
        var (on, changed) = Jsonl(line, map, new RemapOptions(PathsInText: true));
        Assert.Equal("{\"type\":\"user\",\"message\":{\"content\":\"Edited D:\\\\Code\\\\x\\\\a.ts today\"}}\n", S(on));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Unicode_escaped_source_stays_escaped()
    {
        var map = Map((@"C:\Users\René", @"C:\Users\Zoë"));
        var (output, _) = Jsonl(B("{\"cwd\":\"C:\\\\Users\\\\Ren\\u00e9\\\\p\",\"t\":\"\\u00e9\"}\n"), map);
        Assert.Equal("{\"cwd\":\"C:\\\\Users\\\\Zo\\u00eb\\\\p\",\"t\":\"\\u00e9\"}\n", S(output));
        var raw = Jsonl(B("{\"cwd\":\"C:\\\\Users\\\\René\\\\p\"}\n"), map).Bytes;
        Assert.Equal("{\"cwd\":\"C:\\\\Users\\\\Zoë\\\\p\"}\n", S(raw));   // a raw UTF-8 source stays raw
    }

    [Fact]
    public void Escaped_slashes_and_quotes_survive_a_rewrite()
    {
        var map = Map((@"C:\a", @"D:\b"));
        var (output, _) = Jsonl(B("{\"path\":\"C:\\/a\\/x\",\"q\":\"say \\\"hi\\\"\"}\n"), map);
        Assert.Equal("{\"path\":\"D:\\/b\\/x\",\"q\":\"say \\\"hi\\\"\"}\n", S(output));
    }

    [Fact]
    public void Line_count_and_order_unchanged()
    {
        var map = Map((@"C:\a", @"D:\b"));
        var input = B("{\"cwd\":\"C:\\\\a\"}\r\n\n{\"cwd\":\"C:\\\\a\\\\1\"}\nnot json at all C:\\a\r\n{\"broken\":\"C:\\\\a\n{\"cwd\":\"C:\\\\a\"}");
        var (output, changed) = Jsonl(input, map);
        Assert.Equal("{\"cwd\":\"D:\\\\b\"}\r\n\n{\"cwd\":\"D:\\\\b\\\\1\"}\nnot json at all C:\\a\r\n{\"broken\":\"C:\\\\a\n{\"cwd\":\"D:\\\\b\"}", S(output));
        Assert.Equal(3, changed);
    }

    [Fact]
    public void Long_lines_are_rewritten_whole()
    {
        var map = Map((@"C:\a", @"D:\b"));
        var big = new string('x', 3 * 1024 * 1024);
        var (output, changed) = Jsonl(B("{\"t\":\"" + big + "\",\"cwd\":\"C:\\\\a\"}\n"), map);
        Assert.Equal(1, changed);
        Assert.EndsWith(",\"cwd\":\"D:\\\\b\"}\n", S(output));
    }

    [Fact]
    public void Collision_detected_for_underscore_vs_dash()
    {
        var collisions = JsonPathRewriter.FindCollisions(new[] { @"C:\a_b", @"C:\a-b", @"C:\other", @"c:\A_B", @"C:\a_b" });
        var c = Assert.Single(collisions);
        Assert.Equal("C--a-b", c.Folder);
        Assert.Equal(2, c.Cwds.Count);   // C:\a_b (and its other spellings) and C:\a-b
        Assert.Empty(JsonPathRewriter.FindCollisions(new[] { @"C:\x", @"c:\X" }));   // one folder in two spellings
    }

    [Fact]
    public void Projects_keys_that_would_collide_are_left_unchanged_and_reported()
    {
        var map = Map((@"C:\Users\al", @"D:\Users\sam"));
        var input = B("{\"projects\":{\"C:/Users/al/x\":{\"a\":1},\"c:/Users/al/x\":{\"a\":2},\"C:/Users/al/y\":{},\"D:/Users/sam/z\":{},\"C:/Users/al/z\":{}}}");
        var collisions = new List<string>();
        using var output = new MemoryStream();
        JsonPathRewriter.RewriteJson(new MemoryStream(input), output, map, new RemapOptions(), "projects", collisions);
        Assert.Equal("{\"projects\":{\"C:/Users/al/x\":{\"a\":1},\"c:/Users/al/x\":{\"a\":2},\"D:/Users/sam/y\":{},\"D:/Users/sam/z\":{},\"C:/Users/al/z\":{}}}", S(output.ToArray()));
        Assert.Equal(new[] { "C:/Users/al/x", "C:/Users/al/z", "c:/Users/al/x" }, collisions.OrderBy(c => c, StringComparer.Ordinal));
        using var doc = JsonDocument.Parse(output.ToArray());
        var names = doc.RootElement.GetProperty("projects").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Deeply_nested_line_still_rewrites_cwd()
    {
        var map = Map((@"C:\a", @"D:\b"));
        var deep = new string('[', 70) + new string(']', 70);
        var (output, changed) = Jsonl(B("{\"cwd\":\"C:\\\\a\",\"x\":" + deep + "}\n"), map);
        Assert.Equal(1, changed);
        Assert.StartsWith("{\"cwd\":\"D:\\\\b\",", S(output));
    }

    [Fact]
    public void Rewrite_keeps_suffix_bytes_exact()
    {
        var map = Map((@"C:\a", @"D:\b"));
        var (output, _) = Jsonl(B("{\"cwd\":\"C:\\\\a\\\\é \\ud83d \\u00E9\"}\n"), map);
        Assert.Equal("{\"cwd\":\"D:\\\\b\\\\é \\ud83d \\u00E9\"}\n", S(output));
        // An invalid UTF-8 byte after the path stays as it was.
        var raw = B("{\"cwd\":\"C:\\\\a\\\\").Concat(new byte[] { 0xC3, (byte)'x' }).Concat(B("\"}\n")).ToArray();
        var (bytes, _) = Jsonl(raw, map);
        Assert.Equal(B("{\"cwd\":\"D:\\\\b\\\\").Concat(new byte[] { 0xC3, (byte)'x' }).Concat(B("\"}\n")).ToArray(), bytes);
    }

    [Fact]
    public void Cmd_switch_is_not_a_drive_path()
    {
        var map = Map((@"C:\", @"D:\"));
        var input = B("{\"mcpServers\":{\"fs\":{\"command\":\"cmd\",\"args\":[\"/c\",\"npx\",\"C:\\\\data\"]}}}");
        Assert.Equal("{\"mcpServers\":{\"fs\":{\"command\":\"cmd\",\"args\":[\"/c\",\"npx\",\"D:\\\\data\"]}}}", S(Json(input, map).Bytes));
    }

    [Fact]
    public void Git_worktrees_in_the_real_shape_move_completely()
    {
        var map = Map((Home, @"D:\Users\Sam"));
        var input = File.ReadAllBytes(Path.Combine(Corpus, "git-worktrees.json"));
        var (output, _) = Json(input, map, keysUnder: "originUrls");
        var text = S(output);
        Assert.DoesNotContain("Alex Smith", text);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(@"D:\Users\Sam\Projects\shop", doc.RootElement.GetProperty("originUrls").EnumerateObject().Single().Name);
        var w1 = doc.RootElement.GetProperty("worktrees").GetProperty("w1");
        Assert.Equal(@"D:\Users\Sam\Projects\shop", w1.GetProperty("baseRepo").GetString());
        // Even with whole-value paths off, the worktree's repository fields move (they only ever hold paths).
        var (off, _) = Json(input, map, new RemapOptions(WholeValuePaths: false), "originUrls");
        using var doc2 = JsonDocument.Parse(off);
        Assert.Equal(@"D:\Users\Sam\Projects\shop", doc2.RootElement.GetProperty("worktrees").GetProperty("w1").GetProperty("baseRepo").GetString());
        Assert.Equal(@"D:\Users\Sam\Projects\shop", doc2.RootElement.GetProperty("worktrees").GetProperty("w1").GetProperty("originTopLevel").GetString());
    }
}
