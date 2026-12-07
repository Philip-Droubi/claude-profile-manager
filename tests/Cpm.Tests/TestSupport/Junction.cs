// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;

namespace Cpm.Tests.TestSupport;

/// <summary>Makes a directory link: a junction on Windows (no admin rights needed), a symlink on Mac.</summary>
public static class Junction
{
    public static void Create(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        if (!Directory.Exists(link)) throw new InvalidOperationException("mklink failed: " + p.StandardError.ReadToEnd());
    }
}
