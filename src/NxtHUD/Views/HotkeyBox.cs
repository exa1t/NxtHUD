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

    /// <summary>The combination as text, such as "Ctrl+Alt+M"; empty for none.</summary>
    public string Hotkey
    {
        get => (string)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };

        // Leave the keyboard a way out of the box.
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            Hotkey = string.Empty;
            return;
        }

        var hotkey = new Hotkey(ReadModifiers(), KeyInterop.VirtualKeyFromKey(key));
        if (hotkey.IsUsable)
        {
            Hotkey = hotkey.ToString();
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
