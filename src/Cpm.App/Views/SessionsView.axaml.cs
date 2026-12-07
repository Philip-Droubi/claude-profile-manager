// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Cpm.App.ViewModels;

namespace Cpm.App.Views;

public partial class SessionsView : UserControl
{
    private SessionsViewModel? _vm;

    public SessionsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.ExportLinkRequested -= OpenLink;
            _vm = DataContext as SessionsViewModel;
            if (_vm != null) _vm.ExportLinkRequested += OpenLink;
        };
    }

    private async void OpenLink(object? sender, string url)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top != null) await top.Launcher.LaunchUriAsync(new Uri(url));
    }
}
