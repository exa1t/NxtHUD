using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NxtHUD.Core.Input;

namespace NxtHUD.Views;

/// <summary>A box that takes a key combination: click it and press the keys. Backspace or Delete empties it.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey),
        typeof(string),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (box, e) => ((HotkeyBox)box).Text = (string?)e.NewValue ?? string.Empty));

    /// <summary>Whether the combination does not work because something else uses it.</summary>
    public static readonly DependencyProperty IsTakenProperty = DependencyProperty.Register(
        nameof(IsTaken),
        typeof(bool),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Keys that went down in this box and are not up again.</summary>
    private readonly HashSet<Key> _down = [];

    /// <summary>What was held down when a Ctrl, Alt, Shift or Win last went down.</summary>
    private HotkeyModifiers _held;

    public HotkeyBox()
    {
        // Looks like every other text box.
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        InputMethod.SetIsInputMethodEnabled(this, false);
    }

    /// <summary>Raised when the user starts or stops picking keys in one of these boxes.</summary>
    public static event EventHandler? PickingChanged;

    /// <summary>Whether the user is picking keys in one of these boxes now.</summary>
    public static bool IsPicking { get; private set; }

    public bool IsTaken
    {
        get => (bool)GetValue(IsTakenProperty);
        set => SetValue(IsTakenProperty, value);
    }

    /// <summary>The combination as text, such as "Ctrl+Alt+M"; empty for none.</summary>
    public string Hotkey
    {
        get => (string)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        _down.Clear();
        _held = HotkeyModifiers.None;
        SetPicking(true);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        SetPicking(false);
    }

    /// <summary>
    /// When another app has a combination, Windows gives it the key going down, and only the key
    /// coming up arrives here. That is how to tell the user at once, instead of doing nothing.
    /// </summary>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        var key = KeyOf(e);
        if (!_down.Remove(key) && new Hotkey(_held, KeyInterop.VirtualKeyFromKey(key)).IsUsable && _held != HotkeyModifiers.None)
        {
            IsTaken = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = KeyOf(e);
        _down.Add(key);
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            _held = ReadModifiers();
        }

        // Leave the keyboard a way out of the box.
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            IsTaken = false;
            Hotkey = string.Empty;
            return;
        }

        var hotkey = new Hotkey(ReadModifiers(), KeyInterop.VirtualKeyFromKey(key));
        if (hotkey.IsUsable)
        {
            // Whoever listens for the new keys checks them, and says so if they are taken after all.
            IsTaken = false;
            Hotkey = hotkey.ToString();
        }
    }

    private static Key KeyOf(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        _ => e.Key,
    };

    private void SetPicking(bool picking)
    {
        if (IsPicking != picking)
        {
            IsPicking = picking;
            PickingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static HotkeyModifiers ReadModifiers()
    {
        var held = Keyboard.Modifiers;
        var modifiers = HotkeyModifiers.None;
        modifiers |= held.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0;
        modifiers |= held.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Ctrl : 0;
        modifiers |= held.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0;
        modifiers |= Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin) ? HotkeyModifiers.Win : 0;
        return modifiers;
    }
}
