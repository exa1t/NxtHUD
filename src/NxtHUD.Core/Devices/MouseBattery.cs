namespace NxtHUD.Core.Devices;

/// <summary>Reports the battery level of a wireless mouse, where one is connected and supported.</summary>
public interface IMouseBatterySource
{
    /// <summary>Last level read, 1 to 100, or <see langword="null"/> while no supported mouse answers.</summary>
    int? Percent { get; }

    /// <summary>True while the mouse says it is charging. False when it is not, or cannot tell.</summary>
    bool IsCharging { get; }

    /// <summary>Raised on the UI thread when <see cref="Percent"/> or <see cref="IsCharging"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Starts or stops asking the mouse. Stopping clears <see cref="Percent"/>.</summary>
    void SetActive(bool active);
}

/// <summary>
/// The battery query of mice on a Yichip 2.4 GHz receiver (USB VID 0x3151, PID 0x402D), such as
/// the AJAZZ AJ159 and the Attack Shark R2.
/// </summary>
/// <remarks>
/// Windows only knows the battery of Bluetooth devices. These receivers answer a status request
/// on their vendor interface (usage page 0xFFFF, 64-byte feature reports without a report id):
/// send <see cref="StatusCommand"/> as the first byte, read the feature report back, and the
/// battery percentage is in byte 2. This is what the maker's own software polls.
/// </remarks>
public static class YichipMouseBattery
{
    public const ushort VendorId = 0x3151;

    public const ushort ReceiverProductId = 0x402D;

    /// <summary>The receiver's vendor interface, which carries the feature reports.</summary>
    public const int VendorInterface = 2;

    public const byte StatusCommand = 0xF7;

    /// <summary>Payload size of the feature reports, without the report id byte.</summary>
    public const int ReportLength = 64;

    /// <summary>The status request, without the report id byte.</summary>
    public static byte[] BuildStatusRequest()
    {
        var request = new byte[ReportLength];
        request[0] = StatusCommand;
        return request;
    }

    /// <summary>
    /// Reads the battery percentage from a status reply (without the report id byte), or returns
    /// <see langword="null"/> when the reply holds none: an empty reply comes back while the
    /// mouse is off or out of range, and 0% only happens then too.
    /// </summary>
    public static int? ParseStatusReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 3)
        {
            return null;
        }

        var percent = reply[2];
        return percent is >= 1 and <= 100 ? percent : null;
    }

    /// <summary>
    /// Byte 4 of a status reply: 0 while the mouse is awake and linked to the receiver, 1 when it
    /// is asleep, switched off or in Bluetooth mode. The receiver keeps repeating the last level
    /// it heard meanwhile. Seen on an AJAZZ AJ159 Pro, which falls asleep about 30 s after it
    /// stops moving.
    /// </summary>
    public static bool IsMouseAway(ReadOnlySpan<byte> reply) => reply.Length >= 5 && reply[4] == 1;
}

/// <summary>
/// Decides when to warn about a low mouse battery: once when the level first drops below the
/// threshold, and again only after the mouse has been charged back above it.
/// </summary>
public sealed class LowBatteryAlert
{
    /// <summary>How far above the threshold the level must climb before the warning can return.</summary>
    public const int Rearm = 5;

    private bool _warned;

    /// <summary>Feeds a new reading; returns true when the warning should be shown now.</summary>
    public bool Update(int? percent, int threshold)
    {
        if (percent is not { } level)
        {
            return false;
        }

        if (level < threshold)
        {
            if (_warned)
            {
                return false;
            }

            _warned = true;
            return true;
        }

        if (level >= threshold + Rearm)
        {
            _warned = false;
        }

        return false;
    }
}

/// <summary>
/// Remembers the last level of a mouse that falls asleep, so the level does not come and go with
/// every pause. Receivers tell a sleeping mouse from a switched-off one no better than "not
/// here", so the level is dropped once the mouse has been away for <see cref="Duration"/>.
/// </summary>
public sealed class SleepingMouseLevel
{
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(10);

    private int? _level;
    private TimeSpan _heardAt;

    /// <summary>True once a level was shown since the receiver was plugged in, even if it has run out since.</summary>
    private bool _started;

    /// <summary>Feeds a new reading and returns the level to show.</summary>
    /// <param name="connected">False when neither the mouse nor its dongle is plugged in.</param>
    /// <param name="percent">The level read, or null when the mouse did not answer.</param>
    /// <param name="now">A steady clock, such as the time since the system started.</param>
    /// <param name="away">
    /// True when the receiver answered with a level but says the mouse is not there: that level
    /// is the last one it heard. Seen first, it counts as heard now.
    /// </param>
    public int? Update(bool connected, int? percent, TimeSpan now, bool away = false)
    {
        if (!connected)
        {
            _started = false;
            _level = null;
        }
        else if (percent is not null && (!away || !_started))
        {
            _level = percent;
            _heardAt = now;
            _started = true;
        }
        else if (now - _heardAt >= Duration)
        {
            _level = null;
        }

        return _level;
    }

    public void Clear()
    {
        _level = null;
        _started = false;
    }
}

/// <summary>
/// The 2.4 GHz mouse battery, hidden while a Bluetooth mouse is connected: a mouse with both
/// modes keeps its receiver answering with the last level it heard after switching to
/// Bluetooth, and the Bluetooth list already shows that mouse.
/// </summary>
public sealed class ReceiverMouseBatterySource : IMouseBatterySource, IDisposable
{
    private readonly IMouseBatterySource _receiver;
    private readonly IBluetoothBatterySource? _bluetooth;
    private int? _percent;
    private bool _isCharging;

    /// <param name="receiver">The battery read through the 2.4 GHz receiver.</param>
    /// <param name="bluetooth">Connected Bluetooth devices; null to never hide the receiver's level.</param>
    public ReceiverMouseBatterySource(IMouseBatterySource receiver, IBluetoothBatterySource? bluetooth)
    {
        ArgumentNullException.ThrowIfNull(receiver);

        _receiver = receiver;
        _bluetooth = bluetooth;
        (_percent, _isCharging) = Current();
        _receiver.Changed += OnChanged;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed += OnChanged;
        }
    }

    public event EventHandler? Changed;

    public int? Percent => _percent;

    public bool IsCharging => _isCharging;

    /// <summary>True while a Bluetooth mouse is connected.</summary>
    public bool BluetoothMouseConnected =>
        _bluetooth?.Devices.Any(device => device.Kind == BluetoothDeviceKind.Mouse) == true;

    public void SetActive(bool active) => _receiver.SetActive(active);

    public void Dispose()
    {
        _receiver.Changed -= OnChanged;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed -= OnChanged;
        }
    }

    private (int? Percent, bool IsCharging) Current() =>
        BluetoothMouseConnected ? (null, false) : (_receiver.Percent, _receiver.IsCharging);

    private void OnChanged(object? sender, EventArgs e)
    {
        var current = Current();
        if (current == (_percent, _isCharging))
        {
            return;
        }

        (_percent, _isCharging) = current;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
