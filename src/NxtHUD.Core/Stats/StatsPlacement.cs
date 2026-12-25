using NxtHUD.Core.Settings;

namespace NxtHUD.Core.Stats;

/// <summary>
/// Where each figure of the stats panel goes, stored as a sorted list such as
/// "A4C139DF8C50=2,DISK=1,MOUSE=1". A figure that is not in the list goes on its default line.
/// </summary>
/// <remarks>
/// Kept as a string, not a dictionary, so settings compare by value. Bluetooth devices are keyed
/// by their address, everything else by the constants below. "=0" leaves a single Bluetooth device
/// out of the panel; the other figures have their own on/off settings.
/// </remarks>
public static class StatsPlacement
{
    public const string CpuKey = "CPU";
    public const string RamKey = "RAM";
    public const string GpuKey = "GPU";
    public const string VramKey = "VRAM";
    public const string GpuTemperatureKey = "GPUTEMP";
    public const string NetworkKey = "NETWORK";
    public const string DiskKey = "DISK";

    /// <summary>The key of the wireless mouse battery.</summary>
    public const string MouseKey = "MOUSE";

    private static readonly HashSet<string> FigureKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        CpuKey, RamKey, GpuKey, VramKey, GpuTemperatureKey, NetworkKey, DiskKey, MouseKey,
    };

    /// <summary>The places chosen in a stored list, by upper-case key.</summary>
    public static Dictionary<string, StatsPlace> Parse(string? list)
    {
        var places = new Dictionary<string, StatsPlace>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = item.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0)
            {
                continue;
            }

            var place = parts[1] switch
            {
                "0" => StatsPlace.Off,
                "1" => StatsPlace.FirstLine,
                "2" => StatsPlace.SecondLine,
                _ => (StatsPlace?)null,
            };

            if (place is { } value)
            {
                places[parts[0]] = value;
            }
        }

        return places;
    }

    /// <summary>
    /// The place for one figure: its own choice, or its default. The network and disk rates start
    /// on line 2, batteries on <paramref name="batteryDefault"/>, everything else on line 1.
    /// </summary>
    public static StatsPlace PlaceOf(IReadOnlyDictionary<string, StatsPlace> places, string key, StatsPlace batteryDefault)
    {
        if (places.TryGetValue(key, out var place))
        {
            return place;
        }

        return key switch
        {
            NetworkKey or DiskKey => StatsPlace.SecondLine,
            CpuKey or RamKey or GpuKey or VramKey or GpuTemperatureKey => StatsPlace.FirstLine,
            _ => batteryDefault,
        };
    }

    /// <summary>Records the place for one figure, keeping the list sorted so equal lists compare equal.</summary>
    public static string Set(string? list, string key, StatsPlace place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var places = Parse(list);
        places[key.Trim()] = place;
        return Join(places);
    }

    /// <summary>Forgets what was picked for single Bluetooth devices, so they all follow the default again.</summary>
    public static string WithoutDevices(string? list) =>
        Join(Parse(list).Where(pair => FigureKeys.Contains(pair.Key)));

    private static string Join(IEnumerable<KeyValuePair<string, StatsPlace>> places) =>
        string.Join(',', places
            .Select(pair => (Key: pair.Key.ToUpperInvariant(), pair.Value))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={(int)pair.Value}"));
}
