// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using Cpm.Core.Install;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.App;

/// <summary>The questions the uninstall asks.</summary>
public interface IUninstallUi
{
    /// <summary>True when the user chooses the OK button; the other button is the safe choice.</summary>
    Task<bool> ConfirmAsync(string title, string message, string ok);

    /// <summary>True when the user types exactly this.</summary>
    Task<bool> TypeToConfirmAsync(string title, string message, string expected);

    Task ShowAsync(string title, string message);
}

/// <summary>
/// "--uninstall" (Settings > Apps): closes the running app, confirms, refuses while a task runs or a restore did not
/// finish, asks about the profile shortcuts, and keeps the deleted items and automatic backups unless deleting them is
/// typed. The profiles and Claude's data always stay.
/// </summary>
public static class UninstallCommand
{
    /// <param name="closeRunningApp">Asks a running copy to close; false when it is still open.</param>
    /// <returns>0 when removed, 1 when stopped or declined.</returns>
    public static async Task<int> RunAsync(Installer installer, IUninstallUi ui, Func<bool> closeRunningApp, string? runningExe = null)
    {
        var title = L.T("Uninstall Profile Manager for Claude");
        if (!closeRunningApp())
        {
            await ui.ShowAsync(title, L.T("Profile Manager for Claude is still open. Close it, then uninstall again."));
            return 1;
        }
        if (!await ui.ConfirmAsync(title, L.T("Remove Profile Manager for Claude from this PC? Your profiles and Claude's data stay."), L.T("Uninstall")))
            return 1;

        var plan = installer.PlanUninstall();
        if (plan.Blockers.Count > 0)
        {
            await ui.ShowAsync(title, string.Join(" ", plan.Blockers));
            return 1;
        }

        var removeShortcuts = await ui.ConfirmAsync(L.T("Profile shortcuts"),
            L.T("The profile shortcuts (\"Claude <name>\") open Claude through this app, so they stop working without it. Remove them too?"),
            L.T("Remove them"));

        var deleteKept = false;
        if (plan.KeptItems > 0)
        {
            var message = L.F("The app keeps {0} of deleted items (for undo) and {1} of automatic backups. Keep them, or delete them for good?",
                Fmt.Size(plan.QuarantineBytes), Fmt.Size(plan.AutomaticBackupBytes));
            if (await ui.ConfirmAsync(L.T("Deleted items and automatic backups"), message, L.T("Delete them")))
            {
                var count = plan.KeptItems.ToString("N0", CultureInfo.InvariantCulture);   // as L.P writes it
                deleteKept = await ui.TypeToConfirmAsync(L.T("Delete them for good"),
                    L.P(plan.KeptItems, "1 item is deleted for good and cannot be brought back. Type 1 to confirm.",
                        "{0} items are deleted for good and cannot be brought back. Type {0} to confirm."), count);
            }
        }

        installer.Uninstall(plan, removeShortcuts, deleteKept, runningExe);
        await ui.ShowAsync(title, L.T("Profile Manager for Claude was removed.") + " " + L.T("Your profiles and Claude's data are still there."));
        return 0;
    }
}
