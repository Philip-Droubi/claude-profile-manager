// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>What the user chose for a restore that did not finish. Later asks again at the next start.</summary>
public enum InterruptedChoice { Later, Finish, Undo }

/// <summary>
/// Shown at start when a restore did not finish (the app was closed or the PC turned off while it ran): finish it from
/// where it stopped, or undo it. A restore that stopped before its files were in place can only be undone (SPEC B3).
/// </summary>
public sealed class InterruptedRestoreViewModel
{
    /// <param name="undoing">The undo of the restore was under way: it can only be completed.</param>
    public InterruptedRestoreViewModel(string profileName, int lastStep, bool undoing = false)
    {
        ProfileName = profileName;
        CanFinish = !undoing && lastStep >= 3;
        Message = undoing
            ? L.F("An undo of the restore into {0} did not finish: the app was closed or the PC turned off while it ran.", profileName)
            : L.F("A restore into {0} did not finish: the app was closed or the PC turned off while it ran.", profileName);
        Detail = undoing ? L.T("Undo completes it, so everything is as it was before the restore.")
            : CanFinish ? L.T("Finish completes it from where it stopped. Undo puts everything back as it was before the restore.")
            : L.T("It stopped before the files were put in place, so it can only be undone. Restore the backup again after that.");
        FinishCommand = new RelayCommand(() => Choose(InterruptedChoice.Finish), () => CanFinish);
        UndoCommand = new RelayCommand(() => Choose(InterruptedChoice.Undo));
        LaterCommand = new RelayCommand(() => Choose(InterruptedChoice.Later));
    }

    public string ProfileName { get; }
    public string Message { get; }
    public string Detail { get; }
    public bool CanFinish { get; }
    public bool UndoIsDefault => !CanFinish;
    public InterruptedChoice Choice { get; private set; } = InterruptedChoice.Later;
    public IRelayCommand FinishCommand { get; }
    public IRelayCommand UndoCommand { get; }
    public IRelayCommand LaterCommand { get; }

    /// <summary>Raised when a button is pressed.</summary>
    public event EventHandler? CloseRequested;

    private void Choose(InterruptedChoice c)
    {
        Choice = c;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
