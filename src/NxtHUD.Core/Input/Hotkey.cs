namespace NxtHUD.Core.Input;

/// <summary>The keys held down for a <see cref="Hotkey"/>. The values are Windows' own (MOD_*).</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>A key combination that works in every app, such as "Ctrl+Alt+M".</summary>
/// <param name="Modifiers">The keys held down.</param>
/// <param name="VirtualKey">The key pressed, as a Windows virtual-key code.</param>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    private const int F1 = 0x70;
    private const int F24 = 0x87;

    /// <summary>In the order they are written.</summary>
    private static readonly (HotkeyModifiers Modifier, string Name)[] ModifierNames =
    [
        (HotkeyModifiers.Ctrl, "Ctrl"),
        (HotkeyModifiers.Alt, "Alt"),
        (HotkeyModifiers.Shift, "Shift"),
        (HotkeyModifiers.Win, "Win"),
    ];

    private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();

    /// <summary>
    /// Whether it can be used: a key that types something needs Ctrl, Alt or Win with it, or it
    /// could no longer be typed. Keys that type nothing, such as F9 or Pause, work alone.
    /// </summary>
    public bool IsUsable =>
        KeyNames.ContainsKey(VirtualKey)
        && ((Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
            || VirtualKey is >= F1 and <= F24 or 0x13 or 0x91);

    /// <summary>Reads text written by <see cref="ToString"/>; null when it is empty or not a usable combination.</summary>
    public static Hotkey? Parse(string? text)
    {
        var modifiers = HotkeyModifiers.None;
        var key = 0;
        foreach (var part in (text ?? string.Empty).Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var modifier = ModifierNames.FirstOrDefault(entry => entry.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Modifier;
            if (modifier != HotkeyModifiers.None)
            {
                modifiers |= modifier;
                continue;
            }

            var named = KeyNames.FirstOrDefault(entry => entry.Value.Equals(part, StringComparison.OrdinalIgnoreCase)).Key;
            if (named == 0 || key != 0)
            {
                return null;
            }

            key = named;
        }

        var hotkey = new Hotkey(modifiers, key);
        return hotkey.IsUsable ? hotkey : null;
    }

    public override string ToString()
    {
        var modifiers = Modifiers;
        var parts = ModifierNames.Where(entry => modifiers.HasFlag(entry.Modifier)).Select(entry => entry.Name);
        return string.Join("+", parts.Append(KeyNames.GetValueOrDefault(VirtualKey, "?")));
    }

    private static Dictionary<int, string> BuildKeyNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x13] = "Pause",
            [0x20] = "Space",
            [0x21] = "PageUp",
            [0x22] = "PageDown",
            [0x23] = "End",
            [0x24] = "Home",
            [0x25] = "Left",
            [0x26] = "Up",
            [0x27] = "Right",
            [0x28] = "Down",
            [0x2D] = "Insert",
            [0x91] = "ScrollLock",
        };

        for (var key = (int)'0'; key <= '9'; key++)
        {
            names[key] = ((char)key).ToString();
            names[0x60 + key - '0'] = $"Num{(char)key}";
        }

        for (var key = (int)'A'; key <= 'Z'; key++)
        {
            names[key] = ((char)key).ToString();
        }

        for (var key = F1; key <= F24; key++)
        {
            names[key] = $"F{key - F1 + 1}";
        }

        return names;
    }
}
