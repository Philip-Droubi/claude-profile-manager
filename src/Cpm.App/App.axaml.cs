// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Cpm.App.Cli;
using Cpm.App.Services;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Claude;
using Cpm.Core.Install;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Settings;

namespace Cpm.App;

public partial class App : Application
{
    /// <summary>The command line of this run (set by Program before the app starts; tests leave it empty).</summary>
    public static CliOptions Options { get; set; } = CliOptions.None;

    /// <summary>This copy's single-instance hold (set by Program for a normal start).</summary>
    public static SingleInstance? Single { get; set; }

    /// <summary>The exit code of --uninstall.</summary>
    public static int ExitCode { get; private set; }

    // Demo mode reads and writes nothing on this PC, settings included.
    private AppSettings? _settings;
    private AppServices? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var o = Options;
            if (o.Uninstall)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _ = RunUninstallAsync(desktop, o);
                base.OnFrameworkInitializationCompleted();
                return;
            }
            if (!o.Demo)
            {
                _services = CreateServices(o);
                _settings = _services.Settings;
            }
            L.Init(o.Lang ?? _settings?.Read("language"), AppLanguages.Open);
            ApplyTheme(o.Theme ?? _settings?.Read("theme"));
            desktop.MainWindow = CreateMainWindow();
            if (o.Updated != null) (desktop.MainWindow.DataContext as MainViewModel)?.AddLog(L.F("Updated to version {0}.", o.Updated));
            if (Single is { } single)
            {
                // A second start brings this window forward; --uninstall asks it to close.
                single.ShowRequested += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (desktop.MainWindow is not { } w) return;
                    if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                    w.Activate();
                });
                single.CloseRequested += (_, _) => Dispatcher.UIThread.Post(() => desktop.MainWindow?.Close());
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>--uninstall: the questions as dialogs, then the app exits with the result.</summary>
    private static async Task RunUninstallAsync(IClassicDesktopStyleApplicationLifetime desktop, CliOptions o)
    {
        try
        {
            var s = CreateServices(o);
            L.Init(o.Lang ?? s.Settings.Read("language"), AppLanguages.Open);
            ApplyTheme(o.Theme ?? s.Settings.Read("theme"));
            var exe = Environment.ProcessPath ?? Installer.ExeName;
            var found = await Task.Run(() => new ProfileDiscovery(s.Roots, s.Platform, s.Registry).Discover());
            var installer = new Installer(s.Hkcu, s.Roots, s.Paths, s.Platform, s.Guard(found, exe));
            ExitCode = await UninstallCommand.RunAsync(installer, new PromptUninstallUi(), CloseRunningApp, exe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await new PromptUninstallUi().ShowAsync(L.T("Uninstall Profile Manager for Claude"), e.Message);
            ExitCode = 1;
        }
        desktop.Shutdown(ExitCode);
    }

    // Asks a running copy to close and waits up to 10 seconds for it.
    private static bool CloseRunningApp()
    {
        if (!SingleInstance.IsRunning()) return true;
        SingleInstance.AskFirstToClose();
        for (var i = 0; i < 100 && SingleInstance.IsRunning(); i++) Thread.Sleep(100);
        return !SingleInstance.IsRunning();
    }

    public static void ApplyTheme(string? theme)
    {
        if (Current == null) return;
        Current.RequestedThemeVariant = theme switch
        {
            "dark" => ThemeVariant.Dark,
            "light" => ThemeVariant.Light,
            _ => ThemeVariant.Default,   // follow the system
        };
    }

    /// <summary>The real user folders, or a sandbox folder with --sandbox (tests and screenshots).</summary>
    public static AppServices CreateServices(CliOptions o)
    {
        var roots = o.Sandbox != null ? UserRoots.Sandbox(o.Sandbox) : UserRoots.FromSystem();
        var s = AppServices.Create(roots, PlatformFactory.Create(roots));
        // Only a real run writes the real registry; a sandbox keeps its own in a file.
        if (o.Sandbox == null && OperatingSystem.IsWindows()) s.Hkcu = new WindowsRegistry();
        return s;
    }

    private bool _started;

    private MainWindow CreateMainWindow()
    {
        var vm = Options.Demo || _services == null ? MainViewModel.CreateDemo() : new MainViewModel(_services);
        var w = new MainWindow(vm);
        // The profiles, then (once per run, not again for a window rebuilt in another language) a restore that did not finish.
        w.Opened += (_, _) =>
        {
            if (_started)
            {
                _ = vm.Profiles.LoadAsync();
                return;
            }
            _started = true;
            _ = vm.StartAsync();
        };
        if (_services != null && !Options.Demo && _services.Settings.Read("firstRunDone") != "1")
        {
            vm.StartFirstRun(new Services.FirstRunBackend(_services, () => vm.ReopenCommand.Execute(null)));
            vm.FirstRun!.LanguageChosen += (_, code) => w.ChooseLanguage(code);
        }
        vm.ExitRequested += (_, _) => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        if (Options.Width is int width) w.Width = width;
        else
        {
            // Opens maximized; when restored, it fits the screen instead of opening with its title bar above it.
            if (w.Screens.Primary is { } screen)
            {
                var size = MainWindow.FitToScreen(new Size(w.Width, w.Height),
                    new Size(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling));
                w.Width = size.Width;
                w.Height = size.Height;
            }
            w.WindowState = WindowState.Maximized;
        }
        w.ThemeChosen += (_, theme) => _settings?.Write("theme", theme);
        w.LanguageChosen += (_, code) =>
        {
            // Every text is translated when a view loads, so a new language means a new window.
            _settings?.Write("language", code);
            L.Init(code, AppLanguages.Open);
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
            var old = desktop.MainWindow;
            var next = CreateMainWindow();
            if (old != null) { next.Width = old.Width; next.Height = old.Height; next.Position = old.Position; next.WindowState = old.WindowState; }
            if (old?.DataContext is MainViewModel before) next.ViewModel.SelectTab(before.SelectedTab);
            desktop.MainWindow = next;
            next.Show();
            old?.Close();
        };
        return w;
    }
}
