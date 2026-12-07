// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;

namespace Cpm.Core.Claude;

/// <summary>
/// Whether a profile's Claude is running, from Chromium's single-instance lock in its data folder.
/// True = held (running), false = not held, null = cannot tell.
/// </summary>
public static class LockProbe
{
    private const int SharingViolation = unchecked((int)0x80070020);

    public static bool? IsHeld(string desktopData, OsKind os, Func<int, bool> pidAlive)
    {
        if (os == OsKind.Mac) return MacSingletonLock(Path.Combine(desktopData, "SingletonLock"), pidAlive);
        var path = Path.Combine(desktopData, "lockfile");
        if (!File.Exists(path)) return false;
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            return false;   // nobody holds it: a stale file from a crash
        }
        catch (IOException e) when (e.HResult == SharingViolation) { return true; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>On Mac the lock is a dangling symlink whose target text is "&lt;host&gt;-&lt;pid&gt;".</summary>
    private static bool? MacSingletonLock(string path, Func<int, bool> pidAlive)
    {
        var pid = MacLockPid(path, ReadLink);
        if (pid != null) return pidAlive(pid.Value);
        return File.Exists(path) || ReadLink(path) != null ? null : false;
    }

    /// <summary>The pid a Mac SingletonLock names ("&lt;host&gt;-&lt;pid&gt;"), or null: no lock, or not readable.</summary>
    public static int? MacLockPid(string lockPath, Func<string, string?> readLink)
    {
        try
        {
            var target = readLink(lockPath);
            if (target == null) return null;
            var dash = target.LastIndexOf('-');
            return dash >= 0 && int.TryParse(target[(dash + 1)..], out var pid) ? pid : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>A symbolic link's target text (also for a link to nothing, as Chromium's lock is), or null.</summary>
    public static string? ReadLink(string path)
    {
        try { return new FileInfo(path).LinkTarget; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
