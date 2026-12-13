namespace NxtHUD.Core.Devices;

/// <summary>Reports the battery level of a wireless mouse, where one is connected and supported.</summary>
public interface IMouseBatterySource
{
    /// <summary>Last level read, 1 to 100, or <see langword="null"/> while no supported mouse answers.</summary>
    int? Percent { get; }

    /// <summary>Raised on the UI thread when <see cref="Percent"/> changes.</summary>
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
/// The 2.4 GHz mouse battery, hidden while a Bluetooth mouse is connected: a mouse with both
/// modes keeps its receiver answering with the last level it heard after switching to
/// Bluetooth, and the Bluetooth list already shows that mouse.
/// </summary>
public sealed class ReceiverMouseBatterySource : IMouseBatterySource, IDisposable
{
    private readonly IMouseBatterySource _receiver;
    private readonly IBluetoothBatterySource? _bluetooth;
    private int? _percent;

    /// <param name="receiver">The battery read through the 2.4 GHz receiver.</param>
    /// <param name="bluetooth">Connected Bluetooth devices; null to never hide the receiver's level.</param>
    public ReceiverMouseBatterySource(IMouseBatterySource receiver, IBluetoothBatterySource? bluetooth)
    {
        ArgumentNullException.ThrowIfNull(receiver);

        _receiver = receiver;
        _bluetooth = bluetooth;
        _percent = Current();
        _receiver.Changed += OnChanged;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed += OnChanged;
        }
    }

    public event EventHandler? Changed;

    public int? Percent => _percent;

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

    private int? Current() => BluetoothMouseConnected ? null : _receiver.Percent;

    private void OnChanged(object? sender, EventArgs e)
    {
        var percent = Current();
        if (percent == _percent)
        {
            return;
        }

        _percent = percent;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
