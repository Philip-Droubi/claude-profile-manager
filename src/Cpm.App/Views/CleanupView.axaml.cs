// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Cpm.App.ViewModels;

namespace Cpm.App.Views;

public partial class CleanupView : UserControl
{
    public CleanupView()
    {
        InitializeComponent();
        // Each group has its own list; the row chosen in any of them is the tab's one chosen row.
        AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, e) =>
        {
            if (e.Source is ListBox && e.AddedItems.Count > 0 && e.AddedItems[0] is CleanupItemViewModel row && DataContext is CleanupViewModel vm)
                vm.SelectedRow = row;
        }, RoutingStrategies.Bubble);
    }
}
