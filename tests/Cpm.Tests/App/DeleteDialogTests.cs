// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class DeleteDialogTests : IDisposable
{
    public DeleteDialogTests() => L.Init("en", AppLanguages.Open);

    public void Dispose() => L.Init("en", AppLanguages.Open);

    private static (DeleteProfileDialog Dialog, Button Delete, TextBox Box) Show(DeleteProfileViewModel vm)
    {
        var d = new DeleteProfileDialog(vm);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        var delete = d.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "DeleteButton");
        var box = d.GetLogicalDescendants().OfType<TextBox>().Single(b => b.Name == "TypedBox");
        return (d, delete, box);
    }

    [AvaloniaFact]
    public void Delete_button_enabled_only_when_typed_name_matches()
    {
        var deleted = 0;
        var vm = DeleteProfileViewModel.ForGood("Work – Acme", () => { deleted++; return Task.CompletedTask; });
        var (d, delete, box) = Show(vm);
        Assert.True(box.IsVisible);
        Assert.True(box.IsFocused);
        Assert.False(delete.IsDefault);
        Assert.False(delete.IsEffectivelyEnabled);

        vm.TypedName = "work – acme";
        vm.EnterPressed();
        Dispatcher.UIThread.RunJobs();
        Assert.False(delete.IsEffectivelyEnabled);
        Assert.Equal(0, deleted);

        vm.TypedName = "Work – Acme";
        Dispatcher.UIThread.RunJobs();
        Assert.True(delete.IsEffectivelyEnabled);
        vm.EnterPressed();
        Assert.Equal(1, deleted);
        d.Close();
    }

    [AvaloniaFact]
    public void Typed_name_is_compared_after_nfc_normalisation()
    {
        var vm = DeleteProfileViewModel.ForGood("Café", () => Task.CompletedTask);
        vm.TypedName = "Café";
        Assert.True(vm.DeleteCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Quarantine_mode_lists_parts_and_blockers()
    {
        ISet<ProfilePart>? asked = null;
        var parts = new[]
        {
            new DeletePartViewModel(ProfilePart.DesktopData, L.T("Claude data"), 5L << 30),
            new DeletePartViewModel(ProfilePart.CodeConfig, L.T("Claude Code data"), 1L << 20),
        };
        var vm = new DeleteProfileViewModel("Work – Acme", parts, Array.Empty<string>(), set =>
        {
            asked = set;
            return Task.FromResult<string?>(null);
        });
        var (d, delete, box) = Show(vm);
        Assert.False(box.IsVisible);                    // moving to quarantine needs no typing: Undo is there for 7 days
        Assert.False(delete.IsDefault);
        Assert.True(vm.BackUpFirst);
        Assert.False(vm.BackUpFirstEnabled);            // no backup offered to this dialog
        parts[1].IsChecked = false;
        await vm.DeleteAsync();
        Assert.Equal(new[] { ProfilePart.DesktopData }, asked!.ToArray());
        Assert.True(vm.IsDone);
        Assert.Equal(L.F("{0} was moved to the quarantine. You can undo this for 7 days in About.", "Work – Acme"), vm.DoneText);
        var unnamed = d.GetLogicalDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or CheckBox)
            .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c))).ToList();
        Assert.Empty(unnamed);
        d.Close();

        var blocked = new DeleteProfileViewModel("Work – Acme", parts, new[] { L.T("Close Claude in this profile first.") }, _ => Task.FromResult<string?>(null));
        Assert.False(blocked.DeleteCommand.CanExecute(null));
        Assert.True(blocked.HasBlockers);
    }

    [AvaloniaFact]
    public async Task Delete_dialog_cannot_close_while_the_backup_first_runs()
    {
        var backup = new TaskCompletionSource<string?>();
        var deleted = 0;
        var parts = new[] { new DeletePartViewModel(ProfilePart.DesktopData, L.T("Claude data"), 5L << 30) };
        var vm = new DeleteProfileViewModel("Work – Acme", parts, Array.Empty<string>(), _ =>
        {
            deleted++;
            return Task.FromResult<string?>(null);
        }, backUpFirst: _ => backup.Task, passwordByDefault: false, stopBackUp: () => { });
        var (d, _, _) = Show(vm);
        var run = vm.DeleteAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsBusy);
        Assert.Equal(L.T("Making the backup first… This can take a few minutes."), vm.BusyText);
        var close = d.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "CancelButton");
        Assert.False(close.IsEffectivelyEnabled);
        var part = d.GetLogicalDescendants().OfType<CheckBox>().First();
        Assert.False(part.IsEffectivelyEnabled);   // the choices are locked while it runs
        d.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(d.IsVisible);   // closing waits: the delete would go on behind a closed dialog
        var stop = d.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "StopButton");
        Assert.True(stop.IsEffectivelyVisible);
        Assert.True(stop.IsEffectivelyEnabled);
        Assert.Equal(0, deleted);

        backup.SetResult(null);
        await run;
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsDone);
        Assert.Equal(1, deleted);
        d.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(d.IsVisible);
    }

    [AvaloniaTheory, MemberData(nameof(TestLangs.AllData), MemberType = typeof(TestLangs))]
    public void Delete_dialog_with_many_parts_and_the_password_fits_a_small_screen(string lang)
    {
        L.Init(lang, AppLanguages.Open);
        var parts = Enum.GetValues<ProfilePart>().Where(p => p != ProfilePart.Registration)
            .Select(p => new DeletePartViewModel(p, ProfileDeleter.PartName(p), 1L << 30)).ToList();
        var vm = new DeleteProfileViewModel("Work – Acme", parts, new[] { L.T("Close Claude in this profile first.") }, _ => Task.FromResult<string?>(null),
            backUpFirst: _ => Task.FromResult<string?>(null), passwordByDefault: true);
        vm.Password.Password = " pw";
        vm.Password.Confirm = "p";
        var (d, _, _) = Show(vm);
        Assert.True(d.Bounds.Height <= 640, "the dialog is " + d.Bounds.Height + " px high");
        Assert.Empty(LayoutCheck.Run(d));
        d.Close();
    }

    [AvaloniaTheory, MemberData(nameof(TestLangs.AllData), MemberType = typeof(TestLangs))]
    public void Delete_dialog_has_no_cut_off_text(string lang)
    {
        L.Init(lang, AppLanguages.Open);
        var parts = new[] { new DeletePartViewModel(ProfilePart.DesktopData, L.T("Claude data"), 5L << 30) };
        var (d, _, _) = Show(new DeleteProfileViewModel("Work – Acme", parts, new[] { L.T("Close Claude in this profile first.") }, _ => Task.FromResult<string?>(null)));
        Assert.Empty(LayoutCheck.Run(d));
        d.Close();

        // "Make a backup first" with passwordByDefault on: the backup's password fields show in the dialog.
        var vm = new DeleteProfileViewModel("Work – Acme", parts, Array.Empty<string>(), _ => Task.FromResult<string?>(null),
            backUpFirst: _ => Task.FromResult<string?>(null), passwordByDefault: true);
        vm.Password.Password = "pw";
        vm.Password.Confirm = "p";
        var (d2, _, _) = Show(vm);
        Assert.True(vm.AsksPassword);
        Assert.Empty(LayoutCheck.Run(d2));
        Assert.DoesNotContain(d2.GetLogicalDescendants().OfType<Control>().Where(c => c is Button or TextBox or CheckBox),
            c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)));
        d2.Close();
    }

    [AvaloniaTheory, MemberData(nameof(TestLangs.AllData), MemberType = typeof(TestLangs))]
    public void Prompt_dialogs_have_named_controls_and_no_cut_off_text(string lang)
    {
        L.Init(lang, AppLanguages.Open);
        var prompts = new[]
        {
            PromptViewModel.Confirm(L.T("Open a terminal"), L.F("Claude Code in a terminal needs its own sign-in once. Sign in with the same account as this profile ({0}).", "alex@example.com"), L.T("Open terminal")),
            PromptViewModel.AskText(L.T("Rename profile"), L.T("The new name shows on the card and the shortcuts. The folders keep their names."), "Work", Cpm.Core.Claude.SlugRules.ValidateName),
            PromptViewModel.PickColor(L.T("Change colour"), Cpm.Core.Claude.ProfileColors.Palette[2]),
            PromptViewModel.ConfirmBackup(L.T("Back up"), L.F("Back up {0} into {1}?", "Work – Acme", @"D:\Claude Backups"), L.T("Back up"), new PasswordFieldsViewModel()),
            PromptViewModel.AskPassword(L.T("Check backup"), L.F("Enter the password of {0}.", "Work – Acme 2026-11-21 1830.cpm")),
        };
        foreach (var vm in prompts)
        {
            var d = new PromptDialog(vm);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(LayoutCheck.Run(d));
            Assert.DoesNotContain(d.GetLogicalDescendants().OfType<Control>().Where(c => c is Button or TextBox or CheckBox),
                c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)));
            d.Close();
        }
        var rename = prompts[1];
        rename.Text = "bad/name";
        Assert.False(rename.OkCommand.CanExecute(null));
        rename.Text = "Work 2";
        Assert.True(rename.OkCommand.CanExecute(null));
        Assert.Equal(Cpm.Core.Claude.ProfileColors.Palette[2], prompts[2].Color);
        var backup = prompts[3];
        Assert.False(backup.OkCommand.CanExecute(null));   // the password is asked first
        backup.Password!.Password = backup.Password.Confirm = "pw-1234";
        Assert.True(backup.OkCommand.CanExecute(null));
        Assert.False(prompts[4].OkCommand.CanExecute(null));
        prompts[4].Text = "pw";
        Assert.True(prompts[4].OkCommand.CanExecute(null));
    }
}
