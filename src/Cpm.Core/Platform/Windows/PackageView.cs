// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Cpm.Core.Platform.Windows;

/// <summary>
/// Programs started from inside Claude (for example from the Claude Code tab) inherit Claude's MSIX view of AppData:
/// folders Claude created are visible at their normal paths only to them (research/7, claim 2). The app must not change
/// anything from there, and can reopen itself outside through WMI.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class PackageView
{
    public static bool IsInside(string roamingAppData, string localAppData, string packageFamily)
    {
        if (ParentChainHasClaude()) return true;
        // A folder Claude created itself is visible at its real path only inside the package view; there it has
        // the same file id as its LocalCache copy.
        var real = Path.Combine(roamingAppData, "Claude");
        var twin = Path.Combine(localAppData, "Packages", packageFamily, "LocalCache", "Roaming", "Claude");
        return Directory.Exists(real) && Directory.Exists(twin) && SameFile(real, twin);
    }

    public static bool Relaunch(string exePath, string arguments)
    {
        try
        {
            using var cls = new ManagementClass(@"root\cimv2", "Win32_Process", null);
            using var inParams = cls.GetMethodParameters("Create");
            inParams["CommandLine"] = "\"" + exePath + "\"" + (arguments.Length > 0 ? " " + arguments : "");
            inParams["CurrentDirectory"] = Path.GetDirectoryName(exePath);
            using var outParams = cls.InvokeMethod("Create", inParams, null);
            if (outParams != null && Convert.ToUInt32(outParams["ReturnValue"]) == 0) return true;
        }
        catch (ManagementException) { }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
        if (arguments.Length > 0) return false;   // explorer.exe cannot pass arguments
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exePath + "\"") { UseShellExecute = false });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    private static bool ParentChainHasClaude()
    {
        var parents = Snapshot();
        var pid = Environment.ProcessId;
        for (var depth = 0; depth < 12 && parents.TryGetValue(pid, out var parent) && parent != 0; depth++)
        {
            var path = ImagePath(parent);
            if (path != null && path.Contains(@"\WindowsApps\Claude_", StringComparison.OrdinalIgnoreCase)) return true;
            pid = parent;
        }
        return false;
    }

    private static Dictionary<int, int> Snapshot()
    {
        var map = new Dictionary<int, int>();
        var snap = CreateToolhelp32Snapshot(0x2, 0);   // TH32CS_SNAPPROCESS
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32FirstW(snap, ref e)) return map;
            do map[(int)e.ProcessId] = (int)e.ParentProcessId;
            while (Process32NextW(snap, ref e));
        }
        finally { CloseHandle(snap); }
        return map;
    }

    private static string? ImagePath(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return QueryFullProcessImageNameW(h, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    private static bool SameFile(string a, string b)
    {
        static (uint, uint, uint)? Id(string p)
        {
            using var h = CreateFileW(p, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);   // FILE_FLAG_BACKUP_SEMANTICS
            if (h.IsInvalid || !GetFileInformationByHandle(h, out var info)) return null;
            return (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow);
        }
        var x = Id(a);
        return x != null && x == Id(b);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] name, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation info);
}
