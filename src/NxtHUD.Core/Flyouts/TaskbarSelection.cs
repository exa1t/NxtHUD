using NxtHUD.Core.Settings;

namespace NxtHUD.Core.Flyouts;

/// <summary>Decides on which taskbars something goes when there is one on every display.</summary>
public static class TaskbarSelection
{
    /// <summary>Whether something with this choice belongs on a taskbar.</summary>
    /// <param name="choice">What the user picked.</param>
    /// <param name="isMain">Whether the taskbar is the main display's.</param>
    /// <param name="hasOthers">Whether other displays have a taskbar now.</param>
    public static bool Includes(TaskbarDisplay choice, bool isMain, bool hasOthers) => choice switch
    {
        // With the other display unplugged, or its taskbar switched off, the main one steps in.
        TaskbarDisplay.Others => !isMain || !hasOthers,
        TaskbarDisplay.All => true,
        _ => isMain,
    };
}
