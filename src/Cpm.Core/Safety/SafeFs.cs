// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;

namespace Cpm.Core.Safety;

/// <summary>
/// File operations that never follow a link (a junction or symlink is removed as a link, never entered) and never
/// block Claude: reads share read, write and delete access (SPEC R6).
/// </summary>
public static class SafeFs
{
    private static readonly string[] CleanNeverNames = { ".credentials.json", "Local State", "sessiondata.vhdx" };

    public static bool IsReparsePoint(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists || Directory.Exists(path)) return info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>Total size of a file or folder, without following links. Checks for cancel every 50 folders.</summary>
    public static long SizeOf(string dir, CancelFlag c)
    {
        if (File.Exists(dir)) return new FileInfo(dir).Length;
        if (!Directory.Exists(dir) || IsReparsePoint(dir)) return 0;
        long total = 0;
        var folders = 0;
        var stack = new Stack<string>();
        stack.Push(dir);
        var opts = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = 0 };
        while (stack.Count > 0)
        {
            if (++folders % 50 == 0) c.ThrowIfSet();
            var current = stack.Pop();
            try
            {
                foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos("*", opts))
                {
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (entry is DirectoryInfo) stack.Push(entry.FullName);
                    else if (entry is FileInfo f) total += f.Length;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return total;
    }

    /// <summary>
    /// Deletes a file or folder tree after the guard allows <paramref name="path"/>. Links inside are removed as links.
    /// Read-only files are made writable first. With the Clean intent, sign-in files inside are skipped, except when
    /// <paramref name="everything"/> is set (emptying the app's own quarantine, whose items are already deleted).
    /// </summary>
    public static OpCounter RemoveTree(string path, PathGuard g, GuardIntent intent, bool everything = false)
    {
        var count = new OpCounter();
        var check = g.Check(path, intent);
        if (!check.Allowed)
        {
            count.Failed++;
            count.Errors.Add(check.Reason ?? "refused");
            return count;
        }
        try
        {
            if (IsReparsePoint(path))
            {
                if (Directory.Exists(path)) Directory.Delete(path, false); else File.Delete(path);
                count.Ok++;
            }
            else if (File.Exists(path)) DeleteFile(path, count);
            else if (Directory.Exists(path)) DeleteDir(path, intent == GuardIntent.Clean && !everything, count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            count.Failed++;
            count.Errors.Add(e.Message);
        }
        return count;
    }

    public static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);

    private static void DeleteDir(string dir, bool clean, OpCounter count)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 };
        var keptSomething = false;
        foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts).ToList())
        {
            try
            {
                if (clean && (CleanNeverNames.Contains(entry.Name, StringComparer.OrdinalIgnoreCase) ||
                              (entry is DirectoryInfo && entry.Name.Equals("Network", StringComparison.OrdinalIgnoreCase))))
                {
                    keptSomething = true;
                    continue;
                }
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    if (entry is DirectoryInfo) Directory.Delete(entry.FullName, false); else File.Delete(entry.FullName);
                    count.Ok++;
                }
                else if (entry is DirectoryInfo) DeleteDir(entry.FullName, clean, count);
                else DeleteFile(entry.FullName, count);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                count.Failed++;
                count.Errors.Add(entry.FullName + ": " + e.Message);
                keptSomething = true;
            }
        }
        if (keptSomething || Directory.EnumerateFileSystemEntries(dir).Any()) return;
        var di = new DirectoryInfo(dir);
        if (di.Attributes.HasFlag(FileAttributes.ReadOnly)) di.Attributes &= ~FileAttributes.ReadOnly;
        di.Delete(false);
    }

    private static void DeleteFile(string file, OpCounter count)
    {
        var info = new FileInfo(file);
        var size = info.Length;
        if (info.IsReadOnly) info.IsReadOnly = false;
        info.Delete();
        count.Ok++;
        count.Bytes += size;
    }
}
