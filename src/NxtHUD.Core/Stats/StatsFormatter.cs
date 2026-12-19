using System.Globalization;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.Stats;

/// <summary>Turns a <see cref="SystemStats"/> reading into the taskbar panel's two lines of text.</summary>
/// <remarks>
/// Line 1 holds the load figures (CPU, RAM, GPU, VRAM, GPU temperature); line 2 the transfer
/// rates (network, disk). Each battery goes on the line the user picked for it (or the default line); Bluetooth devices show
/// as an icon and their level. A figure that is switched on but could not be read shows as a dash,
/// except VRAM, GPU temperature and the mouse and Bluetooth batteries, which are left out when missing because many
/// PCs never report them (and a mouse can be switched off).
/// </remarks>
public static class StatsFormatter
{
    private const string Separator = "  •  ";
    private const string Missing = "–";

    /// <summary>LightningBolt in Segoe Fluent Icons / Segoe MDL2 Assets, before the level of a charging mouse.</summary>
    public const string ChargingGlyph = "\uE945";

    /// <summary>What to measure for the figures switched on in <paramref name="settings"/>.</summary>
    public static SystemStatsKinds KindsFor(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var kinds = SystemStatsKinds.None;
        if (settings.StatsShowCpu) kinds |= SystemStatsKinds.Cpu;
        if (settings.StatsShowRam) kinds |= SystemStatsKinds.Ram;
        if (settings.StatsShowGpu) kinds |= SystemStatsKinds.Gpu;
        if (settings.StatsShowVram) kinds |= SystemStatsKinds.Vram;
        if (settings.StatsShowGpuTemperature) kinds |= SystemStatsKinds.GpuTemperature;
        if (settings.StatsShowNetwork) kinds |= SystemStatsKinds.Network;
        if (settings.StatsShowDisk) kinds |= SystemStatsKinds.Disk;
        if (settings.StatsShowMouseBattery) kinds |= SystemStatsKinds.MouseBattery;
        if (settings.StatsShowBluetoothBattery) kinds |= SystemStatsKinds.BluetoothBattery;
        return kinds;
    }

    public static (string Line1, string Line2) Format(
        SystemStats stats,
        SystemStatsKinds kinds,
        CultureInfo? culture = null,
        StatsBatteryLine batteryLine = StatsBatteryLine.FirstLine,
        string? batteryLines = null) =>
        FormatVariants(stats, kinds, culture, batteryLine, batteryLines)[0];

    /// <summary>
    /// The panel's text from fullest to sparest: first everything, then with one figure fewer
    /// each step, the least important first, down to a single figure. When space is short the
    /// panel steps down this list instead of disappearing.
    /// </summary>
    /// <remarks>
    /// Figures go roughly from nice-to-know to essential: GPU temperature, VRAM, disk, GPU,
    /// network, RAM, Bluetooth batteries, the mouse battery, CPU.
    /// </remarks>
    public static IReadOnlyList<(string Line1, string Line2)> FormatVariants(
        SystemStats stats,
        SystemStatsKinds kinds,
        CultureInfo? culture = null,
        StatsBatteryLine batteryLine = StatsBatteryLine.FirstLine,
        string? batteryLines = null)
    {
        ArgumentNullException.ThrowIfNull(stats);
        culture ??= CultureInfo.CurrentCulture;

        var load = new List<Entry>();
        var transfer = new List<Entry>();
        var placement = BatteryPlacement.Parse(batteryLines);
        List<Entry> LineOf(string key) =>
            BatteryPlacement.LineFor(placement, key, batteryLine) == StatsBatteryLine.SecondLine ? transfer : load;

        if (kinds.HasFlag(SystemStatsKinds.Cpu)) load.Add(new("CPU " + Percent(stats.CpuPercent, culture), 9));
        if (kinds.HasFlag(SystemStatsKinds.Ram)) load.Add(new("RAM " + Percent(stats.RamPercent, culture), 6));
        if (kinds.HasFlag(SystemStatsKinds.Gpu)) load.Add(new("GPU " + Percent(stats.GpuPercent, culture), 4));
        if (kinds.HasFlag(SystemStatsKinds.Vram) && stats.VramBytes is { } vram) load.Add(new("VRAM " + Size(vram, culture), 2));
        if (kinds.HasFlag(SystemStatsKinds.GpuTemperature) && stats.GpuTemperatureC is { } temperature)
        {
            load.Add(new(string.Format(culture, "{0:0}°C", temperature), 1));
        }

        if (kinds.HasFlag(SystemStatsKinds.Network))
        {
            transfer.Add(new("▲ " + Rate(stats.NetworkUpBytesPerSecond, culture) + "  ▼ " + Rate(stats.NetworkDownBytesPerSecond, culture), 5));
        }

        if (kinds.HasFlag(SystemStatsKinds.Disk))
        {
            transfer.Add(new("Disk R " + Rate(stats.DiskReadBytesPerSecond, culture) + "  W " + Rate(stats.DiskWriteBytesPerSecond, culture), 3));
        }

        if (kinds.HasFlag(SystemStatsKinds.MouseBattery) && stats.MouseBatteryPercent is { } mouse)
        {
            // The same mouse icon as a Bluetooth mouse, so both kinds of mouse look alike.
            var charging = stats.MouseBatteryCharging ? ChargingGlyph + " " : string.Empty;
            LineOf(BatteryPlacement.MouseKey).Add(new(BluetoothBattery.Glyph(BluetoothDeviceKind.Mouse) + " " + charging + Percent(mouse, culture), 8));
        }

        if (kinds.HasFlag(SystemStatsKinds.BluetoothBattery) && stats.BluetoothBatteries is { Count: > 0 } devices)
        {
            var labels = BluetoothBattery.Labels(devices, culture);
            for (var i = 0; i < devices.Count; i++)
            {
                LineOf(devices[i].Id).Add(new Entry(labels[i], 7));
            }
        }

        var variants = new List<(string, string)> { Join(load, transfer, null) };

        // Least important first; among equals, the last one shown goes first.
        var all = load.Concat(transfer).ToList();
        var dropOrder = all
            .Select((entry, index) => (entry, index))
            .OrderBy(item => item.entry.Priority)
            .ThenByDescending(item => item.index)
            .Select(item => item.entry)
            .Take(Math.Max(0, all.Count - 1));

        var dropped = new HashSet<Entry>(ReferenceEqualityComparer.Instance);
        foreach (var entry in dropOrder)
        {
            dropped.Add(entry);
            variants.Add(Join(load, transfer, dropped));
        }

        return variants;
    }

    private static (string, string) Join(List<Entry> load, List<Entry> transfer, HashSet<Entry>? dropped)
    {
        string Line(List<Entry> entries) =>
            string.Join(Separator, entries.Where(entry => dropped is null || !dropped.Contains(entry)).Select(entry => entry.Text));

        return (Line(load), Line(transfer));
    }

    /// <summary>One figure on the panel; the higher <see cref="Priority"/>, the longer it stays when space is short.</summary>
    private sealed class Entry(string text, int priority)
    {
        public string Text { get; } = text;

        public int Priority { get; } = priority;
    }

    /// <summary>A whole percentage, such as "13%".</summary>
    public static string Percent(double? value, CultureInfo culture) =>
        value is { } v ? string.Format(culture, "{0:0}%", Math.Clamp(v, 0, 100)) : Missing;

    /// <summary>A transfer rate in the largest unit that keeps it readable: "0 KB/s", "340 KB/s", "1.2 MB/s", "45 MB/s".</summary>
    public static string Rate(double? bytesPerSecond, CultureInfo culture)
    {
        if (bytesPerSecond is not { } bytes)
        {
            return Missing;
        }

        bytes = Math.Max(0, bytes);
        const double Kb = 1024;
        const double Mb = Kb * 1024;
        const double Gb = Mb * 1024;

        return bytes switch
        {
            < Mb => string.Format(culture, "{0:0} KB/s", bytes / Kb),
            < 100 * Mb => string.Format(culture, "{0:0.0} MB/s", bytes / Mb),
            < Gb => string.Format(culture, "{0:0} MB/s", bytes / Mb),
            _ => string.Format(culture, "{0:0.0} GB/s", bytes / Gb),
        };
    }

    /// <summary>An amount of memory: "512 MB" or "2.1 GB".</summary>
    public static string Size(double bytes, CultureInfo culture)
    {
        const double Mb = 1024 * 1024;
        const double Gb = Mb * 1024;
        return bytes < Gb
            ? string.Format(culture, "{0:0} MB", Math.Max(0, bytes) / Mb)
            : string.Format(culture, "{0:0.0} GB", bytes / Gb);
    }
}
