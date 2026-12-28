using System.ComponentModel;
using System.Windows.Interop;
using System.Windows.Threading;
using NxtHUD.Core.Flyouts;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;
using NxtHUD.Views;

namespace NxtHUD.Services;

/// <summary>
/// Shows the system stats panel on one taskbar, in the free space just left of the
/// tray (the notification icons and clock), and keeps it there.
/// </summary>
/// <remarks>
/// Like the taskbar widget it is a small window owned by the taskbar. It takes whatever room
/// is left between the app icons (or the widget) and the tray, leaving out the less important
/// figures when that is not enough, and hides when not even one fits. The text changes width as
/// the figures change, so the panel is re-placed after every reading, keeping its right edge
/// against the tray.
/// </remarks>
internal sealed class TaskbarStatsService : IDisposable
{
    /// <summary>Gap kept clear on either side of the panel, in device-independent pixels.</summary>
    private const double Gap = 8;

    /// <summary>Widest gap at the right edge of the screen that is ignored, in device-independent pixels.</summary>
    private const double EdgeSlack = 24;

    /// <summary>Space left above and below the panel inside the taskbar, in device-independent pixels.</summary>
    private const double VerticalInset = 2;

    private readonly TaskbarStatsViewModel _viewModel;
    private readonly TaskbarTracker _tracker;
    private readonly TaskbarWidgetService _widget;
    private readonly Dispatcher _dispatcher;

    private TaskbarStatsWindow? _window;
    private IntPtr _ownerTaskbar;
    private bool _started;
    private bool _updatePending;
    private bool _isWanted = true;
    private readonly TaskbarOwnerKeeper _ownerKeeper = new("taskbar stats");

    public TaskbarStatsService(TaskbarStatsViewModel viewModel, TaskbarTracker tracker, TaskbarWidgetService widget, Dispatcher dispatcher)
    {
        _viewModel = viewModel;
        _tracker = tracker;
        _widget = widget;
        _dispatcher = dispatcher;
    }

    /// <summary>Whether the user wants it on this taskbar.</summary>
    public bool IsWanted
    {
        get => _isWanted;
        set
        {
            if (_isWanted != value)
            {
                _isWanted = value;
                Update();
            }
        }
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _tracker.Changed += OnSomethingMoved;
        _widget.OccupiedSpanChanged += OnSomethingMoved;
        Update();
    }

    public void Dispose()
    {
        if (_started)
        {
            _started = false;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _tracker.Changed -= OnSomethingMoved;
            _widget.OccupiedSpanChanged -= OnSomethingMoved;
        }

        _tracker.Release(this);
        CloseWindow();
    }

    /// <summary>
    /// Replaces the panel's window with a fresh one. After the graphics are reset (waking from
    /// sleep) a see-through window can turn solid gray until it is recreated.
    /// </summary>
    public void Rebuild()
    {
        if (!_started || _window is null)
        {
            return;
        }

        CloseWindow();
        Update();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskbarStatsViewModel.IsVisible))
        {
            Update();
        }
    }

    private void OnSomethingMoved(object? sender, EventArgs e) => Update();

    /// <summary>
    /// Both lines change on every reading; re-place once for the pair rather than once per line.
    /// </summary>
    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (_updatePending)
        {
            return;
        }

        _updatePending = true;
        _dispatcher.InvokeAsync(
            () =>
            {
                _updatePending = false;
                Update();
            },
            DispatcherPriority.Background);
    }

    private void Update()
    {
        if (!_started || !IsWanted || !_viewModel.IsVisible)
        {
            _tracker.Release(this);
            CloseWindow();
            return;
        }

        _tracker.Acquire(this);

        try
        {
            Place();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or ArgumentException)
        {
            Log.Error("Placing the taskbar stats failed.", ex);
            CloseWindow();
        }
    }

    private void Place()
    {
        if (_tracker.GetState() is not { } taskbar)
        {
            CloseWindow();
            return;
        }

        // Until the first scan says where the tray is, there is no telling where the free space ends.
        if (!taskbar.HasRoom || _tracker.Buttons is not { } buttons)
        {
            HideWindow();
            return;
        }

        if (_window is not null && _ownerTaskbar != taskbar.Handle)
        {
            CloseWindow();
        }

        if (_window is not null && IsDestroyed(_window))
        {
            // Windows destroyed the panel without WPF noticing; start over with a new one.
            Log.Info("The taskbar stats window had been destroyed; replacing it.");
            ForgetWindow();
        }

        if (_window is null)
        {
            _window = new TaskbarStatsWindow(_viewModel);
            _window.Closed += OnWindowClosed;
            _window.TextChanged += OnTextChanged;
            _ownerTaskbar = taskbar.Handle;
            new WindowInteropHelper(_window).Owner = taskbar.Handle;
        }

        var rect = taskbar.Rect;
        var scale = taskbar.Scale;
        var height = Math.Max(24, (rect.Height / scale) - (2 * VerticalInset));
        if (Math.Abs(_window.Height - height) > 0.5)
        {
            _window.Height = height;
        }

        _window.SetTaskbarTheme(ThemeService.IsTaskbarDark());

        // The widget is our own window, so the button scan does not see it; add it by hand.
        var obstacles = _widget.OccupiedSpan is { } widget ? [.. buttons, widget] : buttons;
        var span = TaskbarWidgetFit.FindFreeSpanBefore(rect.Left, rect.Right, rect.Right, obstacles, Gap * scale, EdgeSlack * scale);
        if (span is null)
        {
            HideWindow();
            return;
        }

        var room = span.Value.Width / scale;
        // As many figures as fit; the least important ones go first.
        if (_window.FitTo(room) is not { } needed)
        {
            HideWindow();
            return;
        }

        var width = Math.Min(needed, room);
        if (Math.Abs(_window.MaxWidth - room) > 0.5)
        {
            _window.MaxWidth = room;
        }

        // Keep the right edge against the tray, however wide the text is this second.
        var x = span.Value.Right - (width * scale);
        var y = rect.Top + (VerticalInset * scale);
        var handle = new WindowInteropHelper(_window).EnsureHandle();

        // Owned by the taskbar is what keeps the panel above it and clickable.
        if (!_ownerKeeper.Keep(handle, taskbar.Handle))
        {
            ForgetWindow();
            return;
        }

        NativeMethods.MoveWindowTo(handle, x, y);

        if (!_window.IsVisible)
        {
            _window.Show();
        }
    }

    private void HideWindow()
    {
        if (_window is not null && _window.IsVisible)
        {
            _window.Hide();
        }
    }

    private void CloseWindow()
    {
        var window = _window;
        if (window is null)
        {
            return;
        }

        _window = null;
        _ownerTaskbar = IntPtr.Zero;
        window.Closed -= OnWindowClosed;
        window.TextChanged -= OnTextChanged;
        window.Close();
    }

    /// <summary>Whether the window's native handle is gone although WPF still holds the window.</summary>
    private static bool IsDestroyed(System.Windows.Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle != IntPtr.Zero && !NativeMethods.IsWindow(handle);
    }

    /// <summary>Drops a window whose handle is already gone, without asking WPF to close it.</summary>
    private void ForgetWindow()
    {
        if (_window is not null)
        {
            _window.Closed -= OnWindowClosed;
            _window.TextChanged -= OnTextChanged;
            _window = null;
        }

        _ownerTaskbar = IntPtr.Zero;
    }

    /// <summary>Windows destroys an owned window together with its owner (an Explorer restart).</summary>
    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_window is not null)
        {
            _window.Closed -= OnWindowClosed;
            _window.TextChanged -= OnTextChanged;
            _window = null;
            _ownerTaskbar = IntPtr.Zero;
        }
    }
}
