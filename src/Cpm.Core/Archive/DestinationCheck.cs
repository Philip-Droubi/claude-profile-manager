// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Backup;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.Core.Archive;

/// <summary>What a backup needs to know about the drive it writes to.</summary>
public interface IDriveFacts
{
    DriveFact For(string folder);
    bool IsInSyncFolder(string folder);
}

/// <summary>Free space, FAT32 and sync folders, checked before a backup starts (SPEC R7, R8). Free space that cannot be
/// read (a network share) is a warning, not a blocker.</summary>
public static class DestinationCheck
{
    private const long Fat32Max = 4L * 1024 * 1024 * 1024 - 1;

    public static (IReadOnlyList<string> Blockers, IReadOnlyList<string> Warnings) Run(string folder, long bytes, long largestFile, IDriveFacts d)
    {
        var blockers = new List<string>();
        var warnings = new List<string>();
        var fact = d.For(folder);
        var need = bytes + Math.Max(1L << 30, bytes / 10);
        if (fact.FreeBytes == 0 && fact.Format.Length == 0)
            blockers.Add(L.F("{0} cannot be read. Connect the drive, or choose another folder.", fact.Root));
        else if (fact.FreeBytes < 0)
            warnings.Add(L.F("The free space of {0} cannot be read. Make sure it has room for about {1}.", fact.Root, Fmt.Size(need)));
        else if (fact.FreeBytes < need)
            blockers.Add(L.F("There is not enough free space on {0}. The backup needs {1} and {2} is free.",
                fact.Root, Fmt.Size(need), Fmt.Size(fact.FreeBytes)));
        if (fact.Format.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) && !fact.Format.Equals("exFAT", StringComparison.OrdinalIgnoreCase)
            && Math.Max(largestFile, bytes) > Fat32Max)
            // The backup is one file: its whole size counts (compression may make it smaller, but not surely enough).
            blockers.Add(L.F("{0} uses FAT32, which cannot hold a file over 4 GB, and this backup is one file of up to {1}. Choose a drive formatted as NTFS or exFAT.", fact.Root, Fmt.Size(Math.Max(largestFile, bytes))));
        if (d.IsInSyncFolder(folder))
            warnings.Add(L.T("This folder is synced to the cloud (OneDrive, Dropbox or Google Drive). The backup will be uploaded there too; use a password if that matters."));
        return (blockers, warnings);
    }
}

/// <summary>The real drives of this PC.</summary>
public sealed class DriveFacts : IDriveFacts
{
    private static readonly string[] SyncNames = { "OneDrive", "Dropbox", "Google Drive", "My Drive", "iCloudDrive", "iCloud Drive", "Box" };

    public DriveFact For(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder;
            // A device path to a drive (\\?\E:\, \\.\E:\) is that drive.
            if ((root.StartsWith(@"\\?\", StringComparison.Ordinal) || root.StartsWith(@"\\.\", StringComparison.Ordinal))
                && root.Length >= 6 && char.IsAsciiLetter(root[4]) && root[5] == ':')
                root = root.Substring(4, 2) + @"\";
            // A network share (\\server\share, \\?\UNC\server\share): DriveInfo cannot read it, so its free space is unknown (-1).
            else if (root.StartsWith(@"\\", StringComparison.Ordinal) || root.StartsWith("//", StringComparison.Ordinal))
                return new DriveFact(root, -1, DriveType.Network, "");
            var d = new DriveInfo(root);
            return d.IsReady ? new DriveFact(d.RootDirectory.FullName, d.AvailableFreeSpace, d.DriveType, d.DriveFormat)
                : new DriveFact(root, 0, d.DriveType, "");
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return new DriveFact(folder, 0, DriveType.Unknown, "");
        }
    }

    public bool IsInSyncFolder(string folder)
    {
        foreach (var env in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var root = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(root) && Path.GetFullPath(folder).StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return folder.Split('\\', '/').Any(seg => SyncNames.Any(n => seg.Equals(n, StringComparison.OrdinalIgnoreCase)
                                                                    || seg.StartsWith(n + " - ", StringComparison.OrdinalIgnoreCase)));
    }
}
