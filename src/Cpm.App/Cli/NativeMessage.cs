// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Runtime.InteropServices;
using Cpm.Core.Localization;

namespace Cpm.App.Cli;

/// <summary>An error box without starting the UI, for --launch (started from a shortcut, with no window).</summary>
internal static partial class NativeMessage
{
    private const uint MbOk = 0x0, MbIconError = 0x10, MbSetForeground = 0x10000;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    public static void ShowError(string text)
    {
        if (OperatingSystem.IsWindows())
            MessageBoxW(IntPtr.Zero, text, L.T("Profile Manager for Claude"), MbOk | MbIconError | MbSetForeground);
        else
            Console.Error.WriteLine(text);
    }
}
