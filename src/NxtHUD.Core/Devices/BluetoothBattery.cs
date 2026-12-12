using System.Globalization;

namespace NxtHUD.Core.Devices;

/// <summary>A connected Bluetooth device and the battery level Windows reports for it.</summary>
/// <param name="Id">The device's Bluetooth address as 12 upper-case hex digits, such as "A4C139DF8C50".</param>
/// <param name="Name">The name Windows shows for the device.</param>
/// <param name="Percent">Battery level, 0 to 100.</param>
public sealed record BluetoothBatteryDevice(string Id, string Name, int Percent);

/// <summary>Reports the battery levels of connected Bluetooth devices that have one.</summary>
public interface IBluetoothBatterySource
{
    /// <summary>Connected devices with a battery level, in a stable order; empty while inactive.</summary>
    IReadOnlyList<BluetoothBatteryDevice> Devices { get; }

    /// <summary>Raised on the UI thread when <see cref="Devices"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Starts or stops reading. Stopping clears <see cref="Devices"/>.</summary>
    void SetActive(bool active);
}

/// <summary>Helpers for Bluetooth battery levels and the list of devices the user chose to hide.</summary>
/// <remarks>
/// Windows keeps the level of every paired device in the device property
/// {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2: Bluetooth LE devices with a battery service, and
/// headsets that report it over the hands-free profile. It keeps the last value after a device
/// disconnects, so only connected devices count.
/// </remarks>
public static class BluetoothBattery
{
    /// <summary>The device property that holds the battery level, in the "{fmtid} pid" form WinRT takes.</summary>
    public const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    /// <summary>
    /// The device address from an association endpoint id such as
    /// "BluetoothLE#BluetoothLE28:c5:d2:ec:68:e5-e5:19:0c:cd:f1:6d" (radio address, then the device's),
    /// or null when the id does not end in an address.
    /// </summary>
    public static string? AddressFromEndpointId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length < 17)
        {
            return null;
        }

        var tail = id[^17..];
        Span<char> digits = stackalloc char[12];
        var count = 0;
        for (var i = 0; i < tail.Length; i++)
        {
            var c = tail[i];
            if (i % 3 == 2)
            {
                if (c != ':')
                {
                    return null;
                }

                continue;
            }

            if (!char.IsAsciiHexDigit(c))
            {
                return null;
            }

            digits[count++] = char.ToUpperInvariant(c);
        }

        return new string(digits);
    }

    /// <summary>A battery property value as a percentage, or null when it is not one.</summary>
    public static int? ToPercent(object? value)
    {
        var number = value switch
        {
            byte b => b,
            sbyte s => s,
            ushort u => u,
            short s => s,
            uint u => u <= 100 ? (int)u : -1,
            int i => i,
            _ => -1,
        };

        return number is >= 0 and <= 100 ? number : null;
    }

    /// <summary>The ids in a stored hidden-devices list ("A4C139DF8C50,E5190CCDF16D").</summary>
    public static HashSet<string> ParseIds(string? list) =>
        new((list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds or removes one id in a stored list, keeping it sorted so equal lists compare equal.</summary>
    public static string SetHidden(string? list, string id, bool hidden)
    {
        var ids = ParseIds(list);
        if (hidden)
        {
            ids.Add(id.ToUpperInvariant());
        }
        else
        {
            ids.Remove(id);
        }

        return string.Join(',', ids.Select(i => i.ToUpperInvariant()).Order(StringComparer.Ordinal));
    }

    /// <summary>The devices not in the stored hidden list.</summary>
    public static IReadOnlyList<BluetoothBatteryDevice> Visible(IReadOnlyList<BluetoothBatteryDevice> devices, string? hidden)
    {
        if (devices.Count == 0 || string.IsNullOrEmpty(hidden))
        {
            return devices;
        }

        var ids = ParseIds(hidden);
        return devices.Where(device => !ids.Contains(device.Id)).ToList();
    }

    /// <summary>A name short enough for the taskbar: trimmed, and cut with an ellipsis past <paramref name="max"/> characters.</summary>
    public static string ShortName(string name, int max = 14)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length <= max)
        {
            return trimmed;
        }

        return trimmed[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>For the taskbar: "soundcore R60i… 80%".</summary>
    public static string Label(BluetoothBatteryDevice device, CultureInfo culture) =>
        string.Format(culture, "{0} {1:0}%", ShortName(device.Name), device.Percent);
}
