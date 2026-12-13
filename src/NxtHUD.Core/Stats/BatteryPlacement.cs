using NxtHUD.Core.Settings;

namespace NxtHUD.Core.Stats;

/// <summary>
/// Which line of the stats panel each battery goes on, stored as a sorted list such as
/// "A4C139DF8C50=2,MOUSE=1". A battery not in the list goes on the default line.
/// </summary>
/// <remarks>
/// Kept as a string, not a dictionary, so settings compare by value. Bluetooth devices are keyed
/// by their address; the wireless mouse by <see cref="MouseKey"/>.
/// </remarks>
public static class BatteryPlacement
{
    /// <summary>The key of the wireless mouse battery.</summary>
    public const string MouseKey = "MOUSE";

    /// <summary>The lines chosen in a stored list, by upper-case key.</summary>
    public static Dictionary<string, StatsBatteryLine> Parse(string? list)
    {
        var lines = new Dictionary<string, StatsBatteryLine>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = item.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0)
            {
                continue;
            }

            var line = parts[1] switch
            {
                "1" => StatsBatteryLine.FirstLine,
                "2" => StatsBatteryLine.SecondLine,
                _ => (StatsBatteryLine?)null,
            };

            if (line is { } value)
            {
                lines[parts[0]] = value;
            }
        }

        return lines;
    }

    /// <summary>The line for one battery: its own choice, or <paramref name="fallback"/>.</summary>
    public static StatsBatteryLine LineFor(IReadOnlyDictionary<string, StatsBatteryLine> lines, string key, StatsBatteryLine fallback) =>
        lines.TryGetValue(key, out var line) ? line : fallback;

    /// <summary>Records the line for one battery, keeping the list sorted so equal lists compare equal.</summary>
    public static string Set(string? list, string key, StatsBatteryLine line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var lines = Parse(list);
        lines[key.Trim().ToUpperInvariant()] = line;
        return string.Join(',', lines
            .Select(pair => (Key: pair.Key.ToUpperInvariant(), pair.Value))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={(pair.Value == StatsBatteryLine.SecondLine ? 2 : 1)}"));
    }
}
