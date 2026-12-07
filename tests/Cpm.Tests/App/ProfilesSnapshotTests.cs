// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Cpm.App;
using Cpm.App.Controls;
using Cpm.App.TestHooks;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

public class ProfilesSnapshotTests : IDisposable
{
    public void Dispose()
    {
        L.Init("en", AppLanguages.Open);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    }

    public static IEnumerable<object[]> LightDarkEnAr()
    {
        foreach (var theme in new[] { "light", "dark" })
            foreach (var lang in new[] { "en", "ar" })
                foreach (var width in new[] { 960, 1200 })
                    yield return new object[] { theme, lang, width };
        foreach (var lang in TestLangs.More) yield return new object[] { "light", lang, 960 };
    }

    [AvaloniaTheory, Trait("Windows", "1")]
    [MemberData(nameof(LightDarkEnAr))]
    public void Demo_profiles_render_without_cut_off_text(string theme, string lang, int width)
    {
        var w = ShellSnapshotTests.Shell(Tab.Profiles, theme, lang, width);
        var cards = w.GetVisualDescendants().OfType<Avatar>().Count();
        Assert.Equal(3, cards);
        Assert.Empty(LayoutCheck.Run(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Demo_profiles_are_made_up()
    {
        var vm = MainViewModel.CreateDemo();
        Assert.Equal(new[] { "Main", "Work – Acme", "Client – Lina" }, vm.Profiles.Cards.Select(c => c.Name));
        Assert.All(vm.Profiles.Cards, c => Assert.DoesNotContain("Test User", c.AccountLine));
        Assert.Contains(vm.Profiles.Cards, c => c.AccountLine.Contains("alex@example.com"));
    }

    [AvaloniaFact]
    public void Profile_card_buttons_have_automation_names()
    {
        var w = ShellSnapshotTests.Shell(Tab.Profiles, "light", "en", 1200);
        var unnamed = w.GetLogicalDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ListBox or ComboBox or ToggleButton or CheckBox)
            .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
            .Select(c => c.GetType().Name + " " + c.Name).ToList();
        Assert.Empty(unnamed);
        Assert.Contains(w.GetLogicalDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == L.F("Open {0}", "Work – Acme"));
        w.Close();
    }
}
