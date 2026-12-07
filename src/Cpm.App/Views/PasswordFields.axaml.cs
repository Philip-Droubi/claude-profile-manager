// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;

namespace Cpm.App.Views;

public partial class PasswordFields : UserControl
{
    public PasswordFields() => InitializeComponent();

    /// <summary>Puts the cursor in the first password box.</summary>
    public void FocusPassword() => PasswordBox.Focus();
}
