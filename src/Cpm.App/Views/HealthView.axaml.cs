// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Cpm.App.ViewModels;

namespace Cpm.App.Views;

public partial class HealthView : UserControl
{
    public HealthView()
    {
        InitializeComponent();
        // Copy report puts the masked report on the clipboard of this window.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is HealthViewModel vm)
                vm.CopyToClipboard = async text =>
                {
                    if (TopLevel.GetTopLevel(this)?.Clipboard is { } clip) await clip.SetTextAsync(text);
                };
        };
    }
}
