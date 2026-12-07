// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Cpm.Tests.TestAppBuilder))]

namespace Cpm.Tests;

/// <summary>Headless Avalonia with Skia drawing, so snapshot and layout tests render real pixels.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Cpm.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
