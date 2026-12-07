// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Backup;

/// <summary>One drive as the backup-folder suggestion sees it.</summary>
public sealed record DriveFact(string Root, long FreeBytes, DriveType Type, string Format);

public static class BackupFolderSuggestion
{
    public const string FolderName = "Claude Backups";
    private const long MinFree = 10L << 30;   // a drive with less than 10 GB free is not suggested

    /// <summary>"&lt;drive&gt;\Claude Backups" on the fixed drive with the most free space that is not the system drive,
    /// so a broken Windows install does not take the backups with it; the system drive when there is no other.</summary>
    public static string Suggest(IEnumerable<DriveFact> drives, string systemDrive)
    {
        var best = drives
            .Where(d => d.Type == DriveType.Fixed && d.FreeBytes >= MinFree && !Same(d.Root, systemDrive))
            .OrderByDescending(d => d.FreeBytes)
            .FirstOrDefault();
        return Path.Combine(best?.Root ?? systemDrive, FolderName);
    }

    /// <summary>The drives of this PC (unreadable drives are skipped).</summary>
    public static IReadOnlyList<DriveFact> ThisPc()
    {
        var list = new List<DriveFact>();
        foreach (var d in DriveInfo.GetDrives())
        {
            // Only local drives: asking a sleeping network or optical drive if it is ready can block for long.
            if (d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            try
            {
                if (d.IsReady) list.Add(new DriveFact(d.RootDirectory.FullName, d.AvailableFreeSpace, d.DriveType, d.DriveFormat));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    private static bool Same(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
