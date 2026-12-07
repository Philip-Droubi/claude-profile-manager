// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Archive;
using Xunit;

namespace Cpm.Tests.Archive;

public class LiveCopyTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "cpm-live-" + Guid.NewGuid().ToString("N"));

    public LiveCopyTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void Live_copy_of_appending_file_ends_on_a_complete_line()
    {
        var path = Path.Combine(dir, "t.jsonl");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(Encoding.UTF8.GetBytes("{\"a\":1}\n{\"b\":2}\n{\"half\":"));
        writer.Flush();
        using var ms = new MemoryStream();
        var copied = LiveCopy.CopyCompleteLines(path, ms);
        Assert.Equal("{\"a\":1}\n{\"b\":2}\n", Encoding.UTF8.GetString(ms.ToArray()));
        Assert.Equal(ms.Length, copied);
    }

    [Fact]
    public void A_long_tail_without_newline_is_cut_across_blocks()
    {
        var path = Path.Combine(dir, "long.jsonl");
        File.WriteAllText(path, "x\n" + new string('y', 300_000));
        using var ms = new MemoryStream();
        LiveCopy.CopyCompleteLines(path, ms);
        Assert.Equal("x\n", Encoding.UTF8.GetString(ms.ToArray()));
        File.WriteAllText(path, new string('z', 100));
        using var none = new MemoryStream();
        Assert.Equal(0, LiveCopy.CopyCompleteLines(path, none));
    }
}
