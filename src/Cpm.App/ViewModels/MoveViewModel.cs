// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Archive;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>A numbered step of the Move page.</summary>
public sealed record MoveStepViewModel(string Number, string Text);

/// <summary>
/// Move to another PC (SPEC §7, B5): Pack is the back-up wizard with the Move preset and a password strongly
/// recommended; Unpack is the restore wizard. The page says what moves and what doesn't, and the 6 steps on the new PC.
/// </summary>
public sealed class MoveViewModel
{
    private readonly MainViewModel _main;

    public MoveViewModel(MainViewModel main)
    {
        _main = main;
        var steps = new[]
        {
            L.T("Install Claude, open it once, then close it."),
            L.T("Install this app."),
            L.T("Copy the backup file to the new PC."),
            L.T("Open the file with this app (Unpack)."),
            L.T("Sign in to each profile with the account it used."),
            L.T("Bring your project folders, or choose where they are when you unpack."),
        };
        Steps = steps.Select((t, i) => new MoveStepViewModel((i + 1).ToString(System.Globalization.CultureInfo.CurrentCulture) + ".", t)).ToList();
        PackCommand = new AsyncRelayCommand(PackAsync, () => _main.CanWrite);
        UnpackCommand = new AsyncRelayCommand(UnpackAsync, () => _main.CanWrite);
    }

    public IReadOnlyList<MoveStepViewModel> Steps { get; }

    public IReadOnlyList<string> Moves { get; } = new[]
    {
        L.T("Your Code sessions and their history"),
        L.T("Claude Code settings, CLAUDE.md, skills, agents and commands"),
        L.T("Each profile's name and colour"),
        L.T("Cowork documents"),
    };

    public IReadOnlyList<string> Stays { get; } = new[]
    {
        L.T("Your sign-in: you sign in again on the new PC"),
        L.T("Claude itself and this app: install them there"),
        L.T("Your project folders: copy them yourself"),
    };

    public string StaysTitle => L.T("What doesn't move");

    /// <summary>Until a Cowork session has been moved in a test (SPEC §14 E11).</summary>
    public string CoworkNote => L.T("Moving Cowork sessions is not tested yet.");

    public IAsyncRelayCommand PackCommand { get; }
    public IAsyncRelayCommand UnpackCommand { get; }

    /// <summary>Raised when the page should close (a wizard opens in its place).</summary>
    public event EventHandler? CloseRequested;

    public async Task PackAsync()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _main.OpenBackupWizardAsync(setup: w =>
        {
            w.Preset = BackupPreset.Move;
            w.Protect.NoPassword = false;   // the file travels: a password is strongly recommended
        });
    }

    public async Task UnpackAsync()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _main.OpenRestoreWizardAsync();
    }
}
