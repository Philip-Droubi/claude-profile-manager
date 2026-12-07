// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>A small dialog: a message to confirm, a text to enter (rename, notes, a password) or a colour to pick. A
/// backup's confirm dialog can carry the new-password fields.</summary>
public sealed partial class PromptViewModel : ObservableObject
{
    private readonly Func<string, string?>? _validate;

    private PromptViewModel(string title, string message, string okText, bool input, bool multiline, string text,
        Func<string, string?>? validate, string? color, bool isPassword = false, PasswordFieldsViewModel? password = null)
    {
        Title = title;
        Message = message;
        OkText = okText;
        ShowInput = input;
        Multiline = multiline;
        IsPassword = isPassword;
        Password = password;
        _validate = validate;
        OkCommand = new RelayCommand(() => Accepted?.Invoke(this, EventArgs.Empty),
            () => Error == null && (Password?.IsValid ?? true) && !(IsPassword && string.IsNullOrEmpty(Text)));
        if (password != null) password.Changed += (_, _) => OkCommand.NotifyCanExecuteChanged();
        if (color != null)
        {
            for (var i = 0; i < ProfileColors.Palette.Count; i++)
                Colors.Add(new ColorChoiceViewModel(ProfileColors.Palette[i], i, Pick));
            Pick(Colors.FirstOrDefault(c => string.Equals(c.Hex, color, StringComparison.OrdinalIgnoreCase)) ?? Colors[0]);
        }
        Text = text;
    }

    public static PromptViewModel Confirm(string title, string message, string okText) =>
        new(title, message, okText, false, false, "", null, null);

    public static PromptViewModel AskText(string title, string message, string initial, Func<string, string?>? validate, bool multiline = false,
        string? okText = null) =>
        new(title, message, okText ?? L.T("Save"), true, multiline, initial, validate, null);

    /// <summary>A masked text box for the password of an existing backup.</summary>
    public static PromptViewModel AskPassword(string title, string message) =>
        new(title, message, L.T("OK"), true, false, "", null, null, isPassword: true);

    /// <summary>Confirms a backup; with password fields when the backup should get a password.</summary>
    public static PromptViewModel ConfirmBackup(string title, string message, string okText, PasswordFieldsViewModel? password) =>
        new(title, message, okText, false, false, "", null, null, password: password);

    public static PromptViewModel PickColor(string title, string current) =>
        new(title, L.T("Choose a colour for the profile's avatar and shortcut icon."), L.T("Save"), false, false, "", null, current);

    public string Title { get; }
    public string Message { get; }
    public string OkText { get; }
    public bool ShowInput { get; }
    public bool IsPassword { get; }
    public char PasswordChar => IsPassword ? '•' : '\0';

    /// <summary>The new-password fields of a backup's confirm dialog, or null.</summary>
    public PasswordFieldsViewModel? Password { get; }
    public bool HasPassword => Password != null;
    public string InputName => IsPassword ? L.T("Password") : Title;
    public bool Multiline { get; }
    public bool ShowColors => Colors.Count > 0;
    public ObservableCollection<ColorChoiceViewModel> Colors { get; } = new();
    public IRelayCommand OkCommand { get; }

    public event EventHandler? Accepted;

    [ObservableProperty] public partial string Text { get; set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? Color { get; private set; }

    partial void OnTextChanged(string value)
    {
        Error = ShowInput && _validate != null ? _validate(value ?? "") : null;
        OkCommand?.NotifyCanExecuteChanged();
    }

    private void Pick(ColorChoiceViewModel c)
    {
        foreach (var x in Colors) x.IsSelected = ReferenceEquals(x, c);
        Color = c.Hex;
    }
}
