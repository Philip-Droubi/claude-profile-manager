// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Cpm.Core.Jobs;

public sealed record MemoryState(long FreeMb, long AppMb, bool IsLow);

/// <summary>
/// SPEC R10: the app asks before starting heavy work when free memory is low, and long jobs pause while the app
/// itself uses more than 500 MB. The owner's PC crashes when memory runs out.
/// </summary>
public static partial class MemoryGuard
{
    public const long LowFreeMb = 512;
    public const long HeavyAppMb = 500;

    public static MemoryState Check() => Check(Read);

    public static MemoryState Check(Func<(long freeMb, long appMb)> source)
    {
        var (free, app) = source();
        return new MemoryState(free, app, free >= 0 && free < LowFreeMb);
    }

    /// <summary>Waits while the app is heavy, collecting garbage; returns when lighter, cancelled, or after maxWait.</summary>
    public static void PauseWhileHeavy(CancelFlag c, Func<(long freeMb, long appMb)>? source = null, TimeSpan? maxWait = null)
    {
        var read = source ?? Read;
        var until = DateTime.UtcNow + (maxWait ?? TimeSpan.FromSeconds(30));
        while (!c.IsSet && read().appMb > HeavyAppMb && DateTime.UtcNow < until)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(100);
        }
    }

    private static (long freeMb, long appMb) Read()
    {
        long app;
        using (var p = Process.GetCurrentProcess()) app = p.PrivateMemorySize64 / (1024 * 1024);
        return (FreeMb(), app);
    }

    private static long FreeMb()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref s)) return (long)(s.AvailPhys / (1024 * 1024));
            }
            var info = GC.GetGCMemoryInfo();
            return Math.Max(0, (info.TotalAvailableMemoryBytes - info.MemoryLoadBytes) / (1024 * 1024));
        }
        catch (Exception) { return -1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
