// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Media;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class RestoreWizard : Window
{
    public RestoreWizard() : this(new RestoreWizardViewModel(TestHooks.DemoData.RestoreBackend(), TestHooks.DemoData.DemoBackupPath)) { }

    public RestoreWizard(RestoreWizardViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);
        var closing = false;
        vm.CloseRequested += (_, _) =>
        {
            closing = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);   // never from inside the Closing handler
        };
        CancelButton.Click += (_, _) => vm.Close();
        // Keyboard focus follows the step: the list, the password box, the progress' Cancel, Done.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(RestoreWizardViewModel.Step)) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsPickStep) FocusPick(vm);
                else if (vm.IsPasswordStep) PasswordBox.Focus();
                else if (vm.IsProgressStep) JobPanelView.FocusCancel();
                else if (vm.NextCommand.CanExecute(null)) NextButton.Focus();
            });
        };
        Opened += async (_, _) =>
        {
            await vm.Ready;
            if (vm.IsPickStep) FocusPick(vm);
        };
        // While the restore runs, closing the window stops it first (everything is put back), then the window closes.
        Closing += (_, e) =>
        {
            if (!closing && !vm.RequestClose()) e.Cancel = true;
            else vm.Forget();
        };
    }

    // The first step: the list of backups, or "Choose a file…" when the folder holds none.
    private void FocusPick(RestoreWizardViewModel vm)
    {
        if (vm.HasFiles) FileList.Focus();
        else ChooseFileButton.Focus();
    }
}
