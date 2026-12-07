// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>The small windows (close Claude, an unfinished restore, move to another PC) in each of the 18 languages:
/// no text is cut off. The tabs, wizards and the delete and prompt dialogs have their own tests per language.</summary>
public class LanguageLayoutTests : IDisposable
{
    public void Dispose() => L.Init("en", AppLanguages.Open);

    private static void Fits(Window w)
    {
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(LayoutCheck.Run(w));
        w.Close();
    }

    [AvaloniaTheory, MemberData(nameof(TestLangs.AllData), MemberType = typeof(TestLangs))]
    public void Small_windows_have_no_cut_off_text(string lang)
    {
        L.Init(lang, AppLanguages.Open);
        Fits(new CloseClaudeDialog(new CloseClaudeViewModel("Work – Acme", _ => new TaskCompletionSource<bool>().Task, () => { })));
        Fits(new InterruptedRestoreDialog(new InterruptedRestoreViewModel("Work – Acme", 4)));
        Fits(new MovePage(new MoveViewModel(MainViewModel.CreateDemo())));
    }
}
