using NxtHUD.Interop;

namespace NxtHUD.Services;

/// <summary>
/// Keeps a taskbar window (the widget or the stats panel) owned by the taskbar, which is what
/// keeps it above the taskbar and clickable.
/// </summary>
/// <remarks>
/// Opening the Start menu detaches windows owned by the taskbar and moves them where Windows will
/// not let them be attached again; they stay on screen, on top of the taskbar and clickable. So a
/// window that came loose is put back when Windows allows it and otherwise kept as it is; only a
/// window whose handle is gone is replaced. Replacing it, as 1.4.6 did, made the widget and stats
/// vanish every time Start opened.
/// </remarks>
internal sealed class TaskbarOwnerKeeper
{
    private static readonly TimeSpan LogInterval = TimeSpan.FromMinutes(1);

    private readonly string _name;
    private DateTime _lastLog = DateTime.MinValue;
    private bool _looseLogged;

    /// <param name="name">How the window is called in log lines, such as "taskbar widget".</param>
    public TaskbarOwnerKeeper(string name)
    {
        _name = name;
    }

    /// <summary>
    /// Makes sure <paramref name="handle"/> is owned by <paramref name="taskbar"/>. Returns false
    /// when the window no longer exists and must be replaced.
    /// </summary>
    public bool Keep(IntPtr handle, IntPtr taskbar)
    {
        switch (NativeMethods.EnsureOwner(handle, taskbar, out var previousOwner))
        {
            case NativeMethods.OwnerCheck.Attached:
                _looseLogged = false;
                return true;

            case NativeMethods.OwnerCheck.Reattached:
                LogOccasionally($"The {_name} had come loose from the taskbar (owned by {NativeMethods.GetClassName(previousOwner)}); reattached it.");
                return true;

            default:
                if (!NativeMethods.IsWindow(handle))
                {
                    Log.Info($"The {_name} window is gone; replacing it.");
                    return false;
                }

                // Opening Start moves the window out of the taskbar's reach. It stays on screen,
                // on top and clickable, so keep it and keep trying; log this once per episode.
                if (!_looseLogged)
                {
                    _looseLogged = true;
                    Log.Info($"The {_name} came loose from the taskbar (Start menu opened?); keeping it and trying to reattach.");
                }

                return true;
        }
    }

    private void LogOccasionally(string message)
    {
        var now = DateTime.UtcNow;
        if (now - _lastLog >= LogInterval)
        {
            _lastLog = now;
            Log.Info(message);
        }
    }
}
