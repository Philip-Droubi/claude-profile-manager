// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Cpm.App.ViewModels;

namespace Cpm.App.Views;

public partial class BackupView : UserControl
{
    private BackupViewModel? _vm;

    public BackupView()
    {
        InitializeComponent();
        // After an undo the list is rebuilt and its focused button is gone: the keyboard goes to "Back up now".
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.FocusRequested -= OnFocusRequested;
            _vm = DataContext as BackupViewModel;
            if (_vm != null) _vm.FocusRequested += OnFocusRequested;
        };
    }

    // "Back up now", or (while a task runs and it is off) the first button that is on.
    private void OnFocusRequested(object? sender, EventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Control? target = BackUpNowButton.IsEffectivelyEnabled ? BackUpNowButton
                : ChangeFolderButton.IsEffectivelyEnabled ? ChangeFolderButton
                : this.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyEnabled && b.IsEffectivelyVisible);
            target?.Focus();
        });
}
