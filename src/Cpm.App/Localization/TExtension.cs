// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Markup.Xaml;
using Cpm.Core.Localization;

namespace Cpm.App.Localization;

/// <summary>
/// <c>{l:T 'Back up now'}</c> in XAML: the translation of an English text, looked up when the view loads. A language
/// change rebuilds the window, so the texts never need to change while a view is open.
/// </summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string text) => Text = text;

    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
