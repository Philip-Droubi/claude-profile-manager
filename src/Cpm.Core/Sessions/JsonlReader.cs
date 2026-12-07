// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers;
using Cpm.Core.Safety;

namespace Cpm.Core.Sessions;

/// <summary>One line of a JSONL file, without its line ending. The bytes are only valid until the next line is read.</summary>
public readonly record struct JsonlLine(long Offset, ReadOnlyMemory<byte> Bytes);

/// <summary>
/// Streams the lines of a JSONL transcript that Claude may still be writing (SPEC R10: never whole files in memory).
/// Short lines come from one 256 KB buffer. A longer line is found by scanning ahead for its end, then read once:
/// into a pooled buffer up to 8 MB, otherwise into one exactly sized array that never touches the pool, so memory stays
/// near the line's own size. By default only the lines complete when the file was opened are read.
/// </summary>
public static class JsonlReader
{
    private const int BufferSize = 256 * 1024;
    private const int MaxPooledLine = 8 * 1024 * 1024;

    public static IEnumerable<JsonlLine> ReadLines(string path, bool stopAtLengthAtOpen = true)
    {
        using var fs = SafeFs.OpenShared(path);
        var limit = stopAtLengthAtOpen ? fs.Length : long.MaxValue;
        var buf = ArrayPool<byte>.Shared.Rent(BufferSize);
        byte[]? pooledLine = null;
        try
        {
            int start = 0, count = 0;
            long lineOffset = 0;   // file offset of buf[start]
            long fileRead = 0;     // file offset after the last byte read into buf
            var eof = false;
            while (true)
            {
                var idx = count > 0 ? Array.IndexOf(buf, (byte)'\n', start, count) : -1;
                if (idx >= 0)
                {
                    var len = idx - start;
                    var trimmed = len > 0 && buf[start + len - 1] == '\r' ? len - 1 : len;
                    if (trimmed > 0) yield return new JsonlLine(lineOffset, buf.AsMemory(start, trimmed));
                    start += len + 1;
                    count -= len + 1;
                    lineOffset += len + 1;
                    continue;
                }
                if (eof)
                {
                    // A last line without a newline: only read when the caller asked for the whole file.
                    if (!stopAtLengthAtOpen && count > 0)
                    {
                        var trimmed = buf[start + count - 1] == '\r' ? count - 1 : count;
                        if (trimmed > 0) yield return new JsonlLine(lineOffset, buf.AsMemory(start, trimmed));
                    }
                    yield break;
                }
                if (start > 0)
                {
                    Buffer.BlockCopy(buf, start, buf, 0, count);
                    start = 0;
                }
                if (count == buf.Length)
                {
                    // A line longer than the buffer: find its end first, then read it in one go.
                    var end = ScanForNewline(fs, fileRead, limit);
                    if (end < 0 && stopAtLengthAtOpen) yield break;
                    var lineEnd = end >= 0 ? end : Math.Min(limit, fs.Length);
                    var lineLength = lineEnd - lineOffset;
                    if (lineLength > Array.MaxLength) yield break;   // over 2 GB: not a line anyone can use
                    byte[] line;
                    if (lineLength <= MaxPooledLine)
                    {
                        if (pooledLine == null || pooledLine.Length < lineLength)
                        {
                            if (pooledLine != null) ArrayPool<byte>.Shared.Return(pooledLine);
                            pooledLine = ArrayPool<byte>.Shared.Rent((int)lineLength);
                        }
                        line = pooledLine;
                    }
                    else line = new byte[lineLength];
                    Buffer.BlockCopy(buf, 0, line, 0, count);
                    fs.Position = fileRead;
                    fs.ReadExactly(line, count, (int)(lineLength - count));
                    var n = (int)lineLength;
                    if (n > 0 && line[n - 1] == '\r') n--;
                    yield return new JsonlLine(lineOffset, line.AsMemory(0, n));
                    if (end < 0) yield break;
                    lineOffset = end + 1;
                    fileRead = end + 1;
                    count = 0;
                    continue;
                }
                var want = (int)Math.Min(buf.Length - count, limit - fileRead);
                if (want <= 0) { eof = true; continue; }
                fs.Position = fileRead;
                var got = fs.Read(buf, count, want);
                if (got <= 0) { eof = true; continue; }
                count += got;
                fileRead += got;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            if (pooledLine != null) ArrayPool<byte>.Shared.Return(pooledLine);
        }
    }

    // The file offset of the next '\n' at or after `from`, or -1 when there is none before the limit or the end.
    private static long ScanForNewline(FileStream fs, long from, long limit)
    {
        var scratch = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            fs.Position = from;
            var pos = from;
            while (pos < limit)
            {
                var got = fs.Read(scratch, 0, (int)Math.Min(scratch.Length, limit - pos));
                if (got <= 0) return -1;
                var i = Array.IndexOf(scratch, (byte)'\n', 0, got);
                if (i >= 0) return pos + i;
                pos += got;
            }
            return -1;
        }
        finally { ArrayPool<byte>.Shared.Return(scratch); }
    }
}
