// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>
/// "Close Claude (name) to continue" (SPEC R15): waits until the user quits Claude in that profile and goes on by
/// itself. Force close appears only after 15 seconds, with a warning of what stops.
/// </summary>
public sealed partial class CloseClaudeViewModel : ObservableObject
{
    public static readonly TimeSpan ForceAfter = TimeSpan.FromSeconds(15);
    private readonly Func<CancelFlag, Task<bool>> _wait;
    private readonly CancelFlag _flag = new();

    public CloseClaudeViewModel(string profileName, Func<CancelFlag, Task<bool>> waitClosed, Action forceClose)
    {
        _wait = waitClosed;
        ProfileName = profileName;
        Message = OperatingSystem.IsMacOS()
            ? L.F("Close Claude ({0}) to continue. Save anything you are typing, then choose Claude > Quit Claude. This continues by itself when Claude has closed.", profileName)
            : L.F("Close Claude ({0}) to continue. Save anything you are typing, then right-click the Claude icon near the clock and choose Quit. This continues by itself when Claude has closed.", profileName);
        ForceCloseCommand = new RelayCommand(forceClose);
        CancelCommand = new RelayCommand(_flag.Set);
    }

    public string ProfileName { get; }
    public string Message { get; }
    public string ForceWarning => L.T("Unsent messages and running Code or Cowork tasks in this profile will stop.");
    public IRelayCommand ForceCloseCommand { get; }
    public IRelayCommand CancelCommand { get; }

    [ObservableProperty] public partial bool ShowForceClose { get; private set; }

    /// <summary>Called every second by the dialog with the time since it opened.</summary>
    public void Tick(TimeSpan elapsed)
    {
        if (elapsed >= ForceAfter) ShowForceClose = true;
    }

    /// <summary>True when Claude closed; false when the user cancelled or the wait gave up.</summary>
    public Task<bool> RunAsync() => _wait(_flag);
}
