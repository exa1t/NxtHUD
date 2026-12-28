using System.ComponentModel;
using System.Windows.Threading;
using NxtHUD.Core.Flyouts;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;

namespace NxtHUD.Services;

/// <summary>
/// Puts the now-playing widget and the stats panel on the taskbars the user picked: the main
/// display's, the other displays', or all of them.
/// </summary>
/// <remarks>
/// Each taskbar gets a tracker, a widget and a stats panel of its own; they share the view models,
/// so everything is measured once however many panels show it. The other taskbars are only looked
/// for while something is meant to be on them.
/// </remarks>
internal sealed class TaskbarPanels : IDisposable
{
    private const string MainTaskbarClass = "Shell_TrayWnd";
    private const string OtherTaskbarClass = "Shell_SecondaryTrayWnd";

    /// <summary>How often to look for taskbars that came or went (a display, an Explorer restart).</summary>
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(3);

    private readonly TaskbarWidgetViewModel _widget;
    private readonly TaskbarStatsViewModel _stats;
    private readonly ISettingsService _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly List<Bar> _bars = new();
    private bool _started;

    public TaskbarPanels(TaskbarWidgetViewModel widget, TaskbarStatsViewModel stats, ISettingsService settings, Dispatcher dispatcher)
    {
        _widget = widget;
        _stats = stats;
        _settings = settings;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = LookInterval };
        _timer.Tick += OnTimerTick;
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Add(IntPtr.Zero);
        _settings.Changed += OnSettingsChanged;
        _stats.PropertyChanged += OnStatsChanged;
        Sync();
    }

    /// <summary>Replaces every panel's window with a fresh one, after waking or a display change.</summary>
    public void Rebuild()
    {
        if (!_started)
        {
            return;
        }

        Sync();
        foreach (var bar in _bars)
        {
            // Widget first: the stats panel places itself around the widget.
            bar.Widget.Rebuild();
            bar.Stats.Rebuild();
        }
    }

    public void Dispose()
    {
        _started = false;
        _settings.Changed -= OnSettingsChanged;
        _stats.PropertyChanged -= OnStatsChanged;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        foreach (var bar in _bars)
        {
            Close(bar);
        }

        _bars.Clear();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e) => Sync();

    /// <summary>The panel can appear for a muted microphone while the stats are off.</summary>
    private void OnStatsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskbarStatsViewModel.IsVisible))
        {
            Sync();
        }
    }

    private void OnTimerTick(object? sender, EventArgs e) => Sync();

    /// <summary>Brings the panels in line with the settings and the taskbars there are.</summary>
    private void Sync()
    {
        if (!_started)
        {
            return;
        }

        var settings = _settings.Current;
        var needsOthers = (settings.TaskbarWidgetEnabled && settings.TaskbarWidgetDisplay != TaskbarDisplay.Main)
            || (_stats.IsVisible && settings.TaskbarStatsDisplay != TaskbarDisplay.Main);
        _timer.IsEnabled = needsOthers;

        var others = needsOthers ? FindOtherTaskbars() : [];
        foreach (var gone in _bars.Where(bar => !bar.IsMain && !others.Contains(bar.Handle)).ToList())
        {
            _bars.Remove(gone);
            Close(gone);
        }

        foreach (var handle in others.Where(handle => _bars.All(bar => bar.Handle != handle)))
        {
            Add(handle);
        }

        foreach (var bar in _bars)
        {
            bar.Widget.IsWanted = TaskbarSelection.Includes(settings.TaskbarWidgetDisplay, bar.IsMain, others.Count > 0);
            bar.Stats.IsWanted = TaskbarSelection.Includes(settings.TaskbarStatsDisplay, bar.IsMain, others.Count > 0);
        }
    }

    /// <param name="handle">The taskbar, or zero for the main one, which is looked up each time.</param>
    private void Add(IntPtr handle)
    {
        var isMain = handle == IntPtr.Zero;
        var tracker = new TaskbarTracker(
            _dispatcher,
            isMain
                ? () => NativeMethods.FindWindow(MainTaskbarClass, null)
                : () => NativeMethods.IsWindow(handle) ? handle : IntPtr.Zero,
            isMain);
        var widget = new TaskbarWidgetService(_widget, _settings, tracker);
        var stats = new TaskbarStatsService(_stats, tracker, widget, _dispatcher);
        _bars.Add(new Bar(handle, tracker, widget, stats));

        // Nothing shows before Sync says that it belongs here.
        widget.IsWanted = false;
        stats.IsWanted = false;
        widget.VisualizerShownChanged += OnVisualizerShownChanged;
        widget.Start();
        stats.Start();
    }

    private void Close(Bar bar)
    {
        bar.Widget.VisualizerShownChanged -= OnVisualizerShownChanged;
        bar.Stats.Dispose();
        bar.Widget.Dispose();
        bar.Tracker.Dispose();
    }

    /// <summary>No need to listen to the audio for bars nobody can see on any display.</summary>
    private void OnVisualizerShownChanged(object? sender, EventArgs e) =>
        _widget.IsVisualizerOnScreen = _bars.Any(bar => bar.Widget.IsVisualizerShown);

    private static List<IntPtr> FindOtherTaskbars()
    {
        var found = new List<IntPtr>();
        var last = IntPtr.Zero;
        while ((last = NativeMethods.FindWindowEx(IntPtr.Zero, last, OtherTaskbarClass, null)) != IntPtr.Zero)
        {
            found.Add(last);
        }

        return found;
    }

    private sealed record Bar(IntPtr Handle, TaskbarTracker Tracker, TaskbarWidgetService Widget, TaskbarStatsService Stats)
    {
        public bool IsMain => Handle == IntPtr.Zero;
    }
}
