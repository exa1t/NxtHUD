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
    public static bool IsFullscreenAppActive()
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) != 0)
        {
            return false;
        }

        return state switch
        {
            NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN => true,
            NativeMethods.QUNS_BUSY => !FullscreenRule.IsOnlyOverlays(FindScreenCoveringWindows()),
            _ => false,
        };
    }

    private static List<ScreenCoveringWindow> FindScreenCoveringWindows()
    {
        var found = new List<ScreenCoveringWindow>();
        EnumWindows(
            (window, _) =>
            {
                if (IsWindowVisible(window) && CoversItsScreen(window) && !IsCloaked(window) && !IsDesktop(window))
                {
                    var styles = NativeMethods.GetExtendedStyles(window);
                    found.Add(new ScreenCoveringWindow(
                        (styles & NativeMethods.WS_EX_TRANSPARENT) != 0 && (styles & NativeMethods.WS_EX_LAYERED) != 0,
                        (styles & NativeMethods.WS_EX_NOACTIVATE) == 0,
                        IsZoomed(window) && (NativeMethods.GetStyles(window) & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION));
                }

                return true;
            },
            IntPtr.Zero);
        return found;
    }

    private static bool CoversItsScreen(IntPtr window)
    {
        if (!NativeMethods.GetWindowRect(window, out var rect))
        {
            return false;
        }

        var screen = ScreenHelper.GetDisplayOfWindow(window).Bounds;
        return rect.Left <= screen.X && rect.Top <= screen.Y && rect.Right >= screen.Right && rect.Bottom >= screen.Bottom;
    }

    /// <summary>Windows on another virtual desktop and suspended Store apps are "visible" but not shown.</summary>
    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool IsDesktop(IntPtr window) => NativeMethods.GetClassName(window) is "Progman" or "WorkerW";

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
