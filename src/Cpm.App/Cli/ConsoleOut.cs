// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Runtime.InteropServices;

namespace Cpm.App.Cli;

/// <summary>
/// The app is a Windows GUI program, so it has no console of its own. When it is started from a terminal without
/// redirection, it borrows the terminal's console so command-line output shows. Redirected output needs nothing.
/// </summary>
internal static partial class ConsoleOut
{
    private const int AttachParentProcess = -1;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    public static void Attach()
    {
        if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected) return;
        if (AttachConsole(AttachParentProcess))
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
    }
}
