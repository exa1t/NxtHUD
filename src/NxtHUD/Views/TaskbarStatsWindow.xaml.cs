using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NxtHUD.Core.Flyouts;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;

namespace NxtHUD.Views;

/// <summary>
/// The system stats panel that sits on the taskbar next to the tray. TaskbarStatsService
/// creates, positions and closes it; this class shows the view model's two lines in the layout
/// the service picks.
/// </summary>
public partial class TaskbarStatsWindow : Window
{
    private readonly TaskbarStatsViewModel _viewModel;
    private TaskbarStatsFit _fit = new(0, TaskbarStatsLayout.TwoLines);

    public TaskbarStatsWindow(TaskbarStatsViewModel viewModel)
    {
        InitializeComponent();
        TaskbarWindowRendering.NeverMainWindow(this);
        _viewModel = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ShowLines();
        ShowBatteryDetails();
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
    }

    /// <summary>Every way to show the current text, fullest first, with the width each needs in device-independent pixels.</summary>
    public IReadOnlyList<(TaskbarStatsFit Fit, double Width)> MeasureFits()
    {
        var widths = new List<(TaskbarStatsFit, double)>();
        var current = _fit;
        var available = new Size(double.PositiveInfinity, double.IsNaN(Height) ? double.PositiveInfinity : Height);
        foreach (var fit in TaskbarStatsFit.InOrder(_viewModel.Variants.Count))
        {
            _fit = fit;
            ShowLines();
            LayoutRoot.Measure(available);
            widths.Add((fit, LayoutRoot.DesiredSize.Width));
        }

        _fit = current;
        ShowLines();
        return widths;
    }

    public void ApplyFit(TaskbarStatsFit fit)
    {
        if (fit != _fit)
        {
            _fit = fit;
            ShowLines();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Never take focus, and stay out of Alt+Tab.
        var handle = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyles(handle, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        TaskbarWindowRendering.UseSoftware(handle);
    }

    /// <summary>
    /// Two lines when both have content and there is room; otherwise only the first line that
    /// has anything in it.
    /// </summary>
    private void ShowLines()
    {
        var variants = _viewModel.Variants;
        var (first, second) = variants[Math.Clamp(_fit.Variant, 0, variants.Count - 1)];

        if (_fit.Layout == TaskbarStatsLayout.OneLine || string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
        {
            SetText(FirstLine, string.IsNullOrEmpty(first) ? second : first);
            SetText(SecondLine, string.Empty);
        }
        else
        {
            SetText(FirstLine, first);
            SetText(SecondLine, second);
        }

        SecondLine.Visibility = string.IsNullOrEmpty(SecondLine.Text) ? Visibility.Collapsed : Visibility.Visible;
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

        if (e.PropertyName is nameof(TaskbarStatsViewModel.Variants))
        {
            ShowLines();
            TextChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnClicked(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.OpenDetailsCommand.CanExecute(null))
        {
            _viewModel.OpenDetailsCommand.Execute(null);
        }
    }
}
