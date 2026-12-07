// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Cli;
using Cpm.App.Services;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.App.ViewModels;

/// <summary>What the card buttons and the ⋯ menu do. In demo mode (no services) they change nothing.</summary>
public sealed partial class ProfilesViewModel
{
    private void Open(ProfileCardViewModel c)
    {
        if (_s == null || c.Profile == null) return;
        string? error = null;
        LaunchCommand.Run(c.Id, _s.Roots, _s.Platform, message => error = message);
        Owner.AddLog(error ?? L.F("Opened {0}.", c.Name));
    }

    private void OpenFolder(ProfileCardViewModel c)
    {
        var folder = c.Profile?.Paths.DesktopData ?? c.Profile?.Paths.CodeConfig;
        if (_s != null && folder != null && Directory.Exists(folder)) _s.Platform.OpenFolder(folder);
    }

    private ProfileEditor? Editor()
    {
        if (_s == null || Last == null) return null;
        var (exe, _) = _s.ShortcutTarget();
        var icons = new ProfileIcons(_s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(_s.Platform.DetectClaude().PackageInstallDir));
        return new ProfileEditor(_s.Registry, _s.Platform, _s.Roots, _s.Guard(Last, exe), icons, exe);
    }

    private async Task RenameAsync(ProfileCardViewModel c)
    {
        if (Owner.Dialogs == null || c.Profile == null || !Owner.CanWrite) return;
        string? Validate(string name)
        {
            var problem = SlugRules.ValidateName(name);
            if (problem != null) return problem;
            return Cards.Any(x => x.Id != c.Id && string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                ? L.T("A profile with this name already exists.") : null;
        }
        var vm = PromptViewModel.AskText(L.T("Rename profile"), L.T("The new name shows on the card and the shortcuts. The folders keep their names."), c.Name, Validate);
        if (!await Owner.Dialogs.ShowPromptAsync(vm)) return;
        await Change(c, e => e.Rename(c.Profile, vm.Text), L.F("Renamed {0} to {1}.", c.Name, vm.Text.Trim()));
    }

    private async Task ChangeColorAsync(ProfileCardViewModel c)
    {
        if (Owner.Dialogs == null || c.Profile == null || !Owner.CanWrite) return;
        var vm = PromptViewModel.PickColor(L.T("Change colour"), c.Color);
        if (!await Owner.Dialogs.ShowPromptAsync(vm) || vm.Color == null) return;
        await Change(c, e => e.SetColor(c.Profile, vm.Color), L.F("Changed the colour of {0}.", c.Name));
    }

    private async Task NotesAsync(ProfileCardViewModel c)
    {
        if (Owner.Dialogs == null || c.Profile == null || !Owner.CanWrite) return;
        var vm = PromptViewModel.AskText(L.T("Notes"), L.F("Notes for {0}, kept only in this app.", c.Name),
            _s?.Registry.Find(c.Id)?.Notes ?? "", null, multiline: true);
        if (!await Owner.Dialogs.ShowPromptAsync(vm)) return;
        await Change(c, e => e.SetNotes(c.Profile, vm.Text), L.F("Saved the notes of {0}.", c.Name));
    }

    private async Task RemakeShortcutsAsync(ProfileCardViewModel c)
    {
        if (_s == null || Last == null || c.Profile?.Paths.DesktopData == null || !Owner.CanWrite) return;
        var profile = c.Profile;
        var s = _s;
        var d = Last;
        await Run(() =>
        {
            var (exe, _) = s.ShortcutTarget();
            var g = s.Guard(d, exe);
            var icon = new ProfileIcons(s.Paths.IconsDir, ProfileIcons.FindClaudeLogo(s.Platform.DetectClaude().PackageInstallDir))
                .Make(profile.Id, profile.DisplayName, c.Color);
            Shortcuts.Remove(profile, s.Roots, s.Platform, g);
            Shortcuts.Create(profile, exe, icon, desktop: true, startMenu: true, s.Roots, s.Platform, g);
        }, L.F("Made the shortcuts of {0} again.", c.Name));
    }

    private async Task OpenTerminalAsync(ProfileCardViewModel c)
    {
        if (_s == null || c.Profile == null) return;
        var term = new TerminalLauncher(_s.Platform, Last?.Layout.MainDesktopData);
        if (term.SignInState(c.Profile) == CliSignInState.NotSignedIn && Owner.Dialogs != null)
        {
            var account = AccountReader.Read(c.Profile).Email ?? c.Name;
            var ok = await Owner.Dialogs.ShowPromptAsync(PromptViewModel.Confirm(L.T("Open a terminal"),
                L.F("Claude Code in a terminal needs its own sign-in once. Sign in with the same account as this profile ({0}).", account),
                L.T("Open terminal")));
            if (!ok) return;
        }
        try
        {
            term.Open(c.Profile, _s.Roots.Home, "claude");
            Owner.AddLog(L.F("Opened a terminal as {0}. Press F5 after signing in to check the account.", c.Name));
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Owner.AddLog(L.F("Could not open a terminal: {0}", e.Message));
        }
    }

    private async Task DeleteAsync(ProfileCardViewModel c)
    {
        if (_s == null || Last == null || c.Profile == null || Owner.Dialogs == null || !Owner.CanWrite) return;
        // A backup (or another task) may be reading this profile's files: the delete waits until it is over.
        await PurgeTask;
        if (_s.Jobs.IsBusy || Owner.IsBusyWithTask)
        {
            Owner.AddLog(JobRunner.BusyMessage);
            return;
        }
        var s = _s;
        var d = Last;
        var profile = c.Profile;
        var (exe, _) = s.ShortcutTarget();
        var guard = s.Guard(d, exe);
        var deleter = new ProfileDeleter(new RunningDetector(s.Platform, d.Layout.MainDesktopData), new Quarantine(s.Paths, guard), guard, s.Registry, s.Roots);
        var all = new HashSet<ProfilePart>(Enum.GetValues<ProfilePart>());
        var plan = await Task.Run(() => deleter.Plan(profile, all));
        var parts = plan.Items.Where(i => i.Part != ProfilePart.Registration)
            .GroupBy(i => i.Part)
            .Select(gr => new DeletePartViewModel(gr.Key, ProfileDeleter.PartName(gr.Key), gr.Sum(i => i.Bytes)))
            .ToList();
        var backup = Owner.Backup;
        var vm = new DeleteProfileViewModel(c.Name, parts, plan.Blockers, async chosen =>
        {
            // The backup made first may have taken minutes; the app may have gone to safe mode meanwhile (R11).
            if (!Owner.CanWrite) return MainViewModel.WritesOffText;
            // A backup may have been started behind the dialog: it reads these files, so the delete waits. The start-up
            // clean-up (which a reload may have started) is short and is waited for.
            await PurgeTask;
            if (Owner.IsBusyWithTask || s.Jobs.IsBusy) return JobRunner.BusyMessage;
            chosen.Add(ProfilePart.Registration);
            try
            {
                var entries = await Task.Run(() => deleter.Apply(deleter.Plan(profile, chosen), new CancelFlag()));
                s.Activity.Add("delete profile", profile.Id + " (" + entries.Count + " parts to quarantine)");
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return e.Message;
            }
        }, backUpFirst: async pw =>
        {
            var made = await backup.BackUpAsync(new[] { profile.Id }, null, pw, c.Name, complete: true);
            return made.Made ? null : made.Error ?? L.T("The backup could not be made, so nothing was deleted.");
        }, passwordByDefault: backup.PasswordByDefault, stopBackUp: Owner.StopTask);
        await Owner.Dialogs.ShowDeleteAsync(vm);
        if (vm.IsDone) Owner.AddLog(vm.DoneText);
        await LoadAsync();
    }

    // Runs a profile change off the UI thread, logs it, then finds the profiles again.
    private async Task Change(ProfileCardViewModel c, Action<ProfileEditor> change, string done)
    {
        var editor = Editor();
        if (editor == null) return;
        await Run(() => change(editor), done);
    }

    private async Task Run(Action work, string done)
    {
        try
        {
            await Task.Run(work);
            Owner.AddLog(done);
            _s?.Activity.Add("profile", done);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or GuardRefusedException)
        {
            Owner.AddLog(e.Message);
        }
        await LoadAsync();
    }
}
