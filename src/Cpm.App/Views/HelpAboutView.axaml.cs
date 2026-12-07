// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;

namespace Cpm.App.Views;

public partial class HelpAboutView : UserControl
{
    private void ShowHistory(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        HistoryHeading.Focus();
        HistoryHeading.BringIntoView();
    }

    public HelpAboutView() => InitializeComponent();
}
