// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Cpm.App.TestHooks;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>The Mac build made on Windows: the .icns icon and a zip that keeps Unix file modes, so the app's
/// executable is still executable after the Mac unpacks it.</summary>
public sealed class MacPackagingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-macpkg-" + Guid.NewGuid().ToString("N"));

    public MacPackagingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Make_icon_also_writes_a_mac_icns()
    {
        AppIcon.Write(_dir);
        var icns = File.ReadAllBytes(Path.Combine(_dir, "app.icns"));
        Assert.Equal("icns", Encoding.ASCII.GetString(icns, 0, 4));
        Assert.Equal(icns.Length, BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(4)));
        var types = new List<string>();
        for (var at = 8; at < icns.Length;)
        {
            types.Add(Encoding.ASCII.GetString(icns, at, 4));
            var len = BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(at + 4));
            Assert.Equal(0x89, icns[at + 8]);   // each entry is a PNG
            at += len;
        }
        Assert.Equal(new[] { "icp4", "icp5", "icp6", "ic07", "ic08", "ic09", "ic10" }, types);
    }

    [Fact]
    public void The_mac_zip_keeps_unix_modes()
    {
        var src = Path.Combine(_dir, "mac");
        var macos = Path.Combine(src, "Profile Manager for Claude.app", "Contents", "MacOS");
        Directory.CreateDirectory(macos);
        File.WriteAllBytes(Path.Combine(macos, "ClaudeProfileManager"), new byte[] { 0xCF, 0xFA, 0xED, 0xFE, 1, 2, 3 });   // Mach-O 64
        File.WriteAllBytes(Path.Combine(macos, "libSkiaSharp.dylib"), new byte[] { 0xCA, 0xFE, 0xBA, 0xBE, 9 });   // fat Mach-O
        File.WriteAllText(Path.Combine(macos, "ClaudeProfileManager.dll"), "managed");
        File.WriteAllText(Path.Combine(src, "README.txt"), "read me");

        var zip = MacZip.Write(src);
        Assert.Equal(src + ".zip", zip);

        var modes = Modes(zip);
        Assert.Equal(Convert.ToInt32("100755", 8), modes["Profile Manager for Claude.app/Contents/MacOS/ClaudeProfileManager"]);
        Assert.Equal(Convert.ToInt32("100755", 8), modes["Profile Manager for Claude.app/Contents/MacOS/libSkiaSharp.dylib"]);
        Assert.Equal(Convert.ToInt32("100644", 8), modes["Profile Manager for Claude.app/Contents/MacOS/ClaudeProfileManager.dll"]);
        Assert.Equal(Convert.ToInt32("100644", 8), modes["README.txt"]);

        using var read = ZipFile.OpenRead(zip);   // still an ordinary zip
        Assert.Equal("read me", new StreamReader(read.GetEntry("README.txt")!.Open()).ReadToEnd());
    }

    // The Unix mode of each entry, from the central directory, which must say it was made on Unix (host 3).
    private static Dictionary<string, int> Modes(string zip)
    {
        var b = File.ReadAllBytes(zip);
        var eocd = b.Length - 22;
        while (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(eocd)) != 0x06054b50) eocd--;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(eocd + 10));
        var at = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(eocd + 16));
        var modes = new Dictionary<string, int>();
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)));
            Assert.Equal(3, b[at + 5]);   // made by: Unix
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 28));
            var extraLen = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 30));
            var commentLen = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 32));
            var external = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at + 38));
            var name = Encoding.UTF8.GetString(b, at + 46, nameLen);
            if (!name.EndsWith('/')) modes[name] = (int)(external >> 16);
            at += 46 + nameLen + extraLen + commentLen;
        }
        return modes;
    }
}
