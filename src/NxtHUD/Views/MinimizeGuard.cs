using System.Windows;
using System.Windows.Interop;
using NxtHUD.Interop;

namespace NxtHUD.Views;

/// <summary>Puts NxtHUD's panels and flyouts straight back when another program minimizes them.</summary>
/// <remarks>
/// They have no minimize button, but a program that clears the screen, such as the Claude app while
/// it controls the computer, minimizes them all the same. Without a taskbar button of its own a
/// minimized window stays visible as a stub of 160 by 28 pixels, which cut off the right and bottom
/// of the taskbar panels, and there is nothing to click to get it back.
/// </remarks>
internal static class MinimizeGuard
{
    private const int WM_SIZE = 0x0005;
    private const int SIZE_MINIMIZED = 1;

    /// <summary>Starts watching <paramref name="window"/>, whose native window must exist by now.</summary>
    public static void Watch(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle)?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool _) =>
        {
            if (msg == WM_SIZE && wParam.ToInt64() == SIZE_MINIMIZED)
            {
                // Not from inside the message: Windows is still busy minimizing.
                window.Dispatcher.InvokeAsync(() => Restore(window, handle));
            }

            return IntPtr.Zero;
        });
    }

    private static void Restore(Window window, IntPtr handle)
    {
        if (!NativeMethods.IsWindow(handle) || !NativeMethods.IsIconic(handle))
        {
            return;
        }

        NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOWNOACTIVATE);
        if (!window.IsVisible)
        {
            // Minimizing also shows a window that was hidden.
            NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
        }
    }
}
