using NxtHUD.Core.Devices;

namespace NxtHUD.Tests;

public class BluetoothBatterySettlingTests
{
    private readonly BluetoothBatterySettling _settling = new();

    private static BluetoothBatteryDevice Buds(int percent) => new("A4C139DF8C50", "Buds", percent);

    private static BluetoothBatteryDevice Mouse(int percent) => new("E5190CCDF16D", "Mouse", percent);

    private List<BluetoothBatteryDevice> At(double seconds, params BluetoothBatteryDevice[] devices) =>
        _settling.Update(devices, TimeSpan.FromSeconds(seconds));

    [Fact]
    public void Devices_that_were_already_connected_show_at_once()
    {
        Assert.Equal([Buds(60)], At(0, Buds(60)));
    }

    [Fact]
    public void The_level_from_last_time_is_never_shown_when_the_device_reports_a_new_one()
    {
        At(0);
        Assert.Empty(At(100, Buds(20)));
        Assert.Empty(At(103, Buds(20)));
        Assert.Equal([Buds(100)], At(106, Buds(100)));
    }

    [Fact]
    public void A_level_that_stays_the_same_shows_after_the_hold_time()
    {
        At(0);
        Assert.Empty(At(100, Buds(80)));
        Assert.Empty(At(119, Buds(80)));
        Assert.Equal([Buds(80)], At(120, Buds(80)));
    }

    [Fact]
    public void Once_shown_it_stays_when_the_level_returns_to_the_first_one()
    {
        At(0);
        At(100, Buds(80));
        At(103, Buds(90));
        Assert.Equal([Buds(80)], At(106, Buds(80)));
    }

    [Fact]
    public void A_device_that_comes_back_is_held_again()
    {
        At(0, Buds(40));
        Assert.Empty(At(60));
        Assert.Empty(At(900, Buds(40)));
        Assert.Equal([Buds(100)], At(903, Buds(100)));
    }

    [Fact]
    public void Other_devices_keep_showing_meanwhile()
    {
        At(0, Mouse(70));
        Assert.Equal([Mouse(70)], At(60, Buds(20), Mouse(70)));
        Assert.Equal([Buds(100), Mouse(70)], At(63, Buds(100), Mouse(70)));
    }

    [Fact]
    public void Reads_often_only_for_a_while_after_a_device_connects()
    {
        At(0);
        Assert.False(_settling.ReadOften);
        At(100, Buds(20));
        Assert.True(_settling.ReadOften);
        At(189, Buds(20));
        Assert.True(_settling.ReadOften);
        At(190, Buds(20));
        Assert.False(_settling.ReadOften);
    }
}
