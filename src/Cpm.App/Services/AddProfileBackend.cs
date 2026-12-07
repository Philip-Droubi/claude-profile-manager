// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Cli;
using Cpm.App.ViewModels;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.App.Services;

/// <summary>Opens the app's dialogs over whichever app window is active.</summary>
public interface IDialogs
{
    Task ShowAddProfileAsync(AddProfileViewModel vm);
    Task<bool> ShowCloseClaudeAsync(CloseClaudeViewModel vm);
    Task ShowDeleteAsync(DeleteProfileViewModel vm);

    /// <summary>True when the user accepts (OK, Save).</summary>
    Task<bool> ShowPromptAsync(PromptViewModel vm);

    /// <summary>The system "save as" dialog; the chosen path, or null.</summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension);

    /// <summary>The system folder picker; the chosen folder, or null.</summary>
    Task<string?> PickFolderAsync(string title);

    Task ShowBackupWizardAsync(BackupWizardViewModel vm);
    Task ShowRestoreWizardAsync(RestoreWizardViewModel vm);
    Task ShowMoveAsync(MoveViewModel vm);

    /// <summary>The system "open" dialog for one file with this extension; the chosen path, or null.</summary>
    Task<string?> PickOpenFileAsync(string title, string extension);

    /// <summary>A restore that did not finish: Finish, Undo, or Later (the window was closed).</summary>
    Task<InterruptedChoice> ShowInterruptedRestoreAsync(InterruptedRestoreViewModel vm);
}

/// <summary>The wizard's link to the real profile code: ProfileCreator, the launcher, SignInWatcher, ClaudeCloser.</summary>
public sealed class AddProfileBackend : IAddProfileBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _d;
    private readonly IDialogs _dialogs;
    private readonly string _appExe;
    private Profile? _created;

    public AddProfileBackend(AppServices s, DiscoveryResult d, IDialogs dialogs)
    {
        _s = s;
        _d = d;
        _dialogs = dialogs;
        var (exe, installed) = s.ShortcutTarget();
        _appExe = exe;
        ShortcutNote = installed ? null
            : L.T("The shortcuts will open this copy of the app. Install the app on this PC (About) so they keep working if this file moves.");
    }

    public IReadOnlyList<(string Id, string Name)> Profiles => _d.Profiles.Select(p => (p.Id, p.DisplayName)).ToList();
    public IReadOnlyList<string> LeftOut { get; private set; } = Array.Empty<string>();
    public string? ShortcutNote { get; }

    public async Task<string> CreateAsync(CreateOptions o)
    {
        var install = _s.Platform.DetectClaude();
        var guard = _s.Guard(_d, _appExe);
        var icons = new ProfileIcons(_s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(install.PackageInstallDir));
        var creator = new ProfileCreator(_s.Roots, _s.Platform, _s.Registry, guard, icons, _appExe);
        _created = await Task.Run(() => creator.Create(o, _d));
        LeftOut = creator.LeftOut;
        _s.Activity.Add("add profile", _created.Id);
        return _created.Id;
    }

    public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string newId) => Task.Run(() =>
    {
        var detector = new RunningDetector(_s.Platform, _d.Layout.MainDesktopData);
        return (IReadOnlyList<(string, string)>)_d.Profiles
            .Where(p => p.Id != newId && detector.GetState(p) == RunState.Running)
            .Select(p => (p.Id, p.DisplayName)).ToList();
    });

    public Task<bool> CloseAsync(string id)
    {
        var p = _d.Profiles.FirstOrDefault(x => x.Id == id);
        if (p == null) return Task.FromResult(true);
        var closer = new ClaudeCloser(new RunningDetector(_s.Platform, _d.Layout.MainDesktopData), _s.Platform);
        var vm = new CloseClaudeViewModel(p.DisplayName,
            flag => closer.WaitUntilClosedAsync(p, TimeSpan.FromMinutes(10), flag),
            () => closer.ForceClose(p));
        return _dialogs.ShowCloseClaudeAsync(vm);
    }

    public string? Open(string id)
    {
        string? error = null;
        LaunchCommand.Run(id, _s.Roots, _s.Platform, message => error = message);
        return error;
    }

    public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c)
    {
        var others = _d.Profiles.Where(p => p.Id != id).ToList();
        return _created == null || _created.Id != id
            ? Task.FromResult<(SignInOutcome, AccountInfo?)>((SignInOutcome.Cancelled, null))
            : new SignInWatcher().WaitAsync(_created, others, SignInWatcher.DefaultTimeout, c);
    }
}
