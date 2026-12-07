// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers;
using Cpm.Core.Safety;

namespace Cpm.Core.Archive;

/// <summary>Copies a JSONL file Claude may be writing: the length seen at open, cut after its last complete line.</summary>
public static class LiveCopy
{
    private const int Block = 256 * 1024;

    /// <returns>The bytes copied.</returns>
    public static long CopyCompleteLines(string source, Stream dest)
    {
        using var fs = SafeFs.OpenShared(source);
        var length = fs.Length;
        var buf = ArrayPool<byte>.Shared.Rent(Block);
        try
        {
            // Find the last '\n' before the length seen at open, reading backwards block by block.
            long cut = 0;
            for (var end = length; end > 0 && cut == 0;)
            {
                var start = Math.Max(0, end - Block);
                var n = (int)(end - start);
                fs.Position = start;
                fs.ReadExactly(buf, 0, n);
                var i = Array.LastIndexOf(buf, (byte)'\n', n - 1, n);
                if (i >= 0) cut = start + i + 1;
                end = start;
            }
            fs.Position = 0;
            var left = cut;
            while (left > 0)
            {
                var n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) throw new EndOfStreamException(Localization.L.F("The file got shorter while it was copied: {0}", source));
                dest.Write(buf, 0, n);
                left -= n;
            }
            return cut;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }
}
