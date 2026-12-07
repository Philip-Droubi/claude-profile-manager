// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Media;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class BackupWizard : Window
{
    public BackupWizard() : this(new BackupWizardViewModel(TestHooks.DemoData.BackupBackend())) { }

    public BackupWizard(BackupWizardViewModel vm)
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
        // Keyboard focus follows the step: the password box, the backup's Cancel, Done.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(BackupWizardViewModel.Step) or nameof(BackupWizardViewModel.IsChecking))) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsStep1) FolderBox.Focus();
                else if (vm.IsStep2) ProtectFields.FocusPassword();
                else if (vm.IsStep3 && !vm.IsChecking)
                {
                    // After the check (also when a stopped or failed backup comes back here): Back up, else Check again.
                    if (vm.NextCommand.CanExecute(null)) NextButton.Focus();
                    else RecheckButton.Focus();
                }
                else if (vm.IsStep4) JobPanelView.FocusCancel();
                else if (vm.IsStep5) NextButton.Focus();
            });
        };
        // While the backup is written or checked, closing the window stops that first (a half-written file is deleted),
        // then the window closes by itself.
        Closing += (_, e) =>
        {
            if (!closing && !vm.RequestClose()) e.Cancel = true;
        };
    }
}
