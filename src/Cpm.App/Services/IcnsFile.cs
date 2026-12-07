// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers.Binary;
using System.Text;

namespace Cpm.App.Services;

/// <summary>A Mac .icns file made of PNG entries (macOS 10.7 and later read them), written on any system: "icns" and
/// the total length, then per entry its type, its length (with the 8-byte entry header) and the PNG, all big-endian.</summary>
public static class IcnsFile
{
    /// <summary>The PNG-entry types by side: 16, 32, 64, 128, 256, 512 and 1024 px.</summary>
    public static readonly (string Type, int Size)[] Types =
        { ("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024) };

    public static void Write(string path, Func<int, byte[]> renderPng)
    {
        var entries = Types.Select(t => (t.Type, Png: renderPng(t.Size))).ToList();
        using var f = File.Create(path);
        Span<byte> four = stackalloc byte[4];
        f.Write(Encoding.ASCII.GetBytes("icns"));
        BinaryPrimitives.WriteInt32BigEndian(four, 8 + entries.Sum(e => 8 + e.Png.Length));
        f.Write(four);
        foreach (var (type, png) in entries)
        {
            f.Write(Encoding.ASCII.GetBytes(type));
            BinaryPrimitives.WriteInt32BigEndian(four, 8 + png.Length);
            f.Write(four);
            f.Write(png);
        }
    }
}
