// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Cpm.App.Services;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class MainWindow : Window, IDialogs
{
    /// <summary>The window's normal size, made to fit the screen's working area with a margin: on a 1366 x 768 screen
    /// 760 px plus the taskbar does not fit, and the title bar would open above the screen.</summary>
    internal static Size FitToScreen(Size wanted, Size workingArea) =>
        new(Math.Min(wanted.Width, Math.Max(320, workingArea.Width - 40)), Math.Min(wanted.Height, Math.Max(240, workingArea.Height - 40)));

    // Stroke icons (24 x 24 grid), drawn in the header's white.
    private const string MoonIcon = "M21 12.79A9 9 0 1 1 11.21 3A7 7 0 0 0 21 12.79Z";
    private const string SunIcon =
        "M12 7A5 5 0 1 1 12 17A5 5 0 1 1 12 7Z M12 1V3 M12 21V23 M4.22 4.22L5.64 5.64 M18.36 18.36L19.78 19.78 " +
        "M1 12H3 M21 12H23 M4.22 19.78L5.64 18.36 M18.36 5.64L19.78 4.22";

    /// <summary>Raised when the user picks another language: the app rebuilds the window in it.</summary>
    public event EventHandler<string>? LanguageChosen;

    /// <summary>Raised when the user switches the theme: "light" or "dark", for the settings.</summary>
    public event EventHandler<string>? ThemeChosen;

    public MainWindow() : this(new MainViewModel()) { }

    public MainViewModel ViewModel => (MainViewModel)DataContext!;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.Dialogs = this;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);

        // Ctrl+1 … Ctrl+7 switch tabs (Cmd on a Mac), F5 refreshes.
        var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        for (var i = 0; i < Tab.Count; i++)
            KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D1 + i, mod), Command = vm.SelectTabCommand, CommandParameter = i });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F5), Command = vm.RefreshCommand });

        LangLabel.Text = L.Name ?? "English";
        var langMenu = (MenuFlyout)LangButton.Flyout!;
        foreach (var (code, name) in AppLanguages.Available())
        {
            var item = new MenuItem { Header = name, IsEnabled = code != L.Code };
            item.Click += (_, _) => ChooseLanguage(code);
            langMenu.Items.Add(item);
        }

        ThemeButton.Click += (_, _) =>
        {
            var dark = ActualThemeVariant != ThemeVariant.Dark;
            if (Application.Current != null) Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            ThemeChosen?.Invoke(this, dark ? "dark" : "light");
        };
        ActualThemeVariantChanged += (_, _) => ShowTheme();
        ShowTheme();

        // The log strip shows its newest line: results of backups, checks and undos often appear only there.
        vm.Log.CollectionChanged += (_, e) =>
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || vm.Log.Count == 0) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (vm.Log.Count > 0) LogList.ScrollIntoView(vm.Log.Count - 1); });
        };

        // Closing while a backup (or another task) runs stops it first; the window closes once it has stopped.
        var closing = false;
        Closing += (_, e) =>
        {
            if (!closing && !vm.RequestClose()) e.Cancel = true;
        };
        vm.CloseRequested += (_, _) =>
        {
            closing = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);   // never from inside the Closing handler
        };

        // A backup file dropped on the window opens the restore wizard on it.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DroppedBackup(e) != null ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (DroppedBackup(e) is { } path) _ = ViewModel.OpenRestoreWizardAsync(path);
        });
    }

    private static string? DroppedBackup(DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files is not { Length: 1 }) return null;
        var path = files[0].TryGetLocalPath();
        return path != null && path.EndsWith(".cpm", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    /// <summary>Asks the app to rebuild the window in another language.</summary>
    public void ChooseLanguage(string code)
    {
        // The window is rebuilt in the new language, which would stop a running backup: it waits instead.
        if (ViewModel.IsBusyWithTask || ViewModel.Services?.Jobs.IsBusy == true)
        {
            ViewModel.AddLog(L.T("Wait until the running task finishes, then change the language."));
            return;
        }
        LanguageChosen?.Invoke(this, code);
    }

    public Task ShowAddProfileAsync(AddProfileViewModel vm) => new AddProfileWizard(vm).ShowDialog(TopWindow());

    public async Task<bool> ShowCloseClaudeAsync(CloseClaudeViewModel vm) =>
        await new CloseClaudeDialog(vm).ShowDialog<bool?>(TopWindow()) == true;

    public Task ShowDeleteAsync(DeleteProfileViewModel vm) => new DeleteProfileDialog(vm).ShowDialog(TopWindow());

    public Task ShowBackupWizardAsync(BackupWizardViewModel vm) => new BackupWizard(vm).ShowDialog(TopWindow());

    public Task ShowRestoreWizardAsync(RestoreWizardViewModel vm) => new RestoreWizard(vm).ShowDialog(TopWindow());

    public Task ShowMoveAsync(MoveViewModel vm) => new MovePage(vm).ShowDialog(TopWindow());

    public async Task<InterruptedChoice> ShowInterruptedRestoreAsync(InterruptedRestoreViewModel vm) =>
        await new InterruptedRestoreDialog(vm).ShowDialog<InterruptedChoice?>(TopWindow()) ?? InterruptedChoice.Later;

    public async Task<string?> PickOpenFileAsync(string title, string extension)
    {
        var files = await TopWindow().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = new[] { "*." + extension } } },
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await TopWindow().StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<bool> ShowPromptAsync(PromptViewModel vm) =>
        await new PromptDialog(vm).ShowDialog<bool?>(TopWindow()) == true;

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension)
    {
        var file = await TopWindow().StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType(extension.ToUpperInvariant()) { Patterns = new[] { "*." + extension } } },
        });
        return file?.TryGetLocalPath();
    }

    // A dialog opened from another dialog (the wizard's Close buttons) belongs to that dialog.
    private Window TopWindow() =>
        (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
            .Windows.LastOrDefault(w => w.IsActive) ?? this;

    // The button names the theme it switches to, as in Disk Cleanup Helper.
    private void ShowTheme()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        ThemeLabel.Text = dark ? L.T("LIGHT MODE") : L.T("DARK MODE");
        ThemeIcon.Data = Geometry.Parse(dark ? SunIcon : MoonIcon);
    }
}
