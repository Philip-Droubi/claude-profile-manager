// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Headless.XUnit;
using Cpm.App;
using Cpm.App.ViewModels;
using Cpm.App.Views;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>Chinese, Japanese and Korean get the Windows font made for them (the "@font" line of their file), so Han
/// characters take that language's shapes; the other languages keep Segoe UI. A window takes the font of the language
/// it is made in, like its direction (a new language makes a new window).</summary>
public class LanguageFontTests : IDisposable
{
    public void Dispose() => L.Init("en", AppLanguages.Open);

    private static string[] FontOfANewWindow() =>
        new CloseClaudeDialog(new CloseClaudeViewModel("Main", _ => new TaskCompletionSource<bool>().Task, () => { })).FontFamily.FamilyNames.ToArray();

    [AvaloniaTheory]
    [InlineData("ja", "Yu Gothic UI")]
    [InlineData("ko", "Malgun Gothic")]
    [InlineData("zh-Hans", "Microsoft YaHei UI")]
    public void A_language_with_a_font_line_sets_the_window_font(string lang, string font)
    {
        L.Init(lang, AppLanguages.Open);
        Assert.Equal(new[] { "Segoe UI", font, "$Default" }, FontOfANewWindow());
        L.Init("en", AppLanguages.Open);
        Assert.Equal(new[] { "Segoe UI", "$Default" }, FontOfANewWindow());
    }

    [Fact]
    public void Every_window_of_the_app_takes_the_language_font()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Cpm.App", "Views"))) dir = dir.Parent;
        var windows = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "Cpm.App", "Views"), "*.axaml.cs")
            .Where(f => File.ReadAllText(f).Contains(" : Window", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(windows);
        Assert.Empty(windows.Where(f => !File.ReadAllText(f).Contains("AppFont.Apply(this);", StringComparison.Ordinal)).Select(Path.GetFileName));
    }
}
