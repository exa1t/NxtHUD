using System.Globalization;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.Stats;

/// <summary>Turns a <see cref="SystemStats"/> reading into the figures on the taskbar panel's two lines.</summary>
/// <remarks>
/// Each figure goes on the line the user picked for it (see <see cref="StatsPlacement"/>). Out of
/// the box line 1 holds the load figures (CPU, RAM, GPU, VRAM, GPU temperature) and line 2 the
/// transfer rates (network, disk). Bluetooth devices show as an icon and their level. A figure that
/// is switched on but could not be read shows as a dash, except VRAM, GPU temperature and the mouse
/// and Bluetooth batteries, which are left out when missing because many PCs never report them (and
/// a mouse can be switched off).
/// </remarks>
public static class StatsFormatter
{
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
        if (settings.StatsShowApps && (settings.StatsShowCpu || settings.StatsShowRam)) kinds |= SystemStatsKinds.Apps;
        return kinds;
    }

    /// <summary>The panel's figures, each on its line.</summary>
    /// <param name="stats">The latest reading.</param>
    /// <param name="kinds">The figures switched on.</param>
    /// <param name="culture">For the number format; null means the current one.</param>
    /// <param name="batteryDefault">The line batteries go on unless <paramref name="places"/> says otherwise.</param>
    /// <param name="places">The stored list of places (see <see cref="StatsPlacement"/>).</param>
    /// <remarks>
    /// When space is short, figures go roughly from nice-to-know to essential: GPU temperature,
    /// VRAM, disk, GPU, network, RAM, Bluetooth batteries, the mouse battery, CPU.
    /// </remarks>
    public static StatsContent Format(
        SystemStats stats,
        SystemStatsKinds kinds,
        CultureInfo? culture = null,
        StatsPlace batteryDefault = StatsPlace.FirstLine,
        string? places = null)
    {
        ArgumentNullException.ThrowIfNull(stats);
        culture ??= CultureInfo.CurrentCulture;

        var line1 = new List<StatsFigure>();
        var line2 = new List<StatsFigure>();
        var chosen = StatsPlacement.Parse(places);

        void Add(string key, string text, int priority)
        {
            switch (StatsPlacement.PlaceOf(chosen, key, batteryDefault))
            {
                case StatsPlace.FirstLine:
                    line1.Add(new StatsFigure(text, priority));
                    break;
                case StatsPlace.SecondLine:
                    line2.Add(new StatsFigure(text, priority));
                    break;
            }
        }

        if (kinds.HasFlag(SystemStatsKinds.Cpu)) Add(StatsPlacement.CpuKey, "CPU " + Percent(stats.CpuPercent, culture), 9);
        if (kinds.HasFlag(SystemStatsKinds.Ram)) Add(StatsPlacement.RamKey, "RAM " + Percent(stats.RamPercent, culture), 6);
        if (kinds.HasFlag(SystemStatsKinds.Gpu)) Add(StatsPlacement.GpuKey, "GPU " + Percent(stats.GpuPercent, culture), 4);
        if (kinds.HasFlag(SystemStatsKinds.Vram) && stats.VramBytes is { } vram)
        {
            Add(StatsPlacement.VramKey, "VRAM " + Size(vram, culture), 2);
        }

        if (kinds.HasFlag(SystemStatsKinds.GpuTemperature) && stats.GpuTemperatureC is { } temperature)
        {
            Add(StatsPlacement.GpuTemperatureKey, string.Format(culture, "{0:0}°C", temperature), 1);
        }

        if (kinds.HasFlag(SystemStatsKinds.Network))
        {
            Add(StatsPlacement.NetworkKey, "▲ " + Rate(stats.NetworkUpBytesPerSecond, culture) + "  ▼ " + Rate(stats.NetworkDownBytesPerSecond, culture), 5);
        }

        if (kinds.HasFlag(SystemStatsKinds.Disk))
        {
            Add(StatsPlacement.DiskKey, "Disk R " + Rate(stats.DiskReadBytesPerSecond, culture) + "  W " + Rate(stats.DiskWriteBytesPerSecond, culture), 3);
        }

        if (kinds.HasFlag(SystemStatsKinds.MouseBattery) && stats.MouseBatteryPercent is { } mouse)
        {
            // The same mouse icon as a Bluetooth mouse, so both kinds of mouse look alike.
            var charging = stats.MouseBatteryCharging ? ChargingGlyph + " " : string.Empty;
            Add(StatsPlacement.MouseKey, BluetoothBattery.Glyph(BluetoothDeviceKind.Mouse) + " " + charging + Percent(mouse, culture), 8);
        }

        if (kinds.HasFlag(SystemStatsKinds.BluetoothBattery) && stats.BluetoothBatteries is { Count: > 0 } devices)
        {
            var labels = BluetoothBattery.Labels(devices, culture);
            for (var i = 0; i < devices.Count; i++)
            {
                Add(devices[i].Id, labels[i], 7);
            }
        }

        return new StatsContent(line1, line2);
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

    /// <summary>The top of a graph for rates up to <paramref name="highest"/>: 1, 2 or 5 with zeros, in the unit it is shown in.</summary>
    public static double RateScale(double highest)
    {
        var unit = 1024.0;
        while (highest > 1000 * unit && unit < 1024.0 * 1024 * 1024)
        {
            unit *= 1024;
        }

        for (var step = unit; ; step *= 10)
        {
            foreach (var top in new[] { step, 2 * step, 5 * step })
            {
                if (highest <= top)
                {
                    return top;
                }
            }
        }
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
