using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;

namespace NxtHUD.Views;

/// <summary>
/// The system stats panel that sits on the taskbar next to the tray. TaskbarStatsService
/// creates, positions and closes it; this class shows the view model's two lines, or as
/// much of them as the service says there is room for.
/// </summary>
public partial class TaskbarStatsWindow : Window
{
    // Red that reads well on a dark and on a light taskbar.
    private static readonly Brush MutedOnDark = Frozen(Color.FromRgb(0xFF, 0x7B, 0x72));
    private static readonly Brush MutedOnLight = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));

    private readonly TaskbarStatsViewModel _viewModel;
    private (string Line1, string Line2) _shown;

    public TaskbarStatsWindow(TaskbarStatsViewModel viewModel)
    {
        InitializeComponent();
        TaskbarWindowRendering.NeverMainWindow(this);
        _viewModel = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ShowText(_viewModel.Content.Text);
        ShowBatteryDetails();
        ShowMicrophone();
    }

    /// <summary>Raised when the text changed, which can change how wide the panel needs to be.</summary>
    public event EventHandler? TextChanged;

    /// <summary>Uses light text on a dark taskbar and dark text on a light one.</summary>
    public void SetTaskbarTheme(bool isDark)
    {
        var brush = isDark ? Brushes.White : Brushes.Black;
        if (!ReferenceEquals(Foreground, brush))
        {
            Foreground = brush;
        }

        MutedMicrophoneIcon.Foreground = isDark ? MutedOnDark : MutedOnLight;
    }

    /// <summary>
    /// Shows as many figures as fit in <paramref name="room"/> and returns the width they need, both
    /// in device-independent pixels, or null (and changes nothing) when not even one fits.
    /// </summary>
    public double? FitTo(double room)
    {
        var before = _shown;
        if (_viewModel.Content.Fit(room, WidthOf) is not { } text)
        {
            // The microphone's icon is worth showing by itself.
            ShowText(default);
            if (_viewModel.IsMicrophoneMuted && Measure() is var width && width <= room)
            {
                return width;
            }

            ShowText(before);
            return null;
        }

        ShowText(text);
        return Measure();
    }

    private double WidthOf(string line)
    {
        ShowText((line, string.Empty));
        return Measure();
    }

    private double Measure()
    {
        // New text only marks its own TextBlock for measuring. Without this, the panels around it
        // would answer with the width of the text before.
        LinesPanel.InvalidateMeasure();
        LayoutRoot.InvalidateMeasure();
        LayoutRoot.Measure(new Size(double.PositiveInfinity, double.IsNaN(Height) ? double.PositiveInfinity : Height));
        return LayoutRoot.DesiredSize.Width;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Never take focus, and stay out of Alt+Tab.
        var handle = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyles(handle, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        TaskbarWindowRendering.UseSoftware(handle);
        MinimizeGuard.Watch(this);
    }

    /// <summary>Two lines when both have content; otherwise only the one that has.</summary>
    private void ShowText((string Line1, string Line2) text)
    {
        _shown = text;
        var (first, second) = text;
        SetText(FirstLine, (string.IsNullOrEmpty(first) ? second : first) ?? string.Empty);
        SetText(SecondLine, string.IsNullOrEmpty(first) ? string.Empty : second);
        SecondLine.Visibility = string.IsNullOrEmpty(SecondLine.Text) ? Visibility.Collapsed : Visibility.Visible;
        LinesPanel.Visibility = string.IsNullOrEmpty(FirstLine.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SetText(System.Windows.Controls.TextBlock block, string text)
    {
        if (block.Text != text)
        {
            block.Text = text;
        }
    }

    private void ShowBatteryDetails()
    {
        var details = _viewModel.BatteryDetails;
        BatteryDetails.Text = details;
        BatteryDetails.Visibility = string.IsNullOrEmpty(details) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TaskbarStatsViewModel.BatteryDetails))
        {
            ShowBatteryDetails();
            return;
        }

        if (e.PropertyName is nameof(TaskbarStatsViewModel.IsMicrophoneMuted))
        {
            ShowMicrophone();
            TextChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.PropertyName is nameof(TaskbarStatsViewModel.Content))
        {
            // The service fits the new text to the room there is and shows it.
            TextChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ShowMicrophone() =>
        MutedMicrophone.Visibility = _viewModel.IsMicrophoneMuted ? Visibility.Visible : Visibility.Collapsed;

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void OnMicrophoneClicked(object sender, MouseButtonEventArgs e)
    {
        // Not a click on the figures, which open Task Manager.
        e.Handled = true;
        _viewModel.ToggleMicrophoneCommand?.Execute(null);
    }

    private void OnClicked(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.OpenDetailsCommand.CanExecute(null))
        {
            _viewModel.OpenDetailsCommand.Execute(null);
        }
    }
}
