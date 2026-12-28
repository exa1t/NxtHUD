namespace NxtHUD.Core.Flyouts;

/// <summary>A window on screen, as far as <see cref="FullscreenRule"/> cares.</summary>
/// <param name="Screen">Identifies the display it is on.</param>
/// <param name="CoversScreen">It is at least as large as that display.</param>
/// <param name="IsClickThrough">Mouse clicks go through it to whatever is below.</param>
/// <param name="CanBeActivated">It can become the window in use.</param>
/// <param name="HasTitleBar">It is an ordinary window.</param>
/// <param name="IsMaximized">It is maximized; an ordinary one can then cover a display with a hidden taskbar.</param>
public readonly record struct StackedWindow(
    long Screen,
    bool CoversScreen,
    bool IsClickThrough,
    bool CanBeActivated,
    bool HasTitleBar,
    bool IsMaximized)
{
    /// <summary>A click-through picture over the whole display.</summary>
    public bool IsOverlay => CoversScreen && IsClickThrough;

    /// <summary>A game, a film or a browser in fullscreen.</summary>
    public bool IsFullscreenApp => CoversScreen && !IsClickThrough && CanBeActivated && !(HasTitleBar && IsMaximized);
}

/// <summary>Decides whether a fullscreen app is in the way, and on which display.</summary>
/// <remarks>
/// Windows says whether one is running, but not where, and it also counts a see-through overlay
/// over the screen, such as the border the Claude app draws while it controls the computer. Nobody
/// is playing or watching anything then, so the taskbar panels and flyouts should stay.
/// </remarks>
public static class FullscreenRule
{
    /// <summary>
    /// Whether the windows covering a display, while Windows reports a fullscreen app, are nothing
    /// but overlays. False when none covers one: Windows then knows something this does not, and is
    /// believed.
    /// </summary>
    public static bool IsOnlyOverlays(IEnumerable<StackedWindow> windows)
    {
        var sawOverlay = false;
        foreach (var window in windows)
        {
            if (window.IsFullscreenApp)
            {
                return false;
            }

            sawOverlay |= window.IsOverlay;
        }

        return sawOverlay;
    }

    /// <summary>
    /// Whether the fullscreen app that Windows reports is on the main display. One that can only be
    /// found on another display leaves the main taskbar alone.
    /// </summary>
    public static bool IsOnMain(IReadOnlyCollection<StackedWindow> windows, long main)
    {
        if (windows.Any(window => window.IsFullscreenApp && window.Screen == main))
        {
            return true;
        }

        return !windows.Any(window => window.IsFullscreenApp) && !IsOnlyOverlays(windows);
    }

    /// <summary>
    /// Whether the topmost app on a display fills it. For the other displays, where Windows'
    /// report does not help: it is about the app in use, and a film can go on playing on a second
    /// display while the user works on the first.
    /// </summary>
    /// <param name="topToBottom">The windows, the one in front first.</param>
    /// <param name="screen">The display.</param>
    public static bool IsOnTop(IEnumerable<StackedWindow> topToBottom, long screen)
    {
        foreach (var window in topToBottom)
        {
            // Overlays, tooltips and menus say nothing about the app below them.
            if (window.Screen == screen && !window.IsClickThrough && window.CanBeActivated && (window.CoversScreen || window.HasTitleBar))
            {
                return window.IsFullscreenApp;
            }
        }

        return false;
    }
}
