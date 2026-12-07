// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Controls;
using Avalonia.Media;
using Cpm.Core.Localization;

namespace Cpm.App;

/// <summary>The window font of the current language: its "@font" fonts first (Chinese, Japanese and Korean get the
/// Windows font made for them, so Han characters take that language's shapes), then the default. A window takes it when
/// it is made, like its direction; a new language makes a new window.</summary>
public static class AppFont
{
    public static void Apply(Window w)
    {
        if (L.Font is { } font) w.FontFamily = new FontFamily(font + ", $Default");
    }
}
