using System.Runtime.InteropServices;
using System.Windows.Interop;
using NxtHUD.Core.Input;

namespace NxtHUD.Services;

/// <summary>One key combination that works whatever app is in front.</summary>
/// <param name="pressed">Called on the UI thread for every press.</param>
internal sealed class HotkeyService(Action pressed) : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int Id = 1;

    /// <summary>Parent of windows that only receive messages.</summary>
    private static readonly IntPtr MessageOnly = new(-3);

    private HwndSource? _source;
    private Hotkey? _current;

    /// <summary>
    /// Changes the combination; null for none. Returns false when another app already uses it, in
    /// which case there is none.
    /// </summary>
    public bool Set(Hotkey? hotkey)
    {
        if (hotkey == _current)
        {
            return true;
        }

        Release();
        if (hotkey is not { } wanted)
        {
            return true;
        }

        if (_source is null)
        {
            // No style: by default the window is "visible", and creating it would take the keyboard
            // away from the box in the settings that the user is typing the shortcut in.
            _source = new HwndSource(new HwndSourceParameters("NxtHUD shortcut")
            {
                ParentWindow = MessageOnly,
                WindowStyle = 0,
                Width = 0,
                Height = 0,
            });
            _source.AddHook(OnMessage);
        }

        if (!RegisterHotKey(_source.Handle, Id, (uint)wanted.Modifiers | MOD_NOREPEAT, (uint)wanted.VirtualKey))
        {
            Log.Info($"The shortcut {wanted} is already in use (error {Marshal.GetLastWin32Error()}).");
            return false;
        }

        _current = wanted;
        return true;
    }

    /// <summary>Gives the combination back, unless it is the one given.</summary>
    public void Release(Hotkey? unless = null)
    {
        if (_current is not null && _current != unless)
        {
            UnregisterHotKey(_source!.Handle, Id);
            _current = null;
        }
    }

    public void Dispose()
    {
        Release();
        _source?.Dispose();
        _source = null;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            handled = true;
            pressed();
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
