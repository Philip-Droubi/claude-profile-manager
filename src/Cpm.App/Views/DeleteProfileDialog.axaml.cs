// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class DeleteProfileDialog : Window
{
    public DeleteProfileDialog() : this(DeleteProfileViewModel.ForGood("Main", () => Task.CompletedTask)) { }

    public DeleteProfileDialog(DeleteProfileViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);
        CancelButton.Click += (_, _) => Close();
        // Keyboard focus goes to Stop while the backup made first runs (everything else is locked then).
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeleteProfileViewModel.CanStop) && vm.CanStop)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => StopButton.Focus());
            // When it is over (done, failed or stopped), focus goes to Close: Stop and Delete may be gone.
            if (e.PropertyName == nameof(DeleteProfileViewModel.IsBusy) && !vm.IsBusy)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => CancelButton.Focus());
        };
        // While the backup made first and the delete run, the dialog stays: closing it would not stop them.
        Closing += (_, e) =>
        {
            if (vm.IsBusy) e.Cancel = true;
        };
        // Enter in the name box deletes only once the name matches; it never reaches a default button.
        TypedBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            vm.EnterPressed();
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            if (vm.NeedsTypedName) TypedBox.Focus();
        };
    }
}
