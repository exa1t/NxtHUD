using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NxtHUD.Core.Input;
using NxtHUD.Core.Media;
using NxtHUD.Interop;

namespace NxtHUD.Services;

/// <summary>
/// Watches for media, volume and lock keys system-wide with a low-level keyboard hook
/// (WH_KEYBOARD_LL).
/// </summary>
/// <remarks>
/// <para>Windows calls the hook on the thread that installed it (the UI thread) and expects it
/// to return quickly, so the callback does nothing but queue events.</para>
/// <para>Lock keys are only observed and always passed on. Volume keys are passed on too unless
/// <see cref="SuppressVolumeKeys"/> is set, in which case the app is expected to change the volume
/// itself; that is what keeps the built-in Windows volume overlay away. Media keys are passed on
/// unless <see cref="TakesMediaKeys"/> says that the app sends them to a player itself.</para>
/// <para>A hook adds a little work to every keystroke on the system, so it is installed only
/// while a feature that needs it is switched on.</para>
/// </remarks>
internal sealed class KeyboardHookService : IDisposable
{
    private static readonly IntPtr Handled = new(1);

    private readonly Dispatcher _dispatcher;

    // Held in a field so the garbage collector cannot collect the delegate while Windows still calls it.
    private readonly NativeMethods.LowLevelKeyboardProc _callback;

    /// <summary>Lock keys currently held down, so auto-repeat does not announce the key again.</summary>
    private readonly HashSet<int> _heldLockKeys = new();

    /// <summary>A press this long after the last one is a new press, even if its release was never seen.</summary>
    private const long HeldKeyRepeatMs = 1500;

    /// <summary>Media keys that are down and were swallowed, with the time of the last press or repeat.</summary>
    private readonly Dictionary<int, long> _takenMediaKeys = new();

    private bool _muteHeld;
    private long _lastMuteDown;

    private IntPtr _hook;

    public KeyboardHookService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _callback = OnKeyboardEvent;
    }

    /// <summary>Raised on the UI thread, shortly after a media key goes down.</summary>
    public event EventHandler<MediaKeyPress>? MediaKeyPressed;

    /// <summary>Raised on the UI thread for every volume key press, including auto-repeat except for mute.</summary>
    public event EventHandler<VolumeKey>? VolumeKeyPressed;

    /// <summary>Raised on the UI thread once per physical press of a lock key.</summary>
    public event EventHandler<LockKey>? LockKeyPressed;

    /// <summary>
    /// When true, volume keys are swallowed: Windows and other apps never see them, and the
    /// handler of <see cref="VolumeKeyPressed"/> must change the volume itself.
    /// </summary>
    public bool SuppressVolumeKeys { get; set; }

    /// <summary>
    /// Asked at every press of a media key. When it returns true the key is swallowed, and the
    /// handler of <see cref="MediaKeyPressed"/> must act on it. Has to be quick.
    /// </summary>
    public Func<bool> TakesMediaKeys { get; set; } = () => false;

    public bool IsRunning => _hook != IntPtr.Zero;

    /// <summary>Installs the hook. Must be called on the UI thread.</summary>
    /// <exception cref="Win32Exception">Windows refused to install the hook.</exception>
    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        _hook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _callback,
            NativeMethods.GetModuleHandle(null),
            0);

        if (_hook == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _heldLockKeys.Clear();
        _takenMediaKeys.Clear();
        _muteHeld = false;
    }

    public void Dispose() => Stop();

    private IntPtr OnKeyboardEvent(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && HandleKey(wParam.ToInt64(), lParam))
        {
            return Handled;
        }

        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>
    /// Whether this is auto-repeat of a mute key that is held down. Volume up and down should
    /// repeat, but mute would flip on and off.
    /// </summary>
    private bool IsMuteRepeat(VolumeKey key, bool isDown)
    {
        if (key != VolumeKey.Mute)
        {
            return false;
        }

        var now = Environment.TickCount64;
        var isRepeat = isDown && _muteHeld && now - _lastMuteDown < HeldKeyRepeatMs;
        _muteHeld = isDown;
        _lastMuteDown = now;
        return isRepeat;
    }

    /// <summary>Returns true when the key must not be passed on.</summary>
    private bool HandleKey(long message, IntPtr lParam)
    {
        var isDown = message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN;
        var isUp = message == NativeMethods.WM_KEYUP || message == NativeMethods.WM_SYSKEYUP;
        if (!isDown && !isUp)
        {
            return false;
        }

        // lParam points to a KBDLLHOOKSTRUCT, whose first field is the virtual-key code.
        var virtualKey = Marshal.ReadInt32(lParam);

        if (SystemKeyMap.VolumeFromVirtualKey(virtualKey) is VolumeKey volumeKey)
        {
            if (!IsMuteRepeat(volumeKey, isDown) && isDown)
            {
                _dispatcher.InvokeAsync(() => VolumeKeyPressed?.Invoke(this, volumeKey));
            }

            // Swallow the release too, so no app sees half of a key press.
            return SuppressVolumeKeys;
        }

        if (SystemKeyMap.LockFromVirtualKey(virtualKey) is LockKey lockKey)
        {
            if (isUp)
            {
                _heldLockKeys.Remove(virtualKey);
            }
            else if (_heldLockKeys.Add(virtualKey))
            {
                _dispatcher.InvokeAsync(() => LockKeyPressed?.Invoke(this, lockKey));
            }

            return false;
        }

        return MediaKeyMap.FromVirtualKey(virtualKey) is MediaKey mediaKey && HandleMediaKey(virtualKey, mediaKey, isDown);
    }

    private bool HandleMediaKey(int virtualKey, MediaKey key, bool isDown)
    {
        if (!isDown)
        {
            // Swallow the release exactly when the press was, whatever changed in between.
            return _takenMediaKeys.Remove(virtualKey);
        }

        if (!TakesMediaKeys())
        {
            _dispatcher.InvokeAsync(() => MediaKeyPressed?.Invoke(this, new MediaKeyPress(key, IsTaken: false)));
            return false;
        }

        // Holding play/pause must not flip it on and off.
        var now = Environment.TickCount64;
        var isRepeat = _takenMediaKeys.TryGetValue(virtualKey, out var last) && now - last < HeldKeyRepeatMs;
        _takenMediaKeys[virtualKey] = now;
        if (!isRepeat)
        {
            _dispatcher.InvokeAsync(() => MediaKeyPressed?.Invoke(this, new MediaKeyPress(key, IsTaken: true)));
        }

        return true;
    }
}

/// <summary>A press of a media key.</summary>
/// <param name="Key">The key.</param>
/// <param name="IsTaken">True when Windows never saw it, so the app has to act on it.</param>
internal readonly record struct MediaKeyPress(MediaKey Key, bool IsTaken);
