namespace NxtHUD.Core.Stats;

/// <summary>Which figures a <see cref="ISystemStatsSource"/> should measure.</summary>
[Flags]
public enum SystemStatsKinds
{
    None = 0,
    Cpu = 1,
    Ram = 2,
    Gpu = 4,
    Vram = 8,
    GpuTemperature = 16,
    Network = 32,
    Disk = 64,

    /// <summary>Battery of a supported wireless mouse (read by its own source, not measured here).</summary>
    MouseBattery = 128,

    /// <summary>Battery levels of connected Bluetooth devices (read by their own source).</summary>
    BluetoothBattery = 256,

    /// <summary>The apps that use the most processor time and memory.</summary>
    Apps = 512,
}

/// <summary>
/// One reading of the system's load. Each figure is <see langword="null"/> when it was not asked
/// for or could not be read (for example a GPU temperature the driver does not report).
/// </summary>
public sealed record SystemStats
{
    /// <summary>Processor use across all cores, 0 to 100.</summary>
    public double? CpuPercent { get; init; }

    /// <summary>Physical memory in use, 0 to 100.</summary>
    public double? RamPercent { get; init; }

    /// <summary>The same in bytes.</summary>
    public double? RamUsedBytes { get; init; }

    /// <summary>Physical memory there is, in bytes.</summary>
    public double? RamTotalBytes { get; init; }

    /// <summary>Busiest GPU engine, 0 to 100, as Task Manager shows it.</summary>
    public double? GpuPercent { get; init; }

    /// <summary>Dedicated GPU memory in use, in bytes.</summary>
    public double? VramBytes { get; init; }

    /// <summary>Hottest GPU, in degrees Celsius.</summary>
    public double? GpuTemperatureC { get; init; }

    public double? NetworkUpBytesPerSecond { get; init; }

    public double? NetworkDownBytesPerSecond { get; init; }

    public double? DiskReadBytesPerSecond { get; init; }

    public double? DiskWriteBytesPerSecond { get; init; }

    /// <summary>The apps that use the most processor time, in percent, most first.</summary>
    public IReadOnlyList<AppUsage>? TopCpu { get; init; }

    /// <summary>The apps that use the most memory, in bytes, most first.</summary>
    public IReadOnlyList<AppUsage>? TopMemory { get; init; }

    /// <summary>Battery of a supported wireless mouse, 1 to 100.</summary>
    public int? MouseBatteryPercent { get; init; }

    /// <summary>Whether that mouse is charging.</summary>
    public bool MouseBatteryCharging { get; init; }

    /// <summary>Connected Bluetooth devices with a battery level, already without the hidden ones.</summary>
    public IReadOnlyList<Devices.BluetoothBatteryDevice>? BluetoothBatteries { get; init; }
}

/// <summary>Measures the system's load at a steady pace while something shows it.</summary>
public interface ISystemStatsSource
{
    /// <summary>Raised on the UI thread with each new reading while active.</summary>
    event EventHandler<SystemStats>? Updated;

    /// <summary>Starts, changes or stops measuring.</summary>
    /// <param name="kinds">What to measure; <see cref="SystemStatsKinds.None"/> stops.</param>
    /// <param name="interval">Time between readings.</param>
    void SetActive(SystemStatsKinds kinds, TimeSpan interval);
}
