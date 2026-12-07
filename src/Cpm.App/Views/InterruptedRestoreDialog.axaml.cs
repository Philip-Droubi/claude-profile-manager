// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Media;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class InterruptedRestoreDialog : Window
{
    public InterruptedRestoreDialog() : this(new InterruptedRestoreViewModel("Work", 4)) { }

    public InterruptedRestoreDialog(InterruptedRestoreViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);
        vm.CloseRequested += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Close(vm.Choice));
        Opened += (_, _) => (vm.CanFinish ? FinishButton : UndoButton).Focus();
    }
}
