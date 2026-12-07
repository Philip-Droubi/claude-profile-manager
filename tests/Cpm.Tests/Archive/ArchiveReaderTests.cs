// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Text;
using Cpm.Core.Archive;
using Cpm.Core.Jobs;
using Xunit;

namespace Cpm.Tests.Archive;

public class ArchiveReaderTests : ArchiveTestBase
{
    private string Zip(string name, Action<ZipArchive> fill)
    {
        var path = Path.Combine(dest, name);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        fill(zip);
        return path;
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(Encoding.UTF8.GetBytes(text));
    }

    private const string Manifest10 = "{\"format\":\"cpm\",\"formatVersion\":\"1.0\",\"backupId\":\"b1\",\"files\":[],\"profiles\":[],\"newField\":{\"x\":1}}";

    [Fact]
    public void Flipped_byte_is_named_by_verify()
    {
        var result = Backup(Req(BackupPreset.Move, "omair"));
        string victim;
        using (var r = ArchiveReader.Open(result.ArchivePath, null))
            victim = r.Manifest.Files.Single(f => f.Rel.EndsWith("c1.jsonl")).Path;

        // Find the entry's data in the file and flip one byte of it.
        var bytes = File.ReadAllBytes(result.ArchivePath);
        var name = Encoding.UTF8.GetBytes(victim);
        var at = -1;
        for (var i = 0; i + 30 + name.Length < bytes.Length && at < 0; i++)
            if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 3 && bytes[i + 3] == 4 &&
                bytes.AsSpan(i + 30, name.Length).SequenceEqual(name))
                at = i + 30 + name.Length + BitConverter.ToUInt16(bytes, i + 28);
        Assert.True(at > 0);
        bytes[at + 5] ^= 0xFF;
        File.WriteAllBytes(result.ArchivePath, bytes);

        using var damaged = ArchiveReader.Open(result.ArchivePath, null);
        var v = damaged.Verify(new CancelFlag(), new Sink());
        Assert.False(v.Ok);
        Assert.Equal(new[] { victim }, v.Damaged);
    }

    [Fact]
    public void Zip_slip_entry_name_is_refused_on_read()
    {
        foreach (var bad in new[] { "../evil.txt", "profiles/../../evil.txt", "C:/Windows/evil.txt", "/etc/evil", "other/x.txt" })
        {
            var path = Zip(Guid.NewGuid().ToString("N") + ".cpm", z =>
            {
                Add(z, "manifest.json", Manifest10);
                Add(z, bad, "x");
            });
            Assert.Throws<DamagedArchiveException>(() => ArchiveReader.Open(path, null));
        }
        var ok = Zip("ok.cpm", z =>
        {
            Add(z, "manifest.json", Manifest10);
            Add(z, "README.txt", "hi");
            Add(z, "profiles/p/codeConfig/a.txt", "x");
        });
        using var r = ArchiveReader.Open(ok, null);
        Assert.Throws<DamagedArchiveException>(() => r.OpenEntry("../manifest.json"));
    }

    [Fact]
    public void Newer_major_format_is_refused()
    {
        var path = Zip("v2.cpm", z => Add(z, "manifest.json", "{\"format\":\"cpm\",\"formatVersion\":\"2.0\",\"backupId\":\"b\"}"));
        Assert.Throws<UnsupportedFormatException>(() => ArchiveReader.Open(path, null));
        var minor = Zip("v1-5.cpm", z => Add(z, "manifest.json", "{\"format\":\"cpm\",\"formatVersion\":\"1.5\",\"backupId\":\"b\"}"));
        using var r = ArchiveReader.Open(minor, null);   // a newer minor version still opens; unknown fields are ignored
        Assert.Equal("b", r.Manifest.BackupId);
        Assert.Throws<DamagedArchiveException>(() => ArchiveReader.Open(Zip("none.cpm", z => Add(z, "README.txt", "x")), null));
        File.WriteAllText(Path.Combine(dest, "text.cpm"), "not a zip");
        Assert.Throws<DamagedArchiveException>(() => ArchiveReader.Open(Path.Combine(dest, "text.cpm"), null));
    }

    [Fact]
    public void Damaged_zip_directory_is_reported_as_damage()
    {
        var result = Backup(Req(BackupPreset.SessionsAndSettings, "omair"));
        var bytes = File.ReadAllBytes(result.ArchivePath);
        var at = -1;
        for (var i = 0; i + 4 < bytes.Length && at < 0; i++)
            if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 1 && bytes[i + 3] == 2) at = i;
        Assert.True(at > 0);
        bytes[at + 3] = 9;   // break the first central-directory record's signature
        File.WriteAllBytes(result.ArchivePath, bytes);
        Assert.Throws<DamagedArchiveException>(() => ArchiveReader.Open(result.ArchivePath, null));
    }

    [Fact]
    public void Golden_v1_encrypted_archive_still_reads()
    {
        const string password = "golden password 2026";
        var golden = Path.Combine(AppContext.BaseDirectory, "Golden", "v1-sample-encrypted.cpm");
        if (!File.Exists(golden))
        {
            File.Copy(MakeGolden(password), Path.Combine(Path.GetTempPath(), "cpm-v1-sample-encrypted.cpm"), true);
            Assert.Fail("Golden/v1-sample-encrypted.cpm is missing. A new sample was written to %TEMP%\\cpm-v1-sample-encrypted.cpm.");
        }
        using (var fs = File.OpenRead(golden)) Assert.True(CpmCrypto.IsEncrypted(fs));
        using (var r = ArchiveReader.Open(golden, password))
        {
            Assert.Equal("1.0", r.Manifest.FormatVersion);
            Assert.True(r.Verify(new CancelFlag(), new Sink()).Ok);
            Assert.Contains(r.Manifest.Sessions, s => s.CliSessionId == "c1");
        }
        Assert.Throws<WrongPasswordException>(() => ArchiveReader.Open(golden, "not it"));
    }

    [Fact]
    public void Golden_v1_archive_still_reads()
    {
        var golden = Path.Combine(AppContext.BaseDirectory, "Golden", "v1-sample.cpm");
        if (!File.Exists(golden))
        {
            // First run of this task: make the sample. It is then copied into tests/Cpm.Tests/Golden/ and kept.
            File.Copy(MakeGolden(null), Path.Combine(Path.GetTempPath(), "cpm-v1-sample.cpm"), true);
            Assert.Fail("Golden/v1-sample.cpm is missing. A new sample was written to %TEMP%\\cpm-v1-sample.cpm.");
        }
        using var r = ArchiveReader.Open(golden, null);
        Assert.Equal("1.0", r.Manifest.FormatVersion);
        Assert.True(r.Verify(new CancelFlag(), new Sink()).Ok);
        Assert.Contains(r.Manifest.Files, f => f.Rel.EndsWith(".jsonl"));
        Assert.Contains(r.Manifest.Sessions, s => s.CliSessionId == "c1");
    }

    // A sample from a neutral folder (C:\cpm-golden\Alex) with a neutral machine name: the file is kept in the repository,
    // so it must hold nothing from the PC that made it.
    private static string MakeGolden(string? password)
    {
        var baseDir = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "cpm-golden");
        if (Directory.Exists(baseDir)) Directory.Delete(baseDir, true);
        using var g = Cpm.Tests.TestSupport.FakeHome.At(baseDir, "Alex");
        g.AddMainClaudeData();
        g.AddExtraProfile("sample");
        var project = Path.Combine(g.Roots.Home, "Projects", "shop");
        Directory.CreateDirectory(project);
        g.AddDesktopRecord(g.ExtraDesktopData("sample"), "sample-account-0001", "sample-org-0001", "r1", "c1", project, title: "Shop checkout");
        g.AddTranscript(g.ExtraConfig("sample"), project, "c1");
        var platform = new Cpm.Tests.TestSupport.FakePlatform();
        var app = new Cpm.Core.Paths.AppPaths(g.Roots, Cpm.Core.Paths.OsKind.Windows);
        var reg = new Cpm.Core.Settings.ProfileRegistry(app.RegistryFile);
        var run = new Cpm.Core.Claude.RunningDetector(platform, g.MainDesktopData);
        var sample = new Cpm.Core.Claude.ProfileDiscovery(g.Roots, platform, reg).Discover().Profiles.Single(p => p.Id == "sample");
        var dest = Path.Combine(g.Roots.Home, "Backups");
        var req = new BackupRequest(new[] { sample }, BackupPreset.Move, null, dest, password, false, false, false);
        var plan = new BackupPlanner(g.Roots, run, new Cpm.Core.Sessions.SessionIndex(g.Roots), new FakeDrives()).Plan(req);
        var result = new ArchiveWriter(reg, platform, run, app) { MemorySource = () => (8000, 100), MachineName = "SAMPLE-PC" }
            .Write(req, plan, new CancelFlag(), new Sink());
        var copy = Path.Combine(Path.GetTempPath(), password == null ? "cpm-golden-made.cpm" : "cpm-golden-made-encrypted.cpm");
        File.Copy(result.ArchivePath, copy, true);
        return copy;
    }
}
