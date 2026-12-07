// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using CommunityToolkit.Mvvm.ComponentModel;
using Cpm.Core.Archive;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>
/// A new backup password: typed twice, a show toggle, a strength meter and (in the wizard) an optional hint. "Don't use
/// a password" is offered unless the backup holds sign-in data. The password lives only here, in memory, until Clear;
/// it is never written to the settings or the logs.
/// </summary>
public sealed partial class PasswordFieldsViewModel : ObservableObject
{
    public PasswordFieldsViewModel(bool showHint = false) => ShowHint = showHint;

    public bool ShowHint { get; }

    public string NoPasswordText => L.T("Don't use a password");
    public string ForgetWarning => L.T("If you forget this password, nobody can open this backup.");
    public string NoPasswordWarning => L.T("Anyone who gets the file can read your sessions, your code and any API keys in your settings.");
    public string NeedsPasswordNote => L.T("A full copy holds your sign-in, so it needs a password.");
    public string HintNote => L.T("The hint is stored without protection in the backup file. Don't put the password in it.");

    /// <summary>Raised whenever the fields change, so the dialog can re-check its OK button.</summary>
    public event EventHandler? Changed;

    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string Confirm { get; set; } = "";
    [ObservableProperty] public partial string Hint { get; set; } = "";
    [ObservableProperty] public partial bool Show { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoPasswordWarning), nameof(FieldsEnabled))]
    public partial bool NoPassword { get; set; }

    /// <summary>False for a full copy: it holds the sign-in, so "Don't use a password" is not offered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoPasswordWarning), nameof(FieldsEnabled), nameof(ShowNeedsPassword))]
    public partial bool NoneAllowed { get; set; } = true;

    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? EdgeWarning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrengthText), nameof(ShowStrength))]
    public partial int StrengthLevel { get; private set; }

    public bool ShowNoPasswordWarning => NoPassword && NoneAllowed;
    public bool ShowNeedsPassword => !NoneAllowed;
    public bool FieldsEnabled => !ShowNoPasswordWarning;
    public bool ShowStrength => StrengthLevel > 0;

    public string StrengthText => StrengthLevel switch
    {
        1 => L.T("Strength: weak"),
        2 => L.T("Strength: fair"),
        3 => L.T("Strength: good"),
        4 => L.T("Strength: strong"),
        _ => "",
    };

    /// <summary>True when the fields allow going on: no password where that is allowed, or a well-formed one typed twice.</summary>
    public bool IsValid => ShowNoPasswordWarning || (Password.Length > 0 && Password == Confirm && PasswordText.IsWellFormed(Password));

    /// <summary>The password to use, or null for none.</summary>
    public string? Value => ShowNoPasswordWarning || Password.Length == 0 ? null : Password;

    /// <summary>The hint, or null when none was typed (or there is no password).</summary>
    public string? HintValue => Value == null || string.IsNullOrWhiteSpace(Hint) ? null : Hint.Trim();

    /// <summary>Forgets what was typed.</summary>
    public void Clear()
    {
        Password = "";
        Confirm = "";
        Hint = "";
    }

    partial void OnPasswordChanged(string value) => Update();
    partial void OnConfirmChanged(string value) => Update();
    partial void OnNoPasswordChanged(bool value) => Update();
    partial void OnNoneAllowedChanged(bool value) => Update();
    partial void OnHintChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);

    private void Update()
    {
        var p = Password ?? "";
        StrengthLevel = Strength(p);
        Error = ShowNoPasswordWarning ? null
            : !PasswordText.IsWellFormed(p) ? L.T("The password has a character that cannot be used. Type it again.")
            : Confirm.Length > 0 && Confirm != p ? L.T("The passwords don't match.")
            : null;
        EdgeWarning = !ShowNoPasswordWarning && PasswordText.HasEdgeSpaces(p)
            ? L.T("The password starts or ends with a space. That space is part of the password.") : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>0 (empty) to 4: length counts most, mixing letters, digits and symbols a little.</summary>
    public static int Strength(string p)
    {
        if (p.Length == 0) return 0;
        var kinds = new[] { p.Any(char.IsLower), p.Any(char.IsUpper), p.Any(char.IsDigit), p.Any(c => !char.IsLetterOrDigit(c)) }.Count(x => x);
        var score = p.Length >= 16 ? 3 : p.Length >= 12 ? 2 : p.Length >= 8 ? 1 : 0;
        if (kinds >= 3) score++;
        return Math.Clamp(p.Length < 8 ? Math.Min(score, 1) : score, 1, 4);
    }
}
