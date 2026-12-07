// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;

namespace Cpm.App.ViewModels;

/// <summary>
/// The panel of a running job (SPEC 5.7): the step, "File n of N", the speed, the time left and Cancel. Reports come
/// from the job's thread and are shown on the UI thread. The speed and the time left are estimates from the share of
/// files done and the job's total size.
/// </summary>
public sealed partial class JobPanelViewModel : ObservableObject, IProgressSink
{
    private readonly Func<TimeSpan> _clock;
    private readonly Action<Action> _post;
    private long _totalBytes;
    private string? _step;
    private TimeSpan _stepStart;

    public JobPanelViewModel(Action cancel, Func<TimeSpan>? clock = null, Action<Action>? post = null)
    {
        var sw = Stopwatch.StartNew();
        _clock = clock ?? (() => sw.Elapsed);
        _post = post ?? (a => Avalonia.Threading.Dispatcher.UIThread.Post(a));
        CancelCommand = new RelayCommand(() =>
        {
            IsCancelling = true;
            cancel();
        }, () => !IsCancelling);
    }

    public IRelayCommand CancelCommand { get; }
    /// <summary>The Cancel button's name for screen readers (the task it cancels).</summary>
    public string CancelName { get; init; } = L.T("Cancel the backup");
    /// <summary>True once a report gave "file n of N" (until then the task bar shows a moving bar).</summary>
    public bool HasCount => CountText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressName))]
    public partial string StepText { get; private set; } = "";

    /// <summary>The progress bar's name for screen readers: the step, or "Progress" before the first one.</summary>
    public string ProgressName => StepText.Length > 0 ? StepText : L.T("Progress");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    public partial string CountText { get; private set; } = "";
    [ObservableProperty] public partial string SpeedText { get; private set; } = "";
    [ObservableProperty] public partial string TimeLeftText { get; private set; } = "";
    [ObservableProperty] public partial string DetailText { get; private set; } = "";
    [ObservableProperty] public partial double Percent { get; private set; }

    /// <summary>Nothing counted yet (measuring): the bar moves without a value.</summary>
    public bool IsIndeterminate => Percent <= 0;

    partial void OnPercentChanged(double value) => OnPropertyChanged(nameof(IsIndeterminate));

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsCancelling { get; private set; }

    /// <summary>A new job of about this many bytes.</summary>
    public void Start(long totalBytes)
    {
        _totalBytes = totalBytes;
        _step = null;
        IsCancelling = false;
        StepText = L.T("Getting ready…");
        CountText = SpeedText = TimeLeftText = DetailText = "";
        Percent = 0;
    }

    public void Report(JobProgress p) => _post(() => Apply(p));

    /// <summary>Shows one report (on the UI thread).</summary>
    public void Apply(JobProgress p)
    {
        var now = _clock();
        if (p.Step != _step)
        {
            _step = p.Step;
            _stepStart = now;
        }
        StepText = p.Step;
        CountText = p.Total > 0 ? L.F("File {0} of {1}", p.Done, p.Total) : "";
        Percent = p.Total > 0 ? Math.Clamp(100.0 * p.Done / p.Total, 0, 100) : 0;
        DetailText = p.Detail != null ? L.Ltr(p.Detail) : "";
        var elapsed = now - _stepStart;
        if (p.Total > 0 && p.Done > 0 && elapsed >= TimeSpan.FromSeconds(1))
        {
            var bytes = (long)((double)_totalBytes * p.Done / p.Total);
            SpeedText = L.F("{0}/s", L.Ltr(Fmt.Size((long)(bytes / elapsed.TotalSeconds))));
            TimeLeftText = Left(TimeSpan.FromTicks(elapsed.Ticks * (p.Total - p.Done) / p.Done));
        }
        else
        {
            SpeedText = "";
            TimeLeftText = "";
        }
    }

    /// <summary>Snapshot tests: a report part-way through, with a speed and a time left.</summary>
    public void ShowSampleForSnapshot()
    {
        StepText = L.T("Backing up");
        CountText = L.F("File {0} of {1}", 340, 1200);
        Percent = 340 * 100.0 / 1200;
        SpeedText = L.F("{0}/s", L.Ltr(Fmt.Size(38L << 20)));
        TimeLeftText = Left(TimeSpan.FromMinutes(2.5));
        DetailText = L.Ltr("projects/C--Users-Alex-Projects-shop/local_1.jsonl");
    }

    private static string Left(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return L.T("Less than a minute left");
        if (t.TotalMinutes < 60) return L.P((long)Math.Ceiling(t.TotalMinutes), "About {0} minute left", "About {0} minutes left");
        return L.F("About {0} h {1} min left", (int)t.TotalHours, t.Minutes);
    }
}
