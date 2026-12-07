// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text.Json;

namespace Cpm.Core.Archive;

/// <param name="Path">The .cpm file, or the folder of an automatic backup.</param>
/// <param name="ProfileLabel">The profiles in it, when they can be read without a password.</param>
/// <param name="Status">One of BackupCatalog's status values.</param>
public sealed record BackupEntry(string Path, string? ProfileLabel, DateTime CreatedUtc, long Bytes, bool Encrypted, string Status, bool Automatic);

/// <summary>
/// The backups the Backup &amp; move tab lists: the .cpm files in the backup folder (half-written ".partial" files are
/// not backups) and the automatic backups a Replace keeps for 7 days, newest first. Listing only opens each file's
/// manifest, so a backup whose start or directory is damaged is marked; "Check" re-reads every file.
/// </summary>
public static class BackupCatalog
{
    /// <summary>The manifest opens.</summary>
    public const string Ok = "ok";

    /// <summary>Password-protected: nothing inside can be read without the password.</summary>
    public const string Locked = "locked";

    public const string Damaged = "damaged";

    /// <summary>Made by a newer version of the app.</summary>
    public const string Newer = "newer";

    /// <summary>A folder kept by a Replace restore.</summary>
    public const string AutomaticStatus = "automatic";

    /// <summary>Every file was re-read and matched (by Check, or by the check made right after writing).</summary>
    public const string Checked = "checked";

    /// <summary>The file cannot be read just now (in use, offline in a cloud folder, no access).</summary>
    public const string Unreadable = "unreadable";

    /// <summary>Deletes the app's own half-written backups (".&lt;name&gt;.cpm.partial") that nobody is writing: what is
    /// left when the app was stopped in the middle of a backup. The writer keeps its file open for itself alone, so a file
    /// that can be opened that way is not being written (by this copy of the app or another).</summary>
    public static int RemoveStalePartials(string folder, DateTime nowUtc)
    {
        if (!Directory.Exists(folder)) return 0;
        var removed = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder))
            {
                var name = System.IO.Path.GetFileName(f);
                if (!name.StartsWith('.') || !name.EndsWith(".cpm.partial", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                    File.Delete(f);
                    removed++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* being written, or not ours to delete */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>True for a folder on a local fixed or removable drive: asking a network folder anything can block for
    /// long when it is offline, so the start-up sweep leaves those alone.</summary>
    public static bool IsLocalFolder(string folder)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) || root.StartsWith("//", StringComparison.Ordinal)) return false;
            return new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The status for an error met while reading a backup: a read failure (in use, offline in a cloud folder, a
    /// drive or share gone) is Unreadable, a newer format Newer, anything wrong with the content Damaged.</summary>
    public static string StatusOf(Exception e) =>
        e is UnsupportedFormatException ? Newer : ArchiveReader.IsReadFailure(e) ? Unreadable : Damaged;

    public static IReadOnlyList<BackupEntry> List(string backupFolder, IEnumerable<string> automaticFolders)
    {
        var list = new List<BackupEntry>();
        foreach (var file in Files(backupFolder))
            list.Add(Read(file));
        foreach (var folder in automaticFolders)
            if (Directory.Exists(folder)) list.Add(Automatic(folder));
        return list.OrderByDescending(e => e.CreatedUtc).ToList();
    }

    // Named *.cpm exactly (a Windows "*.cpm" pattern also matches "*.cpmx"), not hidden half-written files.
    private static IEnumerable<string> Files(string folder)
    {
        if (!Directory.Exists(folder)) return Array.Empty<string>();
        try
        {
            return Directory.EnumerateFiles(folder)
                .Where(f => f.EndsWith(".cpm", StringComparison.OrdinalIgnoreCase) && !System.IO.Path.GetFileName(f).StartsWith('.'))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static BackupEntry Read(string file)
    {
        var info = new FileInfo(file);
        var bytes = info.Exists ? info.Length : 0;
        var written = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
        try
        {
            if (ArchiveReader.IsEncrypted(file)) return new BackupEntry(file, null, written, bytes, true, Locked, false);
            using var r = ArchiveReader.Open(file, null);
            var label = string.Join(", ", r.Manifest.Profiles.Select(p => p.DisplayName));
            var created = r.Manifest.CreatedUtc == default ? written : DateTime.SpecifyKind(r.Manifest.CreatedUtc, DateTimeKind.Utc);
            return new BackupEntry(file, label.Length == 0 ? null : label, created, bytes, false, Ok, false);
        }
        // Whatever goes wrong marks the file (it never stops the list): a read failure as "cannot be read now", anything
        // wrong inside the file (damaged zip or manifest, odd values, cut short) as damaged.
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            return new BackupEntry(file, null, written, bytes, false, StatusOf(e), false);
        }
    }

    // "<yyyyMMdd-HHmmss>-<profile id>" (RestoreEngine names them so).
    private static BackupEntry Automatic(string folder)
    {
        var name = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'));
        var made = DateTime.MinValue;
        var dated = name.Length >= 16 && name[15] == '-' && DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out made);
        var created = dated ? made : SafeCreation(folder);
        var label = dated && name.Length > 16 ? name[16..] : name;
        return new BackupEntry(folder, label, created, Size(folder), false, AutomaticStatus, true);
    }

    private static DateTime SafeCreation(string folder)
    {
        try { return Directory.GetCreationTimeUtc(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private static long Size(string folder)
    {
        try
        {
            var walk = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return new DirectoryInfo(folder).EnumerateFiles("*", walk).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
