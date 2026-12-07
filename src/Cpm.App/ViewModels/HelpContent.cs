// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
// The texts of the Help page (tips, safety, questions), as in Disk Cleanup Helper's HelpContent.cs. Edit, add or remove
// entries here; every text needs its translation in each language file. Each tip has a tag: PROFILES, BACKUP, SPACE or
// SAFETY (each has its own colour). Button and tab names in the texts must match the app's own.
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

public enum TipTag { Profiles, Backup, Space, Safety }

/// <summary>A tip card: a coloured tag, a title and a short text.</summary>
public sealed record TipViewModel(TipTag Tag, string Title, string Text)
{
    public string TagText => Tag switch
    {
        TipTag.Profiles => L.T("PROFILES"),
        TipTag.Backup => L.T("BACKUP"),
        TipTag.Space => L.T("SPACE"),
        _ => L.T("SAFETY"),
    };

    public bool IsProfiles => Tag == TipTag.Profiles;
    public bool IsBackup => Tag == TipTag.Backup;
    public bool IsSpace => Tag == TipTag.Space;
    public bool IsSafety => Tag == TipTag.Safety;
}

/// <summary>A question that opens to show its answer, and hides when a search does not match it.</summary>
public sealed partial class FaqViewModel : ObservableObject
{
    public FaqViewModel(string question, string answer)
    {
        Question = question;
        Answer = answer;
    }

    public string Question { get; }
    public string Answer { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Sign))] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial bool IsShown { get; set; } = true;
    public string Sign => IsOpen ? "−" : "+";

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    public bool Matches(string query) =>
        query.Length == 0
        || Question.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Answer.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}

public static class HelpContent
{
    public static IReadOnlyList<TipViewModel> Tips() => new[]
    {
        new TipViewModel(TipTag.Profiles, L.T("Open each profile from its shortcut"),
            L.T("Each profile has a desktop and Start menu shortcut called \"Claude <name>\". Opening Claude in any other way opens the main profile.")),
        new TipViewModel(TipTag.Profiles, L.T("Close Claude before you change a profile"),
            L.T("Most changes to a profile wait until its Claude is closed. The app offers a Close button.")),
        new TipViewModel(TipTag.Backup, L.T("Back up before big changes"),
            L.T("Before you delete a profile or move to a new PC, make a backup on the Backup & move tab. Keep it on a drive other than the Windows drive.")),
        new TipViewModel(TipTag.Backup, L.T("Keep backup passwords safe"),
            L.T("A password protects the backup file. Nobody can open it without the password, not even this app.")),
        new TipViewModel(TipTag.Space, L.T("Free space in Clean up"),
            L.T("Claude keeps caches, logs and old versions. The Clean up tab measures them, and frees only what you tick.")),
        new TipViewModel(TipTag.Safety, L.T("Save sessions before Claude deletes them"),
            L.T("Claude deletes old local sessions after a while. The Sessions tab marks the ones it will delete soon, so you can back them up first.")),
    };

    public static IReadOnlyList<string> Safety() => new[]
    {
        L.T("Nothing changes until you confirm."),
        L.T("It never reads your sign-in tokens or passwords. Sign-in data is never put in a backup, except in \"Full copy for this PC\", which needs a password."),
        L.T("It never deletes or moves the main profile's folders."),
        L.T("Deleted profiles and sessions wait 7 days in \"Deleted items kept for undo\", so they can be brought back."),
        L.T("It does not change a profile's data while its Claude is open."),
        L.T("It sends nothing about you or your PC. It only asks GitHub whether a new version exists, and you can turn that off in About."),
    };

    public static IReadOnlyList<FaqViewModel> Faqs() => new[]
    {
        new FaqViewModel(L.T("How do I add a profile?"),
            L.T("On the Profiles tab, click \"Add profile\", give it a name and follow the steps. Then sign in with the account that profile should use. The app makes its desktop and Start menu shortcuts.")),
        new FaqViewModel(L.T("How do I find a session?"),
            L.T("Open the Sessions tab and type part of its title or folder name in the \"Search titles and folders\" box. The lists next to it show only one profile, one project or one type of session.")),
        new FaqViewModel(L.T("How do I continue a session?"),
            L.T("Select it on the Sessions tab, then click \"Open in Claude\" for a Code tab session, or \"Resume in terminal\".")),
        new FaqViewModel(L.T("How do I move my profiles to a new PC?"),
            L.T("On the Backup & move tab, click \"Move to another PC\", then \"Pack\". Copy the file to the new PC, install Claude and this app there, and click \"Unpack\". Then sign in to each profile again.")),
        new FaqViewModel(L.T("Can I undo a delete or a clean up?"),
            L.T("Deleted profiles and sessions, and some cleaned items, wait 7 days in \"Deleted items kept for undo\" under About, where Undo brings them back. Caches, logs and temporary files are deleted at once.")),
        new FaqViewModel(L.T("Why must I sign in again in a new profile?"),
            L.T("Each profile is a separate Claude with its own sign-in. Sign in once with the account that profile should use; it stays signed in after that.")),
        new FaqViewModel(L.T("Why does a profile say \"Not signed in\"?"),
            L.T("Its Claude has no account yet. Open it from its shortcut and sign in.")),
        new FaqViewModel(L.T("Where are my Chat conversations?"),
            L.T("Chat conversations are kept in your Claude account online, not on this PC. They show in every profile signed in to that account. To keep a copy, use Claude's official export.")),
        new FaqViewModel(L.T("What does \"Full copy for this PC\" mean?"),
            L.T("A backup that also keeps the sign-in, so a restore on this PC needs no new sign-in. It needs a password, and it works only on this PC.")),
        new FaqViewModel(L.T("What if I forget a backup's password?"),
            L.T("Nobody can open that backup then, not even this app. Make a new backup and keep its password somewhere safe.")),
        new FaqViewModel(L.T("Does the app read my chats or send my data anywhere?"),
            L.T("It reads the session files on this PC to show their titles and sizes, and it never reads sign-in tokens. It sends nothing anywhere: it only asks whether a new version exists, and you can turn that off.")),
        new FaqViewModel(L.T("Where does the app keep its own files?"),
            L.T("In %LOCALAPPDATA%\\ClaudeProfileManager: its settings, the list of profiles, the activity history and the deleted items kept for undo. Backups go to the folder you choose.")),
        new FaqViewModel(L.T("Why can't the Cowork VM be deleted here?"),
            L.T("Claude manages the Cowork virtual machine itself and may need it again, so this app leaves it alone.")),
        new FaqViewModel(L.T("Why do all profiles share one taskbar icon?"),
            L.T("Windows groups windows of the same program. Every profile runs the same Claude, so they share its taskbar button.")),
        new FaqViewModel(L.T("How do I remove the app?"),
            L.T("If you installed it, use \"Uninstall…\" under About, or Windows Settings > Apps. If not, delete the downloaded file. Your profiles and Claude's data stay either way.")),
    };
}
