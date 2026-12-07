// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Cpm.App.ViewModels;
using Cpm.Core.Localization;

namespace Cpm.App.Views;

public partial class CloseClaudeDialog : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public CloseClaudeDialog() : this(new CloseClaudeViewModel("Main", _ => new TaskCompletionSource<bool>().Task, () => { })) { }

    public CloseClaudeDialog(CloseClaudeViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AppFont.Apply(this);
        var clock = Stopwatch.StartNew();
        _timer.Tick += (_, _) => vm.Tick(clock.Elapsed);
        Opened += async (_, _) =>
        {
            _timer.Start();
            var closed = await vm.RunAsync();
            _timer.Stop();
            Close(closed);
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            vm.CancelCommand.Execute(null);   // closing the window with X stops the wait
        };
    }
}
