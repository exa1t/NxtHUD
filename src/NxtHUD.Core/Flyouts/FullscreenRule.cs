namespace NxtHUD.Core.Flyouts;

/// <summary>A visible window as large as its screen, as far as <see cref="FullscreenRule"/> cares.</summary>
/// <param name="IsClickThrough">Mouse clicks go through it to whatever is below.</param>
/// <param name="CanBeActivated">It can become the window in use.</param>
/// <param name="IsMaximized">An ordinary maximized window, with a title bar.</param>
public readonly record struct ScreenCoveringWindow(bool IsClickThrough, bool CanBeActivated, bool IsMaximized);

/// <summary>
/// Decides whether "a fullscreen app is running" is true or only caused by an overlay.
/// </summary>
/// <remarks>
/// Windows also reports a fullscreen app when a see-through overlay covers the screen, such as the
/// border the Claude app draws while it controls the computer. Nobody is playing or watching
/// anything then, so the taskbar panels and flyouts should stay.
/// </remarks>
public static class FullscreenRule
{
    /// <summary>
    /// Whether <paramref name="windows"/>, the windows covering a whole screen while Windows
    /// reports a fullscreen app, hold nothing but overlays. False when there are none at all:
    /// Windows then knows something this does not, and is believed.
    /// </summary>
    public static bool IsOnlyOverlays(IEnumerable<ScreenCoveringWindow> windows)
    {
        var sawOverlay = false;
        foreach (var window in windows)
        {
            if (window.IsClickThrough)
            {
                sawOverlay = true;
            }
            else if (window.CanBeActivated && !window.IsMaximized)
            {
                return false;
            }
        }

        return sawOverlay;
    }
}
