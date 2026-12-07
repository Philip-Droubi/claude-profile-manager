// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.App.Services;

/// <summary>
/// One copy of the app at a time: the mutex Local\ClaudeProfileManager. A second start asks the first to show its window
/// and exits; --uninstall asks it to close. The requests are named events the first copy waits on (Windows; on Mac in
/// 1.0 only the mutex).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string AppName = @"Local\ClaudeProfileManager";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _show, _close;
    private readonly RegisteredWaitHandle? _showWait, _closeWait;

    private SingleInstance(Mutex mutex, string name)
    {
        _mutex = mutex;
        if (!OperatingSystem.IsWindows()) return;
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
        _close = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Close");
        _showWait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, executeOnlyOnce: false);
        _closeWait = ThreadPool.RegisterWaitForSingleObject(_close, (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Raised (on a pool thread) when another start asks this copy to show its window.</summary>
    public event EventHandler? ShowRequested;

    /// <summary>Raised (on a pool thread) when --uninstall asks this copy to close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>This copy's hold on the name, or null when another copy already runs.</summary>
    public static SingleInstance? TryAcquire(string name = AppName)
    {
        var m = new Mutex(true, name, out var createdNew);
        if (createdNew) return new SingleInstance(m, name);
        m.Dispose();
        return null;
    }

    /// <summary>Asks the running copy to show its window; false when none runs.</summary>
    public static bool AskFirstToShow(string name = AppName) => Signal(name + ".Show");

    /// <summary>Asks the running copy to close; false when none runs.</summary>
    public static bool AskFirstToClose(string name = AppName) => Signal(name + ".Close");

    /// <summary>True when a copy holds the name (the mutex exists).</summary>
    public static bool IsRunning(string name = AppName)
    {
        if (!Mutex.TryOpenExisting(name, out var m)) return false;
        m.Dispose();
        return true;
    }

    private static bool Signal(string eventName)
    {
        if (!OperatingSystem.IsWindows() || !EventWaitHandle.TryOpenExisting(eventName, out var e)) return false;
        using (e) e.Set();
        return true;
    }

    public void Dispose()
    {
        _showWait?.Unregister(null);
        _closeWait?.Unregister(null);
        _show?.Dispose();
        _close?.Dispose();
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { }   // released on another thread: the handle still goes
        _mutex.Dispose();
    }
}
