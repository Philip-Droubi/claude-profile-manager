// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Xunit;

namespace Cpm.Tests.Archive;

public class BackupCatalogTests : ArchiveTestBase
{
    [Fact]
    public void Catalog_lists_newest_first_and_marks_damaged()
    {
        var older = Backup(Req(BackupPreset.SessionsAndSettings, "omair"));
        var newer = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { Password = "pw-1234", PasswordHint = "the usual" });
        var broken = Path.Combine(dest, "Broken.cpm");
        File.WriteAllBytes(broken, new byte[] { (byte)'P', (byte)'K', 3, 4, 1, 2, 3 });
        File.SetLastWriteTimeUtc(broken, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(dest, ".omair 2026-11-23 1000.abc123.cpm.partial"), "half");
        File.WriteAllText(Path.Combine(dest, "notes.txt"), "not a backup");
        File.WriteAllText(Path.Combine(dest, "old.cpmx"), "not a backup either");
        var auto = Path.Combine(app.AutomaticBackupsDir, "20210314-101500-omair");
        h.Write(Path.Combine(auto, "desktopData", "a.json"), "12345");
        h.Write(Path.Combine(auto, "codeConfig", "b.json"), "123");

        var list = BackupCatalog.List(dest, new[] { auto });

        Assert.Equal(new[] { newer.ArchivePath, older.ArchivePath, auto, broken }, list.Select(e => e.Path));
        var plain = list[1];
        Assert.False(plain.Encrypted);
        Assert.Equal("omair", plain.ProfileLabel);
        Assert.Equal(BackupCatalog.Ok, plain.Status);
        Assert.Equal(new FileInfo(older.ArchivePath).Length, plain.Bytes);
        Assert.False(plain.Automatic);

        var locked = list[0];
        Assert.True(locked.Encrypted);
        Assert.Null(locked.ProfileLabel);          // its manifest is behind the password
        Assert.Equal(BackupCatalog.Locked, locked.Status);

        var automatic = list[2];
        Assert.True(automatic.Automatic);
        Assert.Equal("omair", automatic.ProfileLabel);
        Assert.Equal(new DateTime(2021, 3, 14, 10, 15, 0, DateTimeKind.Utc), automatic.CreatedUtc);
        Assert.Equal(8, automatic.Bytes);
        Assert.Equal(BackupCatalog.AutomaticStatus, automatic.Status);

        Assert.Equal(BackupCatalog.Damaged, list[3].Status);
    }

    [Fact]
    public void Catalog_of_a_missing_folder_is_empty()
    {
        Assert.Empty(BackupCatalog.List(Path.Combine(dest, "nope"), new[] { Path.Combine(dest, "gone") }));
    }

    [Fact]
    public void Hint_is_kept_in_the_header_only_when_typed()
    {
        var with = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { Password = "pw-1234", PasswordHint = "the usual" });
        var without = Backup(Req(BackupPreset.SessionsAndSettings, "omair") with { Password = "pw-1234", PasswordHint = "  " });
        Assert.Equal("the usual", ArchiveReader.ReadHint(with.ArchivePath));
        Assert.Null(ArchiveReader.ReadHint(without.ArchivePath));
        using var r = ArchiveReader.Open(with.ArchivePath, "pw-1234");
        Assert.True(r.Verify(new Cpm.Core.Jobs.CancelFlag(), new Sink()).Ok);
    }
}
