// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Sessions;
using Xunit;

namespace Cpm.Tests.Sessions;

public class JsonlReaderTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "cpm-jsonl-" + Guid.NewGuid().ToString("N"));

    public JsonlReaderTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, true);

    private string File(string name, string text)
    {
        var path = Path.Combine(dir, name);
        System.IO.File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static List<(long Offset, string Text)> Read(string path, bool stop = true) =>
        JsonlReader.ReadLines(path, stop).Select(l => (l.Offset, Encoding.UTF8.GetString(l.Bytes.Span))).ToList();

    [Fact]
    public void Reads_lf_and_crlf_lines()
    {
        var lines = Read(File("a.jsonl", "{\"a\":1}\n{\"b\":2}\r\n\n{\"c\":3}\r\n"));
        Assert.Equal(new[] { "{\"a\":1}", "{\"b\":2}", "{\"c\":3}" }, lines.Select(l => l.Text));
        Assert.Equal(new long[] { 0, 8, 18 }, lines.Select(l => l.Offset));
    }

    [Fact]
    public void Reads_a_3MB_single_line()
    {
        var big = "{\"text\":\"" + new string('x', 3 * 1024 * 1024) + "\"}";
        var lines = Read(File("big.jsonl", "{\"first\":1}\n" + big + "\n{\"last\":1}\n"));
        Assert.Equal(3, lines.Count);
        Assert.Equal(big.Length, lines[1].Text.Length);
        Assert.Equal("{\"last\":1}", lines[2].Text);
    }

    [Fact]
    public void Lines_longer_than_the_buffer_keep_their_offsets()
    {
        var mid = new string('m', 600 * 1024);
        var lines = Read(File("mid.jsonl", "a\n" + mid + "\nb\n"));
        Assert.Equal(new long[] { 0, 2, 2 + mid.Length + 1 }, lines.Select(l => l.Offset));
        Assert.Equal("b", lines[2].Text);
    }

    [Fact]
    public void Growing_file_stops_at_last_newline_seen_at_open()
    {
        var path = File("grow.jsonl", "{\"a\":1}\n{\"b\":2}\n{\"partial\":");
        Assert.Equal(new[] { "{\"a\":1}", "{\"b\":2}" }, Read(path).Select(l => l.Text));
        // Text added after the reader opened the file is not read.
        using var e = JsonlReader.ReadLines(path).GetEnumerator();
        Assert.True(e.MoveNext());
        System.IO.File.AppendAllText(path, "true}\n{\"c\":3}\n");
        Assert.True(e.MoveNext());
        Assert.False(e.MoveNext());
        // Without the limit, the last line is read even without a newline.
        Assert.Equal(4, Read(File("tail.jsonl", "1\n2\n3\n4"), stop: false).Count);
    }

    [Fact]
    public void File_open_for_writing_by_another_stream_is_readable()
    {
        var path = Path.Combine(dir, "live.jsonl");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        var bytes = Encoding.UTF8.GetBytes("{\"a\":1}\n{\"b\":2}\n");
        writer.Write(bytes);
        writer.Flush();
        Assert.Equal(2, Read(path).Count);
    }
}
