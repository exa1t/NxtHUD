using System.Globalization;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

/// <summary>An <see cref="IBluetoothBatterySource"/> whose devices the test sets by hand.</summary>
internal sealed class FakeBluetoothBatterySource : IBluetoothBatterySource
{
    public IReadOnlyList<BluetoothBatteryDevice> Devices { get; private set; } = [];

    public bool Active { get; private set; }

    public event EventHandler? Changed;

    public void SetActive(bool active) => Active = active;

    public void Report(params BluetoothBatteryDevice[] devices)
    {
        Devices = devices;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public class BluetoothBatteryTests
{
    private static readonly BluetoothBatteryDevice Headphones = new("A4C139DF8C50", "soundcore R60i NC", 80);
    private static readonly BluetoothBatteryDevice Keyboard = new("E5190CCDF16D", "AULA-F75 5.0 KB", 90);

    [Theory]
    [InlineData("BluetoothLE#BluetoothLE28:c5:d2:ec:68:e5-e5:19:0c:cd:f1:6d", "E5190CCDF16D")]
    [InlineData("Bluetooth#Bluetooth28:c5:d2:ec:68:e5-a4:c1:39:df:8c:50", "A4C139DF8C50")]
    [InlineData("Bluetooth#Bluetooth28:c5:d2:ec:68:e5-a4:c1:39:df:8c", null)]
    [InlineData("SWD\\MMDEVAPI\\{0.0.0.00000000}.{guid-guid-guid}", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_address_comes_from_the_end_of_the_endpoint_id(string? id, string? expected)
    {
        Assert.Equal(expected, BluetoothBattery.AddressFromEndpointId(id));
    }

    [Fact]
    public void Battery_values_become_percentages()
    {
        Assert.Equal(80, BluetoothBattery.ToPercent((byte)80));
        Assert.Equal(0, BluetoothBattery.ToPercent((byte)0));
        Assert.Equal(100, BluetoothBattery.ToPercent(100));
        Assert.Null(BluetoothBattery.ToPercent((byte)255));
        Assert.Null(BluetoothBattery.ToPercent(-1));
        Assert.Null(BluetoothBattery.ToPercent("80"));
        Assert.Null(BluetoothBattery.ToPercent(null));
    }

    [Fact]
    public void Hiding_and_showing_keeps_a_sorted_list()
    {
        var list = BluetoothBattery.SetHidden(string.Empty, "e5190ccdf16d", hidden: true);
        list = BluetoothBattery.SetHidden(list, "A4C139DF8C50", hidden: true);
        list = BluetoothBattery.SetHidden(list, "A4C139DF8C50", hidden: true);

        Assert.Equal("A4C139DF8C50,E5190CCDF16D", list);
        Assert.Equal("E5190CCDF16D", BluetoothBattery.SetHidden(list, "a4c139df8c50", hidden: false));
    }

    [Fact]
    public void Hidden_devices_are_left_out()
    {
        var visible = BluetoothBattery.Visible([Headphones, Keyboard], "A4C139DF8C50");

        Assert.Equal([Keyboard], visible);
        Assert.Equal(2, BluetoothBattery.Visible([Headphones, Keyboard], string.Empty).Count);
    }

    [Fact]
    public void Long_names_are_cut_for_the_taskbar()
    {
        Assert.Equal("AULA-F75 5.0 KB", BluetoothBattery.ShortName("  AULA-F75 5.0 KB  ", 15));
        Assert.Equal("soundcore R60…", BluetoothBattery.ShortName("soundcore R60i NC"));
        Assert.Equal("soundcore R60… 80%", BluetoothBattery.Label(Headphones, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Each_visible_device_gets_its_own_stats_entry()
    {
        var stats = new SystemStats { BluetoothBatteries = [Headphones, Keyboard] };

        var (line1, _) = StatsFormatter.Format(stats, SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture);

        Assert.Equal("soundcore R60… 80%  •  AULA-F75 5.0… 90%", line1);
    }

    [Fact]
    public void No_devices_means_no_entry()
    {
        var (line1, _) = StatsFormatter.Format(new SystemStats { BluetoothBatteries = [] }, SystemStatsKinds.Cpu | SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture);

        Assert.Equal("CPU –", line1);
    }

    [Fact]
    public void The_stats_panel_shows_only_devices_that_are_not_hidden()
    {
        var settings = new InMemorySettingsService();
        settings.Update(s =>
        {
            s.TaskbarStatsEnabled = true;
            s.StatsShowCpu = false;
            s.StatsShowRam = false;
            s.StatsShowGpu = false;
            s.StatsShowNetwork = false;
            s.StatsShowDisk = false;
            s.StatsShowBluetoothBattery = true;
            s.HiddenBluetoothDevices = "E5190CCDF16D";
        });
        var source = new FakeStatsSource();
        var bluetooth = new FakeBluetoothBatterySource();
        using var panel = new TaskbarStatsViewModel(settings, source, () => { }, null, bluetooth);

        bluetooth.Report(Headphones, Keyboard);
        source.Emit(new SystemStats());

        Assert.True(panel.IsVisible);
        Assert.Equal("soundcore R60… 80%", panel.Line1);
    }

    [Fact]
    public void Settings_bring_old_files_into_range()
    {
        var settings = new AppSettings { BluetoothLowBatteryPercent = 99, HiddenBluetoothDevices = null! };

        settings.Normalize();

        Assert.Equal(AppSettings.MaxMouseLowBatteryPercent, settings.BluetoothLowBatteryPercent);
        Assert.Equal(string.Empty, settings.HiddenBluetoothDevices);
        Assert.True(new AppSettings().BluetoothLowBatteryAlert);
        Assert.False(new AppSettings().StatsShowBluetoothBattery);
    }
}

public class BluetoothBatteryFlyoutTests
{
    private readonly FakeMouseBatterySource _mouse = new();
    private readonly FakeBluetoothBatterySource _bluetooth = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeDelayTimer _timer = new();
    private readonly Localizer _localizer = new();

    public BluetoothBatteryFlyoutTests()
    {
        _localizer.SetLanguage("en");
    }

    private MouseBatteryFlyoutViewModel Create() => new(_mouse, _settings, _timer, _localizer, bluetooth: _bluetooth);

    [Fact]
    public void Warns_with_the_device_name_when_it_runs_low()
    {
        using var flyout = Create();

        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "soundcore R60i NC", 50));
        Assert.False(flyout.IsVisible);

        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "soundcore R60i NC", 15));
        Assert.True(flyout.IsVisible);
        Assert.Equal("soundcore R60i NC battery low: 15%", flyout.Text);
    }

    [Fact]
    public void Each_device_warns_once_on_its_own()
    {
        using var flyout = Create();
        var headphones = new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 15);

        _bluetooth.Report(headphones);
        flyout.Hide();
        _bluetooth.Report(headphones with { Percent = 14 }, new BluetoothBatteryDevice("E5190CCDF16D", "Keyboard", 10));

        Assert.True(flyout.IsVisible);
        Assert.Equal("Keyboard battery low: 10%", flyout.Text);

        flyout.Hide();
        _bluetooth.Report(headphones with { Percent = 13 }, new BluetoothBatteryDevice("E5190CCDF16D", "Keyboard", 9));
        Assert.False(flyout.IsVisible);
    }

    [Fact]
    public void Hidden_devices_and_a_switched_off_warning_stay_quiet()
    {
        _settings.Update(s => s.HiddenBluetoothDevices = "A4C139DF8C50");
        using var flyout = Create();

        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 5));
        Assert.False(flyout.IsVisible);

        _settings.Update(s => { s.HiddenBluetoothDevices = string.Empty; s.BluetoothLowBatteryAlert = false; });
        _bluetooth.Report(new BluetoothBatteryDevice("E5190CCDF16D", "Keyboard", 5));
        Assert.False(flyout.IsVisible);
    }

    [Fact]
    public void The_mouse_warning_still_follows_its_own_switch()
    {
        _settings.Update(s => s.MouseLowBatteryAlert = false);
        using var flyout = Create();

        _mouse.Report(5);

        Assert.False(flyout.IsVisible);
    }

    [Fact]
    public void Settings_list_connected_devices_and_save_hidden_ones()
    {
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService());
        viewModel.AttachBluetooth(_bluetooth);
        Assert.True(viewModel.HasNoBluetoothDevices);

        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 80), new BluetoothBatteryDevice("E5190CCDF16D", "Keyboard", 90));
        Assert.True(viewModel.HasBluetoothDevices);
        Assert.Equal(["Headphones", "Keyboard"], viewModel.BluetoothDevices.Select(d => d.Name));
        Assert.All(viewModel.BluetoothDevices, d => Assert.True(d.IsShown));
        Assert.Equal("80%", viewModel.BluetoothDevices[0].PercentText);

        viewModel.BluetoothDevices[1].IsShown = false;

        Assert.Equal("E5190CCDF16D", _settings.Current.HiddenBluetoothDevices);
    }
}
