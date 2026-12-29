namespace NxtHUD.Core.Devices;

/// <summary>
/// Holds back the battery level of a Bluetooth device that has just connected, until it can be trusted.
/// </summary>
/// <remarks>
/// Windows keeps a device's last level after it disconnects and hands that out again when it comes
/// back, until the device has reported a new one some seconds later. Headphones that were put away at
/// 20% and charged would show 20%, and could set off the low battery warning. So a level counts once it
/// has changed, or has stayed the same for <see cref="HoldTime"/>.
/// </remarks>
public sealed class BluetoothBatterySettling
{
    /// <summary>How long an unchanged level is held back after a device connects.</summary>
    public static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(20);

    /// <summary>How long after connecting a device is worth reading often.</summary>
    public static readonly TimeSpan WatchTime = TimeSpan.FromSeconds(90);

    private readonly Dictionary<string, Arrival> _arrivals = new(StringComparer.Ordinal);
    private bool _started;

    /// <summary>Whether a device connected so recently that its level should be read again soon.</summary>
    public bool ReadOften { get; private set; }

    /// <summary>Takes a new reading and returns the devices whose level can be shown.</summary>
    /// <param name="devices">The connected devices with the level Windows gives for each.</param>
    /// <param name="now">Time since any fixed moment.</param>
    public List<BluetoothBatteryDevice> Update(IReadOnlyList<BluetoothBatteryDevice> devices, TimeSpan now)
    {
        // A device that left starts over when it comes back.
        foreach (var gone in _arrivals.Keys.Where(id => devices.All(device => device.Id != id)).ToList())
        {
            _arrivals.Remove(gone);
        }

        var shown = new List<BluetoothBatteryDevice>();
        ReadOften = false;
        foreach (var device in devices)
        {
            if (!_arrivals.TryGetValue(device.Id, out var arrival))
            {
                // Devices in the first reading were connected before anyone looked: nothing to wait for.
                arrival = new Arrival(now, device.Percent, Settled: !_started);
            }

            var age = now - arrival.At;
            arrival = arrival with { Settled = arrival.Settled || device.Percent != arrival.Percent || age >= HoldTime };
            _arrivals[device.Id] = arrival;
            ReadOften |= age < WatchTime;
            if (arrival.Settled)
            {
                shown.Add(device);
            }
        }

        _started = true;
        return shown;
    }

    private sealed record Arrival(TimeSpan At, int Percent, bool Settled);
}
