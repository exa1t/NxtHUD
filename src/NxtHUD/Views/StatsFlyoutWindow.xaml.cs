using System.Windows.Input;
using System.Windows.Interop;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;
using NxtHUD.Services;

namespace NxtHUD.Views;

/// <summary>
/// The stats flyout: graphs of the last few minutes. It sits above the tray, near the stats it
/// was opened from, and closes at a click anywhere else, like Windows' own flyouts there.
/// </summary>
public partial class StatsFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 360;

    /// <summary>A fullscreen app is looked for once for every this many ticks; it costs more than a click.</summary>
    private const int TicksPerFullscreenCheck = 10;

    private readonly StatsFlyoutViewModel _viewModel;
    private int _ticks;

    /// <summary>Whether it was opened over a fullscreen app, with the shortcut; null until that is known.</summary>
    private bool? _overFullscreen;

    public StatsFlyoutWindow(StatsFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        _viewModel = viewModel;

        Configure(viewModel, context, CardWidth, _ => (FlyoutVerticalPosition.Bottom, FlyoutHorizontalPosition.Right));
        InitializeComponent();
        BuildChrome();

        IsVisibleChanged += (_, _) =>
        {
            // Clicks from before it opened do not count.
            NativeMethods.WasMousePressed();
            _overFullscreen = null;
        };
    }

    /// <summary>
    /// The window never has focus, so it does not lose it either: it has to look for clicks
    /// elsewhere itself.
    /// </summary>
    protected override TimeSpan? TickInterval => TimeSpan.FromMilliseconds(50);

    protected override void OnTick()
    {
        if (NativeMethods.WasMousePressed() && !IsPointerOnStats())
        {
            _viewModel.Hide();
            return;
        }

        // It has no time limit, so it must not be left over a game that starts now. Over one that
        // was there before, the user asked for it.
        if (_overFullscreen is null)
        {
            _overFullscreen = IsOverFullscreenApp();
        }
        else if (++_ticks % TicksPerFullscreenCheck == 0 && _overFullscreen == false && IsOverFullscreenApp())
        {
            _viewModel.Hide();
        }
    }

    private bool IsOverFullscreenApp()
    {
        var handle = new WindowInteropHelper(this).Handle;
        return FullscreenDetector.IsFullscreenOn(handle, NativeMethods.IsOnMainDisplay(handle));
    }

    /// <summary>Whether the pointer is on this window, or on the taskbar stats: a click there closes it by itself.</summary>
    private bool IsPointerOnStats()
    {
        var root = HwndSource.FromHwnd(NativeMethods.WindowUnderPointer())?.RootVisual;
        return ReferenceEquals(root, this) || root is TaskbarStatsWindow;
    }

    private void OnGraphsMouseMove(object sender, MouseEventArgs e)
    {
        if (Graphs.ActualWidth > 0)
        {
            _viewModel.PointAt(e.GetPosition(Graphs).X / Graphs.ActualWidth);
        }
    }

    private void OnGraphsMouseLeave(object sender, MouseEventArgs e) => _viewModel.PointAt(null);
}
