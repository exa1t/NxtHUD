using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Views;

/// <summary>The media flyout: album art, track details, a timeline to seek in, transport
/// buttons and, with several players around, a choice of which one to follow.</summary>
public partial class MediaFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 340;

    private readonly MediaFlyoutViewModel _viewModel;

    public MediaFlyoutWindow(MediaFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        _viewModel = viewModel;

        Configure(viewModel, context, CardWidth, settings => (settings.VerticalPosition, settings.HorizontalPosition));
        InitializeComponent();
        BuildChrome();

        SeekArea.MouseEnter += (_, _) => UpdateSeekHandle();
        SeekArea.MouseLeave += (_, _) => UpdateSeekHandle();
        SeekArea.SizeChanged += (_, _) => UpdateSeekHandle();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    /// <summary>Advances the progress bar twice a second while the flyout is on screen.</summary>
    protected override TimeSpan? TickInterval => TimeSpan.FromMilliseconds(500);

    protected override void OnTick() => _viewModel.RefreshPosition();

    // ----- Seeking: press anywhere on the bar, drag if you like, release to jump there -----

    private void OnSeekStarted(object sender, MouseButtonEventArgs e)
    {
        // Capturing also counts as "the pointer is on the flyout", so it stays open during a drag.
        if (_viewModel.CanSeek && SeekArea.CaptureMouse())
        {
            _viewModel.PreviewSeek(SecondsAt(e));
            UpdateSeekHandle();
            e.Handled = true;
        }
    }

    private void OnSeekMoved(object sender, MouseEventArgs e)
    {
        if (SeekArea.IsMouseCaptured)
        {
            _viewModel.PreviewSeek(SecondsAt(e));
        }
    }

    private async void OnSeekEnded(object sender, MouseButtonEventArgs e)
    {
        if (!SeekArea.IsMouseCaptured)
        {
            return;
        }

        e.Handled = true;

        // Commit before letting go of the mouse: losing the capture on its own means "cancelled".
        var seek = _viewModel.CommitSeekAsync();
        SeekArea.ReleaseMouseCapture();
        try
        {
            await seek;
        }
        catch (Exception ex)
        {
            Log.Error("Seeking failed.", ex);
        }
    }

    private void OnSeekCaptureLost(object sender, MouseEventArgs e)
    {
        _viewModel.CancelSeek();
        UpdateSeekHandle();
    }

    private double SecondsAt(MouseEventArgs e)
    {
        var width = SeekArea.ActualWidth;
        return width <= 0 ? 0 : Math.Clamp(e.GetPosition(SeekArea).X / width, 0, 1) * _viewModel.DurationSeconds;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MediaFlyoutViewModel.CanSeek) && !_viewModel.CanSeek)
        {
            SeekArea.ReleaseMouseCapture();
        }

        if (e.PropertyName is nameof(MediaFlyoutViewModel.PositionSeconds)
            or nameof(MediaFlyoutViewModel.DurationSeconds)
            or nameof(MediaFlyoutViewModel.CanSeek))
        {
            UpdateSeekHandle();
        }
    }

    /// <summary>The handle shows while the pointer is on the bar, at the current position.</summary>
    private void UpdateSeekHandle()
    {
        var show = _viewModel.CanSeek && (SeekArea.IsMouseOver || SeekArea.IsMouseCaptured);
        SeekHandle.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show && _viewModel.DurationSeconds > 0)
        {
            var fraction = Math.Clamp(_viewModel.PositionSeconds / _viewModel.DurationSeconds, 0, 1);
            Canvas.SetLeft(SeekHandle, (fraction * SeekArea.ActualWidth) - (SeekHandle.Width / 2));
        }
    }
}
