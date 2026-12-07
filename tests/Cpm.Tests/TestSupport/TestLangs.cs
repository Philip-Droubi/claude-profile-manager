// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Xunit;

namespace Cpm.Tests;

/// <summary>The app's 18 languages (SPEC D5): English, Arabic, and the other 16 of Disk Cleanup Helper.</summary>
public static class TestLangs
{
    /// <summary>Every language of 1.0, English first, then by code.</summary>
    public static readonly string[] All =
        { "en", "ar", "de", "es", "fa", "fr", "id", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "uk", "ur", "vi", "zh-Hans" };

    /// <summary>Every supported language with a language file. English is built into the code.</summary>
    public static readonly string[] Translated = All.Skip(1).ToArray();

    /// <summary>Right to left: Arabic, Persian and Urdu.</summary>
    public static readonly string[] Rtl = { "ar", "fa", "ur" };

    /// <summary>The translated languages other than Arabic, which the layout tests check once each (light theme,
    /// narrowest width); English and Arabic get every theme and width.</summary>
    public static readonly string[] More = Translated.Skip(1).ToArray();

    /// <summary>English and every translated language.</summary>
    public static TheoryData<string> AllData() => new(All);
}
