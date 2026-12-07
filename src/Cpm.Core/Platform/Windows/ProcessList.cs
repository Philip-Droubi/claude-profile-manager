// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Management;
using System.Runtime.Versioning;

namespace Cpm.Core.Platform.Windows;

/// <summary>Claude's processes with their command lines, read through WMI with a time limit (WMI can hang).</summary>
[SupportedOSPlatform("windows")]
internal static class ProcessList
{
    private const string Query =
        "SELECT ProcessId, ParentProcessId, ExecutablePath, CommandLine, CreationDate FROM Win32_Process " +
        "WHERE Name='claude.exe' OR Name='Claude.exe' OR Name='crashpad_handler.exe'";

    public static IReadOnlyList<ProcInfo> Claude(TimeSpan timeout, out bool timedOut)
    {
        var work = Task.Run(() =>
        {
            var list = new List<ProcInfo>();
            var options = new System.Management.EnumerationOptions { Timeout = timeout, ReturnImmediately = true, Rewindable = false };
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"), new ObjectQuery(Query), options);
            using var results = searcher.Get();
            foreach (var o in results)
            {
                using (o)
                {
                    DateTime? start = null;
                    if (o["CreationDate"] is string cd && cd.Length > 0)
                    {
                        try { start = ManagementDateTimeConverter.ToDateTime(cd).ToUniversalTime(); }
                        catch (ArgumentException) { }
                    }
                    list.Add(new ProcInfo(Convert.ToInt32(o["ProcessId"]), Convert.ToInt32(o["ParentProcessId"]),
                        o["ExecutablePath"] as string, o["CommandLine"] as string, start));
                }
            }
            return list;
        });
        try
        {
            if (work.Wait(timeout + TimeSpan.FromMilliseconds(500)))
            {
                timedOut = false;
                return work.Result;
            }
        }
        catch (AggregateException) { }
        timedOut = true;
        return Array.Empty<ProcInfo>();
    }
}
