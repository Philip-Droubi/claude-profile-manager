// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;
using Xunit;

namespace Cpm.Tests.Jobs;

public class JobRunnerTests
{
    private sealed class Sink : IProgressSink
    {
        public readonly List<JobProgress> Seen = new();
        public void Report(JobProgress p) { lock (Seen) Seen.Add(p); }
    }

    [Fact]
    public async Task Second_job_is_refused_while_busy()
    {
        var runner = new JobRunner();
        using var gate = new ManualResetEventSlim(false);
        var first = runner.Run("first", (c, s) => { gate.Wait(TestContext.Current.CancellationToken); return new JobResult(JobOutcome.Done, null); }, new Sink());
        Assert.True(runner.IsBusy);
        var second = await runner.Run("second", (c, s) => new JobResult(JobOutcome.Done, null), new Sink());
        Assert.Equal(JobOutcome.Failed, second.Outcome);
        Assert.False(string.IsNullOrEmpty(second.Message));
        gate.Set();
        Assert.Equal(JobOutcome.Done, (await first).Outcome);
        Assert.False(runner.IsBusy);
    }

    [Fact]
    public async Task Cancel_gives_Cancelled_outcome()
    {
        var runner = new JobRunner();
        var sink = new Sink();
        var task = runner.Run("loop", (c, s) =>
        {
            for (var i = 0; i < 1000; i++) { c.ThrowIfSet(); s.Report(new JobProgress("Copying", i, 1000, null)); Thread.Sleep(5); }
            return new JobResult(JobOutcome.Done, null);
        }, sink);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        runner.Cancel();
        var result = await task;
        Assert.Equal(JobOutcome.Cancelled, result.Outcome);
        Assert.NotEmpty(sink.Seen);
    }

    [Fact]
    public async Task Exception_gives_Failed_with_message()
    {
        var runner = new JobRunner();
        var result = await runner.Run("boom", (c, s) => throw new IOException("disk is full"), new Sink());
        Assert.Equal(JobOutcome.Failed, result.Outcome);
        Assert.Contains("disk is full", result.Message);
        Assert.False(runner.IsBusy);
    }

    [Fact]
    public void Low_free_memory_is_reported_as_low()
    {
        Assert.True(MemoryGuard.Check(() => (400, 100)).IsLow);
        Assert.False(MemoryGuard.Check(() => (3000, 100)).IsLow);
    }

    [Fact]
    public void Pause_while_heavy_returns_when_cancelled()
    {
        var flag = new CancelFlag();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _ = Task.Run(async () => { await Task.Delay(150); flag.Set(); }, TestContext.Current.CancellationToken);
        MemoryGuard.PauseWhileHeavy(flag, () => (3000, 900), TimeSpan.FromSeconds(20));
        Assert.True(flag.IsSet);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }
}
