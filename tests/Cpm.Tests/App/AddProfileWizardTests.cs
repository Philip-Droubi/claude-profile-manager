// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cpm.App;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class AddProfileWizardTests : IDisposable
{
    private sealed class FakeBackend : IAddProfileBackend
    {
        public List<CreateOptions> Created { get; } = new();
        public List<string> Opened { get; } = new();
        public List<string> Closed { get; } = new();
        public TaskCompletionSource<(SignInOutcome, AccountInfo?)> SignIn { get; } = new();

        public IReadOnlyList<(string Id, string Name)> Profiles { get; } = new[] { ("main", "Main"), ("omair", "omair") };
        public IReadOnlyList<string> LeftOut { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<(string Id, string Name)> Running { get; set; } = new[] { ("main", "Main") };
        public string? ShortcutNote => null;

        public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string newId) => Task.FromResult(Running);

        public Task<string> CreateAsync(CreateOptions o)
        {
            Created.Add(o);
            if (o.CopySettingsFromProfileId != null) LeftOut = new[] { "env.ANTHROPIC_API_KEY" };
            return Task.FromResult(SlugRules.ToSlug(o.DisplayName));
        }

        public Task<bool> CloseAsync(string id)
        {
            Closed.Add(id);
            Running = Running.Where(r => r.Id != id).ToList();
            return Task.FromResult(true);
        }

        public string? Open(string id)
        {
            Opened.Add(id);
            return null;
        }
        public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c) => SignIn.Task;
    }

    public AddProfileWizardTests() => L.Init("en", AppLanguages.Open);

    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    [AvaloniaFact]
    public void Next_waits_for_a_valid_new_name()
    {
        var vm = new AddProfileViewModel(new FakeBackend());
        Assert.Equal(0, vm.Step);
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.Name = "Work!";
        Assert.NotNull(vm.NameError);
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.Name = "Omair";
        Assert.Equal(L.T("A profile with this name already exists."), vm.NameError);
        vm.Name = "Client A";
        Assert.Null(vm.NameError);
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal(L.F("Folder name: {0}", "client-a"), vm.SlugHint);
    }

    [AvaloniaFact]
    public async Task Wizard_creates_then_helps_with_sign_in()
    {
        var backend = new FakeBackend();
        var vm = new AddProfileViewModel(backend) { Name = "Client A" };
        vm.Colors[3].SelectCommand.Execute(null);
        vm.NextCommand.Execute(null);
        Assert.Equal(1, vm.Step);
        vm.DesktopShortcut = false;
        vm.SelectedCopyFrom = vm.CopyChoices.Single(c => c.Id == "main");
        await vm.CreateAsync();

        var o = Assert.Single(backend.Created);
        Assert.Equal(new CreateOptions("Client A", ProfileColors.Palette[3], false, true, "main"), o);
        Assert.Equal(3, vm.Step);
        Assert.Contains("ANTHROPIC_API_KEY", vm.LeftOutText);

        // The other running profile can be closed from here, so the sign-in lands in the new profile.
        var main = Assert.Single(vm.SignIn!.RunningOthers);
        await main.Close();
        Assert.Equal(new[] { "main" }, backend.Closed);
        Assert.Empty(vm.SignIn!.RunningOthers);

        var signIn = vm.SignIn!.OpenAndWaitAsync();
        Assert.Equal(new[] { "client-a" }, backend.Opened);
        Assert.Equal(L.T("Waiting for sign-in…"), vm.SignIn!.SignInStatus);
        backend.SignIn.SetResult((SignInOutcome.SignedIn, new AccountInfo("lina@example.com", null, "Lina Co", "acc", "org", AccountSource.CodeConfig)));
        await signIn;
        Assert.Equal(L.F("Signed in as {0}", "lina@example.com"), vm.SignIn!.SignInStatus);
        Assert.True(vm.SignIn!.IsSignedIn);
        Assert.False(vm.SignIn!.HasWarning);
    }

    [AvaloniaFact]
    public async Task Same_account_shows_a_warning()
    {
        var backend = new FakeBackend();
        var vm = new AddProfileViewModel(backend) { Name = "Client A" };
        vm.NextCommand.Execute(null);
        await vm.CreateAsync();
        var signIn = vm.SignIn!.OpenAndWaitAsync();
        backend.SignIn.SetResult((SignInOutcome.SameAccountAsOther, new AccountInfo("omair@example.com", null, null, "omair-account", null, AccountSource.CodeConfig)));
        await signIn;
        Assert.True(vm.SignIn!.HasWarning);
        Assert.Contains("omair@example.com", vm.SignIn!.SignInStatus);
    }

    [AvaloniaFact]
    public void Force_close_button_hidden_for_first_15_seconds()
    {
        var forced = 0;
        var vm = new CloseClaudeViewModel("omair", _ => new TaskCompletionSource<bool>().Task, () => forced++);
        var dlg = new CloseClaudeDialog(vm);
        dlg.Show();
        Dispatcher.UIThread.RunJobs();
        var force = dlg.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ForceCloseButton");
        Assert.False(force.IsEffectivelyVisible);
        Assert.False(force.IsDefault);
        Assert.Contains("omair", vm.Message);

        vm.Tick(TimeSpan.FromSeconds(14));
        Dispatcher.UIThread.RunJobs();
        Assert.False(force.IsEffectivelyVisible);
        vm.Tick(TimeSpan.FromSeconds(15));
        Dispatcher.UIThread.RunJobs();
        Assert.True(force.IsEffectivelyVisible);
        Assert.Equal(L.T("Unsent messages and running Code or Cowork tasks in this profile will stop."), vm.ForceWarning);
        force.Command!.Execute(null);
        Assert.Equal(1, forced);
        dlg.Close();
    }

    [AvaloniaFact]
    public async Task Close_dialog_finishes_by_itself_when_claude_closes()
    {
        var closed = new TaskCompletionSource<bool>();
        var vm = new CloseClaudeViewModel("omair", _ => closed.Task, () => { });
        var run = vm.RunAsync();
        Assert.False(run.IsCompleted);
        closed.SetResult(true);
        Assert.True(await run);
    }

    public static IEnumerable<object[]> StepsThemesLangs()
    {
        for (var step = 0; step < 4; step++)
            foreach (var theme in new[] { "light", "dark" })
                foreach (var lang in new[] { "en", "ar" })
                    yield return new object[] { step, theme, lang };
        for (var step = 0; step < 4; step++)
            foreach (var lang in TestLangs.More) yield return new object[] { step, "light", lang };
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(StepsThemesLangs))]
    public async Task Wizard_steps_have_no_cut_off_text_and_named_controls(int step, string theme, string lang)
    {
        L.Init(lang, AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var vm = new AddProfileViewModel(new FakeBackend()) { Name = "Client A" };
        if (step >= 1) vm.NextCommand.Execute(null);
        if (step >= 3) await vm.CreateAsync();
        else if (step == 2) vm.ShowCreatingForSnapshot();
        var w = new AddProfileWizard(vm);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(L.IsRtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight, w.FlowDirection);
        Assert.Empty(LayoutCheck.Run(w));
        var unnamed = w.GetLogicalDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox)
            .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
            .Select(c => c.GetType().Name + " " + c.Name).ToList();
        Assert.Empty(unnamed);
        w.Close();
    }
}
