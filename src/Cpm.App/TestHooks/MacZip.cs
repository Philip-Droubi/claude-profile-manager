// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Cpm.App.TestHooks;

/// <summary>
/// The Mac zip, made on Windows ("--make-mac-zip &lt;folder&gt;", run by build.ps1): the folder's contents in
/// &lt;folder&gt;.zip with Unix file modes, so the Mac's Archive Utility keeps the executables executable. Mach-O files
/// (the app and its libraries) get 755, everything else 644. A zip written on Windows says "made by MS-DOS", and the
/// Mac then ignores the modes, so each central-directory entry is marked "made by Unix" afterwards.
/// </summary>
public static class MacZip
{
    private const int Exec = 0b1_000_000_111_101_101;   // 0100755: a regular file, rwxr-xr-x
    private const int Plain = 0b1_000_000_110_100_100;  // 0100644: a regular file, rw-r--r--

    public static string Write(string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        var zip = root + ".zip";
        if (File.Exists(zip)) File.Delete(zip);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var name = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
                var entry = archive.CreateEntryFromFile(file, name, CompressionLevel.Optimal);
                entry.ExternalAttributes = (IsMachO(file) ? Exec : Plain) << 16;
            }
        }
        MarkMadeByUnix(zip);
        return zip;
    }

    private static bool IsMachO(string file)
    {
        Span<byte> magic = stackalloc byte[4];
        using var f = File.OpenRead(file);
        if (f.Read(magic) < 4) return false;
        var be = BinaryPrimitives.ReadUInt32BigEndian(magic);
        return be is 0xCFFAEDFE or 0xCEFAEDFE or 0xFEEDFACF or 0xFEEDFACE or 0xCAFEBABE;   // 64/32-bit either order, or fat
    }

    // Sets the host byte of "version made by" to 3 (Unix) in every central-directory entry.
    private static void MarkMadeByUnix(string zip)
    {
        using var f = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite);
        var tailLength = (int)Math.Min(f.Length, 22 + 65535);
        var tail = new byte[tailLength];
        f.Seek(-tailLength, SeekOrigin.End);
        f.ReadExactly(tail);
        var eocd = tail.Length - 22;
        while (eocd >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocd)) != 0x06054b50) eocd--;
        if (eocd < 0) throw new InvalidDataException("No end of central directory in " + zip);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(eocd + 10));
        long size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocd + 12));
        long start = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(eocd + 16));
        var cd = new byte[size];
        f.Seek(start, SeekOrigin.Begin);
        f.ReadExactly(cd);
        for (int i = 0, at = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(at)) != 0x02014b50) throw new InvalidDataException("Bad central directory in " + zip);
            cd[at + 5] = 3;
            at += 46 + BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(at + 28)) + BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(at + 30))
                  + BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(at + 32));
        }
        f.Seek(start, SeekOrigin.Begin);
        f.Write(cd);
    }
}
