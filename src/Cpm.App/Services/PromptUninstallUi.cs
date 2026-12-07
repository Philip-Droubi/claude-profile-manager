// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;

namespace Cpm.App.Services;

/// <summary>The uninstall's questions as the app's own prompt dialogs, each a window of its own (there is no main
/// window during --uninstall).</summary>
public sealed class PromptUninstallUi : IUninstallUi
{
    private static Task<bool> Show(PromptViewModel vm)
    {
        var done = new TaskCompletionSource<bool>();
        var accepted = false;
        vm.Accepted += (_, _) => accepted = true;
        var d = new PromptDialog(vm);
        d.Closed += (_, _) => done.TrySetResult(accepted);
        d.Show();
        return done.Task;
    }

    public Task<bool> ConfirmAsync(string title, string message, string ok) => Show(PromptViewModel.Confirm(title, message, ok));

    public async Task<bool> TypeToConfirmAsync(string title, string message, string expected)
    {
        var vm = PromptViewModel.AskText(title, message, "", s => s.Trim() == expected ? null : L.T("Type the number shown."));
        return await Show(vm) && vm.Text.Trim() == expected;
    }

    public Task ShowAsync(string title, string message) => Show(PromptViewModel.Confirm(title, message, L.T("OK")));
}
