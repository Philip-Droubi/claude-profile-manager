// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Services;
using Xunit;

namespace Cpm.Tests.App;

/// <summary>One copy at a time: the mutex Local\ClaudeProfileManager; a second start brings the first window forward.</summary>
public class SingleInstanceTests
{
    private static string Name() => @"Local\CpmTest-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void Second_instance_gets_false()
    {
        var name = Name();
        using (var first = SingleInstance.TryAcquire(name))
        {
            Assert.NotNull(first);
            Assert.Null(SingleInstance.TryAcquire(name));
        }
        using var later = SingleInstance.TryAcquire(name);   // the first copy has closed
        Assert.NotNull(later);
        Assert.Equal(@"Local\ClaudeProfileManager", SingleInstance.AppName);
    }

    [Fact]
    public void A_second_start_asks_the_first_to_show_its_window()
    {
        var name = Name();
        using var first = SingleInstance.TryAcquire(name)!;
        using var shown = new ManualResetEventSlim();
        first.ShowRequested += (_, _) => shown.Set();
        Assert.True(SingleInstance.AskFirstToShow(name));
        Assert.True(shown.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_running_copy_can_be_asked_to_close()
    {
        var name = Name();
        using var first = SingleInstance.TryAcquire(name)!;
        using var closing = new ManualResetEventSlim();
        first.CloseRequested += (_, _) => closing.Set();
        Assert.True(SingleInstance.AskFirstToClose(name));
        Assert.True(closing.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.False(SingleInstance.AskFirstToClose(Name()));   // nothing is running under that name
    }
}
