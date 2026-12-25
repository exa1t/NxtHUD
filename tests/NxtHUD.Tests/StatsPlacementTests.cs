using System.Globalization;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;

namespace NxtHUD.Tests;

public class StatsPlacementTests
{
    private const SystemStatsKinds LoadAndTransfer =
        SystemStatsKinds.Cpu | SystemStatsKinds.Ram | SystemStatsKinds.Gpu | SystemStatsKinds.Network | SystemStatsKinds.Disk;

    private static readonly SystemStats Stats = new()
    {
        CpuPercent = 10,
        RamPercent = 50,
        GpuPercent = 5,
        NetworkUpBytesPerSecond = 0,
        NetworkDownBytesPerSecond = 0,
        DiskReadBytesPerSecond = 0,
        DiskWriteBytesPerSecond = 0,
    };

    private const string Network = "▲ 0 KB/s  ▼ 0 KB/s";
    private const string Disk = "Disk R 0 KB/s  W 0 KB/s";

    /// <summary>One unit per character stands in for real text widths.</summary>
    private static double Width(string text) => text.Length;

    private static StatsContent Format(string? places) =>
        StatsFormatter.Format(Stats, LoadAndTransfer, CultureInfo.InvariantCulture, StatsPlace.FirstLine, places);

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("MOUSE=2")] // a 1.8 settings file
    public void Nothing_picked_keeps_the_layout_from_before_1_10(string? places)
    {
        Assert.Equal(("CPU 10%  •  RAM 50%  •  GPU 5%", Network + "  •  " + Disk), Format(places).Text);
    }

    [Fact]
    public void Any_figure_can_go_on_either_line()
    {
        Assert.Equal(
            ("RAM 50%  •  " + Network, "CPU 10%  •  GPU 5%  •  " + Disk),
            Format("CPU=2,GPU=2,NETWORK=1").Text);
    }

    [Fact]
    public void Everything_on_one_line_leaves_the_other_empty()
    {
        var (line1, line2) = Format("CPU=2,GPU=2,RAM=2").Text;

        Assert.Equal(string.Empty, line1);
        Assert.StartsWith("CPU 10%  •  RAM 50%", line2);
    }

    [Fact]
    public void With_room_for_everything_nothing_is_dropped()
    {
        var content = Format(null);

        Assert.Equal(content.Text, content.Fit(1000, Width));
    }

    [Fact]
    public void Only_the_line_that_is_too_wide_loses_figures()
    {
        // Line 2 is the wide one here: the disk goes, and line 1 stays whole.
        Assert.Equal(("CPU 10%  •  RAM 50%  •  GPU 5%", Network), Format(null).Fit(35, Width));
    }

    [Fact]
    public void Each_line_drops_its_least_important_figure_first()
    {
        var content = Format("CPU=2,GPU=2,NETWORK=1");

        // Line 2 (CPU, GPU, disk) drops the disk, then the GPU; line 1 drops the network before the RAM.
        Assert.Equal(("RAM 50%", "CPU 10%  •  GPU 5%"), content.Fit(20, Width));
        Assert.Equal(("RAM 50%", "CPU 10%"), content.Fit(10, Width));
    }

    [Fact]
    public void Nothing_is_shown_when_not_one_figure_fits()
    {
        Assert.Null(Format(null).Fit(3, Width));
        Assert.Null(StatsContent.Empty.Fit(1000, Width));
    }

    [Fact]
    public void Of_two_equal_devices_the_last_goes_first()
    {
        var stats = new SystemStats
        {
            BluetoothBatteries =
            [
                new BluetoothBatteryDevice("A4C139DF8C50", "One", 80, BluetoothDeviceKind.Headphones),
                new BluetoothBatteryDevice("E5190CCDF16D", "Two", 90, BluetoothDeviceKind.Keyboard),
            ],
        };
        var content = StatsFormatter.Format(stats, SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture);

        Assert.EndsWith("80%", content.Fit(8, Width)!.Value.Line1);
    }

    [Fact]
    public void A_device_can_be_left_out()
    {
        var stats = new SystemStats
        {
            CpuPercent = 10,
            BluetoothBatteries = [new BluetoothBatteryDevice("A4C139DF8C50", "One", 80, BluetoothDeviceKind.Headphones)],
        };

        var content = StatsFormatter.Format(
            stats, SystemStatsKinds.Cpu | SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture, StatsPlace.FirstLine, "A4C139DF8C50=0");

        Assert.Equal(("CPU 10%", string.Empty), content.Text);
    }

    [Fact]
    public void Forgetting_the_devices_keeps_the_figures()
    {
        Assert.Equal("CPU=2,MOUSE=1", StatsPlacement.WithoutDevices("A4C139DF8C50=2,CPU=2,E5190CCDF16D=0,MOUSE=1"));
    }

    [Theory]
    [InlineData(StatsPlace.Off)]
    [InlineData((StatsPlace)7)]
    public void The_battery_default_is_always_a_line(StatsPlace stored)
    {
        var settings = new AppSettings { StatsBatteryLine = stored };
        settings.Normalize();
        Assert.Equal(StatsPlace.FirstLine, settings.StatsBatteryLine);
    }
}
