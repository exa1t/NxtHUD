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
    private const string HeadphonesIcon = "";
    private const string KeyboardIcon = "";

    private static readonly BluetoothBatteryDevice Headphones = new("A4C139DF8C50", "soundcore R60i NC", 80, BluetoothDeviceKind.Headphones);
    private static readonly BluetoothBatteryDevice Keyboard = new("E5190CCDF16D", "AULA-F75 5.0 KB", 90, BluetoothDeviceKind.Keyboard);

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
    }

    [Fact]
    public void Each_visible_device_gets_its_own_stats_entry()
    {
        var stats = new SystemStats { BluetoothBatteries = [Headphones, Keyboard] };

        var (line1, _) = StatsFormatter.Format(stats, SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture).Text;

        Assert.Equal(HeadphonesIcon + " 80%  •  " + KeyboardIcon + " 90%", line1);
    }

    [Fact]
    public void No_devices_means_no_entry()
    {
        var (line1, _) = StatsFormatter.Format(new SystemStats { BluetoothBatteries = [] }, SystemStatsKinds.Cpu | SystemStatsKinds.BluetoothBattery, CultureInfo.InvariantCulture).Text;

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
        Assert.Equal(HeadphonesIcon + " 80%", panel.Line1);
        Assert.Equal("soundcore R60i NC  80%", panel.BatteryDetails);
    }

    [Theory]
    [InlineData("Input.Mouse", BluetoothDeviceKind.Mouse)]
    [InlineData("Input.Keyboard", BluetoothDeviceKind.Keyboard)]
    [InlineData("Input.Gaming.Gamepad", BluetoothDeviceKind.Gamepad)]
    [InlineData("Communication.Headset.Bluetooth", BluetoothDeviceKind.Headphones)]
    [InlineData("Audio.Headphone", BluetoothDeviceKind.Headphones)]
    [InlineData("Audio.Speakers", BluetoothDeviceKind.Speaker)]
    [InlineData("Communication.Phone", BluetoothDeviceKind.Phone)]
    [InlineData("Unknown", BluetoothDeviceKind.Other)]
    public void The_kind_comes_from_the_category_Windows_gives(string category, BluetoothDeviceKind expected)
    {
        Assert.Equal(expected, BluetoothBattery.KindFromCategory([category]));
        Assert.Equal(BluetoothDeviceKind.Other, BluetoothBattery.KindFromCategory(null));
    }

    [Fact]
    public void Two_devices_of_a_kind_are_numbered()
    {
        var buds = new BluetoothBatteryDevice("140A2931B982", "Xiaomi Buds 3", 60, BluetoothDeviceKind.Headphones);

        var labels = BluetoothBattery.Labels([Headphones, Keyboard, buds], CultureInfo.InvariantCulture);

        Assert.Equal([HeadphonesIcon + "1 80%", KeyboardIcon + " 90%", HeadphonesIcon + "2 60%"], labels);
    }

    [Fact]
    public void Batteries_can_go_on_the_second_line()
    {
        var stats = new SystemStats { CpuPercent = 10, MouseBatteryPercent = 70, BluetoothBatteries = [Headphones] };
        var kinds = SystemStatsKinds.Cpu | SystemStatsKinds.Network | SystemStatsKinds.MouseBattery | SystemStatsKinds.BluetoothBattery;

        var (line1, line2) = StatsFormatter.Format(stats, kinds, CultureInfo.InvariantCulture, StatsPlace.SecondLine).Text;

        Assert.Equal("CPU 10%", line1);
        Assert.Equal("▲ –  ▼ –  •  \uE962 70%  •  " + HeadphonesIcon + " 80%", line2);
    }

    [Fact]
    public void Each_battery_can_have_its_own_line()
    {
        var stats = new SystemStats { CpuPercent = 10, MouseBatteryPercent = 70, BluetoothBatteries = [Headphones, Keyboard] };
        var kinds = SystemStatsKinds.Cpu | SystemStatsKinds.Network | SystemStatsKinds.MouseBattery | SystemStatsKinds.BluetoothBattery;
        var lines = StatsPlacement.Set(StatsPlacement.Set(string.Empty, Headphones.Id, StatsPlace.SecondLine), StatsPlacement.MouseKey, StatsPlace.FirstLine);

        var (line1, line2) = StatsFormatter.Format(stats, kinds, CultureInfo.InvariantCulture, StatsPlace.SecondLine, lines).Text;

        // The mouse is picked for line 1, the headphones for line 2, the keyboard follows the default (line 2).
        Assert.Equal("CPU 10%  •  \uE962 70%", line1);
        Assert.Equal("▲ –  ▼ –  •  " + HeadphonesIcon + " 80%  •  " + KeyboardIcon + " 90%", line2);
    }

    [Fact]
    public void Battery_lines_are_stored_sorted_and_bad_entries_are_ignored()
    {
        var list = StatsPlacement.Set("e5190ccdf16d=2", "mouse", StatsPlace.FirstLine);
        list = StatsPlacement.Set(list, "A4C139DF8C50", StatsPlace.SecondLine);

        Assert.Equal("A4C139DF8C50=2,E5190CCDF16D=2,MOUSE=1", list);

        var parsed = StatsPlacement.Parse("MOUSE=3,=1,junk,A4C139DF8C50=1");
        Assert.Equal(StatsPlace.FirstLine, parsed["a4c139df8c50"]);
        Assert.False(parsed.ContainsKey("MOUSE"));
        Assert.Equal(StatsPlace.SecondLine, StatsPlacement.PlaceOf(parsed, "MOUSE", StatsPlace.SecondLine));
    }

    [Fact]
    public void The_battery_line_setting_is_kept_valid()
    {
        var settings = new AppSettings { StatsBatteryLine = (StatsPlace)42 };

        settings.Normalize();

        Assert.Equal(StatsPlace.FirstLine, settings.StatsBatteryLine);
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

    [Fact]
    public void Settings_list_every_figure_and_the_connected_devices()
    {
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService());
        viewModel.AttachBluetooth(_bluetooth);
        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 80));

        Assert.Equal(
            ["CPU", "RAM", "GPU", "VRAM", "GPUTEMP", "NETWORK", "DISK", "MOUSE", "BLUETOOTH"],
            viewModel.StatsItems.Select(i => i.Key));
        Assert.Equal(
            [
                StatsPlace.FirstLine, StatsPlace.FirstLine, StatsPlace.FirstLine, StatsPlace.Off, StatsPlace.Off,
                StatsPlace.SecondLine, StatsPlace.SecondLine, StatsPlace.Off, StatsPlace.Off,
            ],
            viewModel.StatsItems.Select(i => i.Place));

        // Devices only appear while Bluetooth batteries are on.
        Row(viewModel, "BLUETOOTH").IsOnSecondLine = true;
        Assert.True(_settings.Current.StatsShowBluetoothBattery);
        var device = viewModel.StatsItems[^1];
        Assert.Equal(("A4C139DF8C50", "Headphones", true, StatsPlace.SecondLine), (device.Key, device.Name, device.IsDevice, device.Place));

        Row(viewModel, "BLUETOOTH").IsOff = true;
        Assert.Equal(9, viewModel.StatsItems.Count);
        Assert.False(_settings.Current.StatsShowBluetoothBattery);
    }

    [Fact]
    public void Settings_place_a_figure_and_remember_its_line_while_it_is_off()
    {
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService());
        var cpu = Row(viewModel, "CPU");

        cpu.IsOnSecondLine = true;
        Assert.Equal("CPU=2", _settings.Current.StatsBatteryLines);
        Assert.True(cpu is { IsOnSecondLine: true, IsOnFirstLine: false, IsOff: false });

        // A radio button that is switched off by its neighbour must not save anything.
        cpu.IsOnSecondLine = false;
        Assert.Equal("CPU=2", _settings.Current.StatsBatteryLines);

        cpu.IsOff = true;
        Assert.False(_settings.Current.StatsShowCpu);
        Assert.Equal(StatsPlace.Off, cpu.Place);

        _settings.Update(s => s.StatsShowCpu = true);
        Assert.Equal(StatsPlace.SecondLine, cpu.Place);
        Assert.Same(cpu, Row(viewModel, "CPU"));
    }

    [Fact]
    public void Settings_place_single_devices_until_all_of_them_are_moved()
    {
        _settings.Update(s => { s.StatsShowBluetoothBattery = true; s.StatsShowMouseBattery = true; });
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService());
        viewModel.AttachBluetooth(_bluetooth);
        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 80), new BluetoothBatteryDevice("E5190CCDF16D", "Keyboard", 90));

        Row(viewModel, "A4C139DF8C50").IsOnSecondLine = true;
        Row(viewModel, "E5190CCDF16D").IsOff = true;
        Assert.Equal("A4C139DF8C50=2,E5190CCDF16D=0", _settings.Current.StatsBatteryLines);

        // Off the panel is not the same as hidden: the low battery warning stays.
        Assert.Equal(string.Empty, _settings.Current.HiddenBluetoothDevices);
        Assert.True(viewModel.BluetoothDevices[1].IsShown);

        // Moving all devices leaves the mouse, which shared the default until 1.8, where it is.
        Row(viewModel, "BLUETOOTH").IsOnSecondLine = true;
        Assert.Equal("MOUSE=1", _settings.Current.StatsBatteryLines);
        Assert.Equal(StatsPlace.SecondLine, Row(viewModel, "E5190CCDF16D").Place);
        Assert.Equal(StatsPlace.FirstLine, Row(viewModel, "MOUSE").Place);
    }

    [Fact]
    public void Settings_show_a_hidden_device_as_off_and_bring_it_back()
    {
        _settings.Update(s => s.StatsShowBluetoothBattery = true);
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService());
        viewModel.AttachBluetooth(_bluetooth);
        _bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 80));

        viewModel.BluetoothDevices[0].IsShown = false;
        Assert.Equal(StatsPlace.Off, Row(viewModel, "A4C139DF8C50").Place);

        Row(viewModel, "A4C139DF8C50").IsOnFirstLine = true;
        Assert.Equal(string.Empty, _settings.Current.HiddenBluetoothDevices);
        Assert.True(viewModel.BluetoothDevices[0].IsShown);
    }

    private static StatsItemOption Row(SettingsViewModel viewModel, string key) => viewModel.StatsItems.Single(i => i.Key == key);
}

public class ReceiverMouseBatteryTests
{
    private sealed class FakeMouse : IMouseBatterySource
    {
        public int? Percent { get; set; }

        public bool IsCharging { get; private set; }

        public event EventHandler? Changed;

        public void SetActive(bool active)
        {
        }

        public void Report(int? percent, bool charging = false)
        {
            Percent = percent;
            IsCharging = charging;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    [Fact]
    public void Plugging_in_the_charger_is_a_change_of_its_own()
    {
        var receiver = new FakeMouse { Percent = 65 };
        var bluetooth = new FakeBluetoothBatterySource();
        using var source = new ReceiverMouseBatterySource(receiver, bluetooth);
        var changes = 0;
        source.Changed += (_, _) => changes++;

        receiver.Report(65, charging: true);
        Assert.True(source.IsCharging);
        Assert.Equal(1, changes);

        bluetooth.Report(new BluetoothBatteryDevice("F4EE254D1C97", "AJ159 PRO", 65, BluetoothDeviceKind.Mouse));
        Assert.Null(source.Percent);
        Assert.False(source.IsCharging);
    }

    [Fact]
    public void The_receiver_level_hides_while_a_bluetooth_mouse_is_connected()
    {
        var receiver = new FakeMouse { Percent = 65 };
        var bluetooth = new FakeBluetoothBatterySource();
        using var source = new ReceiverMouseBatterySource(receiver, bluetooth);
        var changes = 0;
        source.Changed += (_, _) => changes++;

        Assert.Equal(65, source.Percent);

        bluetooth.Report(new BluetoothBatteryDevice("A4C139DF8C50", "Headphones", 80, BluetoothDeviceKind.Headphones));
        Assert.Equal(65, source.Percent);

        bluetooth.Report(new BluetoothBatteryDevice("F4EE254D1C97", "AJ159 PRO", 65, BluetoothDeviceKind.Mouse));
        Assert.Null(source.Percent);

        bluetooth.Report();
        Assert.Equal(65, source.Percent);
        Assert.Equal(2, changes);
    }
}
