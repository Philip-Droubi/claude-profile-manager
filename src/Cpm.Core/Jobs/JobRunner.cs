// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Localization;

namespace Cpm.Core.Jobs;

public sealed record JobProgress(string Step, long Done, long Total, string? Detail);

public interface IProgressSink
{
    void Report(JobProgress p);
}

public enum JobOutcome { Done, Cancelled, Failed }

public sealed record JobResult(JobOutcome Outcome, string? Message, object? Value = null);

/// <summary>
/// Runs one heavy job at a time on its own background thread at below-normal priority (the owner's PC has 8 GB of
/// memory). A second job is refused while one runs; the UI disables its buttons meanwhile.
/// </summary>
public sealed class JobRunner
{
    public const string BusyMessageEn = "Another task is running. Wait until it finishes.";
    public static string BusyMessage => L.T(BusyMessageEn);

    private readonly object _lock = new();
    private CancelFlag? _current;

    public bool IsBusy { get { lock (_lock) return _current != null; } }

    public Task<JobResult> Run(string name, Func<CancelFlag, IProgressSink, JobResult> work, IProgressSink sink)
    {
        CancelFlag flag;
        lock (_lock)
        {
            if (_current != null) return Task.FromResult(new JobResult(JobOutcome.Failed, BusyMessage));
            _current = flag = new CancelFlag();
        }

        var done = new TaskCompletionSource<JobResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            JobResult result;
            try { result = work(flag, sink); }
            catch (OperationCanceledException) { result = new JobResult(JobOutcome.Cancelled, null); }
            catch (Exception e) { result = new JobResult(JobOutcome.Failed, e.Message); }
            lock (_lock) _current = null;
            done.SetResult(result);
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "job: " + name,
        };
        thread.Start();
        return done.Task;
    }

    public void Cancel()
    {
        lock (_lock) _current?.Set();
    }
}
