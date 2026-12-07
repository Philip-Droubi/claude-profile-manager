// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.App.Services;

/// <summary>Writes a Windows .ico whose entries are PNG images (supported since Windows Vista).</summary>
public static class IcoFile
{
    public static void Write(string path, IReadOnlyList<int> sizes, IReadOnlyList<byte[]> pngs)
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);                 // reserved
        w.Write((ushort)1);                 // type: icon
        w.Write((ushort)sizes.Count);
        var offset = 6 + 16 * sizes.Count;
        for (var i = 0; i < sizes.Count; i++)
        {
            var side = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);   // 0 means 256
            w.Write(side);
            w.Write(side);
            w.Write((byte)0);               // no palette
            w.Write((byte)0);               // reserved
            w.Write((ushort)1);             // planes
            w.Write((ushort)32);            // bits per pixel
            w.Write((uint)pngs[i].Length);
            w.Write((uint)offset);
            offset += pngs[i].Length;
        }
        foreach (var png in pngs) w.Write(png);
    }
}
