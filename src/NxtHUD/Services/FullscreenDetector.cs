using System.Runtime.InteropServices;
using NxtHUD.Core.Flyouts;
using NxtHUD.Interop;

namespace NxtHUD.Services;

/// <summary>Tells whether a fullscreen game or app currently owns the screen.</summary>
internal static class FullscreenDetector
{
    private const int DWMWA_CLOAKED = 14;

    /// <summary>
    /// Asks the shell, which already tracks this to decide when to hold back notifications.
    /// Covers exclusive-fullscreen games and borderless fullscreen windows. The shell also counts
    /// see-through overlays; those are left out here, see <see cref="FullscreenRule"/>.
    /// </summary>
    public static bool IsFullscreenAppActive() => GetReportedState() switch
    {
        NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN => true,
        NativeMethods.QUNS_BUSY => !FullscreenRule.IsOnlyOverlays(GetWindows()),
        _ => false,
    };

    /// <summary>Whether a fullscreen app covers the display that a taskbar is on.</summary>
    /// <param name="taskbar">The taskbar.</param>
    /// <param name="isMain">Whether that is the main display.</param>
    public static bool IsFullscreenOn(IntPtr taskbar, bool isMain)
    {
        if (taskbar == IntPtr.Zero)
        {
            return false;
        }

        var screen = NativeMethods.MonitorFromWindow(taskbar, NativeMethods.MONITOR_DEFAULTTONEAREST).ToInt64();
        if (!isMain)
        {
            return FullscreenRule.IsOnTop(GetWindows(), screen);
        }

        return GetReportedState() is NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN or NativeMethods.QUNS_BUSY
            && FullscreenRule.IsOnMain(GetWindows(), screen);
    }

    private static int GetReportedState() =>
        NativeMethods.SHQueryUserNotificationState(out var state) == 0 ? state : 0;

    /// <summary>The windows on screen, the one in front first.</summary>
    private static List<StackedWindow> GetWindows()
    {
        var found = new List<StackedWindow>();
        EnumWindows(
            (window, _) =>
            {
                if (IsWindowVisible(window)
                    && !NativeMethods.IsIconic(window)
                    && NativeMethods.GetWindowRect(window, out var rect)
                    && rect is { Width: > 0, Height: > 0 }
                    && !IsCloaked(window)
                    && NativeMethods.GetClassName(window) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
                {
                    var styles = NativeMethods.GetExtendedStyles(window);
                    var monitor = NativeMethods.MonitorFromWindow(window, NativeMethods.MONITOR_DEFAULTTONEAREST);
                    found.Add(new StackedWindow(
                        monitor.ToInt64(),
                        Covers(rect, monitor),
                        (styles & NativeMethods.WS_EX_TRANSPARENT) != 0 && (styles & NativeMethods.WS_EX_LAYERED) != 0,
                        (styles & NativeMethods.WS_EX_NOACTIVATE) == 0,
                        (NativeMethods.GetStyles(window) & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION,
                        IsZoomed(window)));
                }

                return true;
            },
            IntPtr.Zero);
        return found;
    }

    private static bool Covers(NativeMethods.RECT rect, IntPtr monitor)
    {
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        return NativeMethods.GetMonitorInfo(monitor, ref info)
            && rect.Left <= info.rcMonitor.Left
            && rect.Top <= info.rcMonitor.Top
            && rect.Right >= info.rcMonitor.Right
            && rect.Bottom >= info.rcMonitor.Bottom;
    }

    /// <summary>Windows on another virtual desktop and suspended Store apps are "visible" but not shown.</summary>
    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);
}
