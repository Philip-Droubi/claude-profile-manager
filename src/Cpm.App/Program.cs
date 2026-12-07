// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Cpm.App.Cli;
using Cpm.App.Services;
using Cpm.App.TestHooks;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;
using Cpm.Core.Update;

namespace Cpm.App;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    public static int Main(string[] args)
    {
        CliOptions o;
        try { o = CliOptions.Parse(args); }
        catch (ArgumentException e)
        {
            ConsoleOut.Attach();
            Console.Error.WriteLine(e.Message);
            return 2;
        }

        // Command-line modes run before any window exists, and before the single-instance mutex.
        if (o.DiagnoseView != null)
        {
            var platform = PlatformFactory.Create(UserRoots.FromSystem());
            File.WriteAllText(o.DiagnoseView, "inside=" + platform.IsInsideClaudePackageView().ToString().ToLowerInvariant());
            return 0;
        }
        if (o.RelaunchOutside != null)
        {
            var platform = PlatformFactory.Create(UserRoots.FromSystem());
            return platform.RelaunchOutsideClaude(Environment.ProcessPath!, o.RelaunchOutside) ? 0 : 1;
        }
        if (o.MakeIcon != null)
        {
            AppIcon.Write(o.MakeIcon);
            return 0;
        }
        if (o.MakeMacZip != null)   // build.ps1: the Mac zip, with Unix file modes
        {
            MacZip.Write(o.MakeMacZip);
            return 0;
        }
        // Fast path: --launch and --list run without the UI (a shortcut must open Claude quickly).
        if (o.Launch != null || o.List)
        {
            var roots = o.Sandbox != null ? UserRoots.Sandbox(o.Sandbox) : UserRoots.FromSystem();
            var platform = PlatformFactory.Create(roots);
            var settings = new AppSettings(new AppPaths(roots, platform.Os).SettingsFile);
            L.Init(o.Lang ?? settings.Read("language"), AppLanguages.Open);
            if (o.Launch != null) return LaunchCommand.Run(o.Launch, roots, platform);
            ConsoleOut.Attach();
            var found = new ProfileDiscovery(roots, platform, new ProfileRegistry(new AppPaths(roots, platform.Os).RegistryFile)).Discover();
            Console.Out.Write(o.Json ? ListCommand.Json(found, withAccount: false) : ListCommand.Text(found));
            Console.Out.Flush();
            return 0;
        }
        if (o.Snapshot != null) return SnapshotRunner.Run(o);
        // Profile launch shortcuts target this same executable with per-profile icons.
        // Give windows opened by the manager their own taskbar group.
        if (OperatingSystem.IsWindows()) SetCurrentProcessExplicitAppUserModelID("PhilipDroubi.ClaudeProfileManager");
        if (o.Uninstall)
        {
            App.Options = o;
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return App.ExitCode;
        }

        // One copy at a time: a second start brings the first window forward.
        using var single = SingleInstance.TryAcquire();
        if (single == null)
        {
            SingleInstance.AskFirstToShow();
            return 0;
        }
        Updater.DeleteOldCopy(Environment.ProcessPath);
        App.Options = o;
        App.Single = single;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>False for the switches that run without the app's window (--launch, --list, --uninstall, --snapshot
    /// and the hidden ones): they skip the single-instance mutex.</summary>
    internal static bool UsesSingleInstance(CliOptions o) =>
        o.Launch == null && !o.List && !o.Uninstall && o.Snapshot == null && o.DiagnoseView == null && o.RelaunchOutside == null && o.MakeIcon == null
        && o.MakeMacZip == null;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
