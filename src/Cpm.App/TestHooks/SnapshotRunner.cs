// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Cpm.App.Cli;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;

namespace Cpm.App.TestHooks;

/// <summary>
/// "--snapshot &lt;png&gt; [--tab n] [--theme light|dark] [--lang code] [--width px] [--layoutcheck] [--demo]": renders
/// the window off screen with Skia, writes the PNG (and, with --layoutcheck, "&lt;png&gt;.txt" listing text that does
/// not fit, empty when all is well), then exits. No window is shown.
/// </summary>
public static class SnapshotRunner
{
    public static int Run(CliOptions o)
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        L.Init(o.Lang ?? "en", AppLanguages.Open);
        App.ApplyTheme(o.Theme ?? "light");

        // Async work (finding profiles, measuring) continues on this thread, as it does in the app.
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());
        var vm = o.Demo ? MainViewModel.CreateDemo() : new MainViewModel(App.CreateServices(o));
        var w = new MainWindow(vm) { Width = o.Width ?? 1200, Height = 760 };
        vm.SelectTab(o.Tab ?? Tab.Profiles);
        w.Show();
        if (!o.Demo)
        {
            var load = vm.Profiles.LoadAsync().ContinueWith(_ => vm.Profiles.SizesTask, TaskScheduler.Default).Unwrap();
            while (!load.IsCompleted) Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();

        var file = Path.GetFullPath(o.Snapshot!);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var frame = w.CaptureRenderedFrame())
        {
            if (frame == null) return 1;
            frame.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        if (o.LayoutCheck) File.WriteAllLines(file + ".txt", LayoutCheck.Run(w));
        w.Close();
        return 0;
    }
}
