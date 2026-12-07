// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Paths;
using Xunit;

namespace Cpm.Tests.Archive;

public class DestinationCheckTests
{
    private static ArchiveTestBase.FakeDrives Drive(long freeGb, string format = "NTFS", bool sync = false) =>
        new() { Fact = new DriveFact(@"E:\", freeGb << 30, DriveType.Fixed, format), Sync = sync };

    [Fact]
    public void Fat32_with_file_over_4GB_is_blocked()
    {
        var (blockers, _) = DestinationCheck.Run(@"E:\Backups", 6L << 30, 5L << 30, Drive(100, "FAT32"));
        Assert.Single(blockers);
        // The backup is one file: over 4 GB in all is too much for FAT32 even when every file in it is small.
        Assert.Single(DestinationCheck.Run(@"E:\Backups", 6L << 30, 1L << 30, Drive(100, "FAT32")).Blockers);
        Assert.Empty(DestinationCheck.Run(@"E:\Backups", 3L << 30, 1L << 30, Drive(100, "FAT32")).Blockers);
        Assert.Empty(DestinationCheck.Run(@"E:\Backups", 6L << 30, 5L << 30, Drive(100, "exFAT")).Blockers);
    }

    [Fact]
    public void Low_space_is_blocked_with_numbers()
    {
        // 20 GB to write needs 20 + max(1, 2) = 22 GB; only 21 GB free.
        var (blockers, _) = DestinationCheck.Run(@"E:\Backups", 20L << 30, 1L << 20, Drive(21));
        var b = Assert.Single(blockers);
        Assert.Contains(Fmt.Size(22L << 30), b);
        Assert.Contains(Fmt.Size(21L << 30), b);
        Assert.Empty(DestinationCheck.Run(@"E:\Backups", 20L << 30, 1L << 20, Drive(23)).Blockers);
        // A small backup still keeps 1 GB spare.
        Assert.Single(DestinationCheck.Run(@"E:\Backups", 100L << 20, 1L << 20, new ArchiveTestBase.FakeDrives { Fact = new DriveFact(@"E:\", 1L << 30, DriveType.Fixed, "NTFS") }).Blockers);
    }

    [Fact]
    public void Sync_folder_gets_warning()
    {
        var (blockers, warnings) = DestinationCheck.Run(@"C:\Users\x\OneDrive\Backups", 1L << 20, 1L << 20, Drive(100, sync: true));
        Assert.Empty(blockers);
        Assert.Single(warnings);
    }

    [Fact]
    public void Real_drive_facts_spot_sync_folders_by_name()
    {
        var d = new DriveFacts();
        Assert.True(d.IsInSyncFolder(@"C:\Users\x\OneDrive - Acme\Backups"));
        Assert.True(d.IsInSyncFolder(@"C:\Users\x\Dropbox\b"));
        Assert.True(d.IsInSyncFolder(@"G:\My Drive\b"));
        Assert.False(d.IsInSyncFolder(@"D:\Claude Backups"));
    }
}
