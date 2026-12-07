// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Avalonia.Headless.XUnit;
using Xunit;

namespace Cpm.Tests;

public class SmokeTests
{
    [Fact]
    public void Core_assembly_loads() => Assert.Equal("Cpm.Core", typeof(Cpm.Core.Paths.UserRoots).Assembly.GetName().Name);

    [AvaloniaFact]
    public void Main_window_opens_headless()
    {
        var w = new Cpm.App.Views.MainWindow();
        w.Show();
        Assert.True(w.IsVisible);
    }
}
