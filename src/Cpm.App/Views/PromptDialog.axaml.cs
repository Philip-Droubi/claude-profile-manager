// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Media;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

/// <summary>Closes with true when the user accepts.</summary>
public partial class PromptDialog : Window
{
    public PromptDialog() : this(PromptViewModel.Confirm("Title", "Message", "OK")) { }

    public PromptDialog(PromptViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);
        vm.Accepted += (_, _) => Close(true);
        // The password fields exist only in a backup's confirm dialog that asks for one.
        PasswordFields? fields = null;
        if (vm.Password != null) FieldsHost.Children.Add(fields = new PasswordFields { DataContext = vm.Password });
        CancelButton.Click += (_, _) => Close(false);
        Opened += (_, _) =>
        {
            fields?.FocusPassword();
            if (!vm.ShowInput) return;
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }
}
