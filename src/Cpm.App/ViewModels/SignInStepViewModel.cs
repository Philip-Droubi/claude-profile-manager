// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>What the sign-in step needs: the other open profiles, closing them, opening Claude, watching the sign-in.</summary>
public interface ISignInBackend
{
    /// <summary>The other profiles whose Claude is open (a browser sign-in goes to an open Claude window).</summary>
    Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string id);

    /// <summary>Shows the Close-Claude dialog for a profile; true once it has closed.</summary>
    Task<bool> CloseAsync(string id);

    /// <summary>Opens Claude as the profile; returns an error text, or null.</summary>
    string? Open(string id);

    Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c);
}

/// <summary>
/// The sign-in step (SPEC P3, L3), used by the add-profile wizard and by the restore wizard's Done step: the other open
/// profiles with Close buttons, then Open, "Waiting for sign-in…" and "Signed in as …". With an expected account (a
/// restored profile), signing in to another one warns that Claude shows the sessions only to that account.
/// </summary>
public sealed partial class SignInStepViewModel : ObservableObject
{
    private readonly ISignInBackend _b;
    private readonly string? _expectedAccountId;
    private readonly string? _expectedEmail;
    private CancelFlag? _waiting;

    /// <param name="expectedAccountId">With an expected account (a restored new profile), signing in to another one warns.</param>
    public SignInStepViewModel(ISignInBackend backend, string profileId, string profileName, string? expectedAccountId = null, string? expectedEmail = null)
    {
        _b = backend;
        ProfileId = profileId;
        ProfileName = profileName;
        _expectedAccountId = expectedAccountId;
        _expectedEmail = expectedEmail;
        OpenCommand = new AsyncRelayCommand(OpenAndWaitAsync);
        OpenName = L.F("Open Claude {0} and sign in", profileName);
    }

    public string ProfileId { get; }
    public string ProfileName { get; }
    public string OpenName { get; }
    public ObservableCollection<RunningProfileViewModel> RunningOthers { get; } = new();
    public bool HasRunningOthers => RunningOthers.Count > 0;
    public IAsyncRelayCommand OpenCommand { get; }

    [ObservableProperty] public partial string SignInStatus { get; private set; } = "";
    [ObservableProperty] public partial bool IsSignedIn { get; private set; }
    [ObservableProperty] public partial bool HasWarning { get; private set; }

    public async Task LoadRunningOthersAsync()
    {
        var running = await _b.GetRunningOthersAsync(ProfileId);
        RunningOthers.Clear();   // after the wait: two loads at once never list a profile twice
        foreach (var (id, name) in running)
        {
            RunningProfileViewModel? row = null;
            row = new RunningProfileViewModel(id, name, async () =>
            {
                if (await _b.CloseAsync(id)) RunningOthers.Remove(row!);
                OnPropertyChanged(nameof(HasRunningOthers));
            });
            RunningOthers.Add(row);
        }
        OnPropertyChanged(nameof(HasRunningOthers));
    }

    /// <summary>Opens Claude as the profile and waits for the sign-in.</summary>
    public async Task OpenAndWaitAsync()
    {
        _waiting?.Set();
        HasWarning = false;
        IsSignedIn = false;
        var error = _b.Open(ProfileId);
        if (error != null)
        {
            SignInStatus = error;
            HasWarning = true;
            return;
        }
        SignInStatus = L.T("Waiting for sign-in…");
        var flag = new CancelFlag();
        _waiting = flag;
        var (outcome, account) = await _b.WaitForSignInAsync(ProfileId, flag);
        var who = account?.Email ?? account?.AccountId ?? "?";
        var expected = _expectedAccountId != null || _expectedEmail != null;
        switch (outcome)
        {
            case SignInOutcome.SignedIn or SignInOutcome.SameAccountAsOther when expected && account != null && !IsExpected(account):
                SignInStatus = L.F("Claude shows these sessions only to {0}.", _expectedEmail ?? _expectedAccountId!);
                HasWarning = true;
                break;
            // The backup's account, also when another profile uses it: that is the account that sees the sessions.
            case SignInOutcome.SameAccountAsOther when expected && account != null:
            case SignInOutcome.SignedIn:
                SignInStatus = L.F("Signed in as {0}", who);
                IsSignedIn = true;
                break;
            case SignInOutcome.SameAccountAsOther:
                SignInStatus = L.F("This profile signed in as {0}, which another profile already uses, so both would show the same chats. Sign out in Claude, then sign in with the other account.", who);
                HasWarning = true;
                break;
            case SignInOutcome.TimedOut:
                SignInStatus = L.T("No sign-in seen yet. Open Claude again to try once more.");
                break;
        }
    }

    // The same account: by id when both have one, else by e-mail; when neither can be compared, nothing is said.
    private bool IsExpected(AccountInfo a)
    {
        if (_expectedAccountId != null && a.AccountId != null) return string.Equals(a.AccountId, _expectedAccountId, StringComparison.OrdinalIgnoreCase);
        if (_expectedEmail != null && a.Email != null) return string.Equals(a.Email, _expectedEmail, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>Stops waiting (the wizard closes).</summary>
    public void Stop() => _waiting?.Set();
}
