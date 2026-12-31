using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public class BatteryUseTests
{
    private readonly BatteryUse _use = new();
    private TimeSpan _now = TimeSpan.FromHours(100);

    /// <summary>A device that really drains steadily, and reports its level rounded up to a step.</summary>
    private sealed class Device(double hoursPerCharge, int step, double level = 100)
    {
        public double Level { get; set; } = level;

        public int Reported => (int)Math.Min(100, Math.Ceiling(Level / step) * step);

        public void Use(TimeSpan time) => Level -= 100 * time.TotalHours / hoursPerCharge;

        public double HoursLeft => Level * hoursPerCharge / 100;
    }

    /// <summary>Uses the device, looked at once a minute.</summary>
    private void Use(Device device, double hours)
    {
        for (var minute = 0; minute < hours * 60; minute++)
        {
            device.Use(TimeSpan.FromMinutes(1));
            Pass(1);
            _use.Observe("a", device.Reported, false, _now);
        }
    }

    private void Pass(double minutes) => _now += TimeSpan.FromMinutes(minutes);

    private void See(int level, bool charging = false) => _use.Observe("a", level, charging, _now);

    [Theory]
    [InlineData(10, 10)]
    [InlineData(10, 1)]
    [InlineData(70, 1)]
    [InlineData(30, 5)]
    public void It_learns_how_long_a_device_lasts(double hoursPerCharge, int step)
    {
        var device = new Device(hoursPerCharge, step);
        See(device.Reported);

        Use(device, hoursPerCharge * 0.55);

        // Within one step of the truth.
        var error = Math.Abs(_use.TimeLeft("a")!.Value.TotalHours - device.HoursLeft);
        Assert.True(error <= hoursPerCharge * (step + 1) / 100, $"{error} h off");
    }

    [Fact]
    public void It_says_nothing_until_it_has_seen_enough()
    {
        var device = new Device(10, 10);
        Assert.Null(_use.TimeLeft("a"));
        See(device.Reported);

        // The first drop only starts the clock; two more are needed after it.
        Use(device, 2.9);
        Assert.Null(_use.TimeLeft("a"));
        Use(device, 0.2);
        Assert.NotNull(_use.TimeLeft("a"));
    }

    [Fact]
    public void Time_away_does_not_count()
    {
        var device = new Device(10, 10);
        See(device.Reported);
        for (var day = 0; day < 5; day++)
        {
            Use(device, 0.9);
            Pass(20 * 60);
            See(device.Reported);
        }

        Assert.InRange(_use.TimeLeft("a")!.Value.TotalHours, device.HoursLeft - 1.1, device.HoursLeft + 1.1);
    }

    [Fact]
    public void What_was_used_elsewhere_does_not_look_like_fast_use()
    {
        var device = new Device(10, 10);
        See(device.Reported);
        Use(device, 4);
        var before = _use.TimeLeft("a")!.Value.TotalHours * 100 / 60;

        // Two hours with the phone.
        device.Use(TimeSpan.FromHours(2));
        Pass(121);
        See(device.Reported);

        Assert.InRange(_use.TimeLeft("a")!.Value.TotalHours, device.HoursLeft - 1.1, device.HoursLeft + 1.1);
        Assert.InRange(before, 8, 12);
    }

    [Fact]
    public void Charging_keeps_what_was_learned_and_gives_the_time_for_the_new_level()
    {
        var device = new Device(10, 10);
        See(device.Reported);
        Use(device, 5.05);

        for (var minute = 0; minute < 60; minute++)
        {
            Pass(1);
            See(device.Reported, charging: true);
        }

        device.Level = 100;
        Pass(1);
        See(100);
        Assert.InRange(_use.TimeLeft("a")!.Value.TotalHours, 9, 11);

        Use(device, 3);
        Assert.InRange(_use.TimeLeft("a")!.Value.TotalHours, 6, 8);
    }

    [Fact]
    public void A_level_that_flickers_is_not_use()
    {
        See(60);
        for (var i = 0; i < 300; i++)
        {
            Pass(1);
            See(i % 2 == 0 ? 59 : 60);
        }

        Assert.Null(_use.TimeLeft("a"));
    }

    [Fact]
    public void Habits_that_change_are_learned_anew()
    {
        var slow = new Device(40, 1);
        See(slow.Reported);
        Use(slow, 36);
        for (var charge = 0; charge < 4; charge++)
        {
            var fast = new Device(10, 1);
            Pass(1);
            See(100);
            Use(fast, 9);
        }

        // 10% left: 1 h at the new pace, 4 h at the old one.
        Assert.InRange(_use.TimeLeft("a")!.Value.TotalHours, 0.8, 1.4);
    }

    [Fact]
    public void Devices_are_told_apart()
    {
        var device = new Device(10, 10);
        See(device.Reported);
        Use(device, 5);

        Assert.NotNull(_use.TimeLeft("A"));
        Assert.Null(_use.TimeLeft("b"));
    }

    [Fact]
    public void What_was_learned_survives_a_restart()
    {
        var device = new Device(10, 10);
        See(device.Reported);
        Assert.True(_use.HasChanges);
        Use(device, 5);

        var text = _use.Save();
        Assert.False(_use.HasChanges);
        var next = new BatteryUse();

        Assert.True(next.Load(text));
        Assert.Equal(_use.TimeLeft("a"), next.TimeLeft("a"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"a\": 5}")]
    public void A_damaged_file_starts_afresh(string text)
    {
        Assert.False(_use.Load(text));
        Assert.Null(_use.TimeLeft("a"));
        See(50);
    }

    [Fact]
    public void Nonsense_in_the_file_is_left_out()
    {
        Assert.True(_use.Load("{\"a\": null, \"b\": {\"Level\": 900, \"Drops\": 9, \"Dropped\": 90, \"Seconds\": 9000}, \"c\": {\"Level\": 50, \"Drops\": 5, \"Dropped\": 50, \"Seconds\": 18000}}"));
        Assert.Null(_use.TimeLeft("a"));
        Assert.Null(_use.TimeLeft("b"));
        Assert.Equal(5, _use.TimeLeft("c")!.Value.TotalHours, 6);
        Assert.True(_use.Load(null));
    }

    [Theory]
    [InlineData(5.2 * 24, "BatteryTime_Days", 5)]
    [InlineData(48, "BatteryTime_Days", 2)]
    [InlineData(47, "BatteryTime_Hours", 47)]
    [InlineData(12.4, "BatteryTime_Hours", 12)]
    [InlineData(2.6, "BatteryTime_Hours", 2.5)]
    [InlineData(1.1, "BatteryTime_Hours", 1)]
    [InlineData(0.7, "BatteryTime_Minutes", 40)]
    [InlineData(0.02, "BatteryTime_Minutes", 10)]
    public void Times_are_rounded_like_the_estimates_they_are(double hours, string key, double number)
    {
        var localizer = Localizer.Instance;
        Assert.Equal(
            string.Format(localizer.Culture, localizer.Get(key), number.ToString("0.#", localizer.Culture)),
            BatteryTimeText.Format(TimeSpan.FromHours(hours), localizer));
    }
}

public class BatteryTimesShownTests
{
    private sealed class Times : IBatteryTimes
    {
        public TimeSpan? MouseTimeLeft { get; set; }

        public Dictionary<string, TimeSpan> Bluetooth { get; } = [];

        public TimeSpan? TimeLeft(string bluetoothId) => Bluetooth.TryGetValue(bluetoothId, out var left) ? left : null;
    }

    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMouseBatterySource _mouse = new();
    private readonly FakeBluetoothBatterySource _bluetooth = new();
    private readonly Times _times = new();

    private StatsFlyoutViewModel CreatePanel(Action<AppSettings>? setup = null)
    {
        _settings.Update(s =>
        {
            s.TaskbarStatsEnabled = s.StatsShowMouseBattery = s.StatsShowBluetoothBattery = true;
            setup?.Invoke(s);
        });
        return new StatsFlyoutViewModel(
            _settings, new FakeStatsSource(), new FakeDelayTimer(), () => { }, Localizer.Instance, () => TimeSpan.Zero, _mouse, _bluetooth, _times);
    }

    [Fact]
    public void The_panel_lists_the_batteries_with_the_time_left()
    {
        _mouse.Report(60);
        _bluetooth.Report(new BluetoothBatteryDevice("AA", "Buds", 80, BluetoothDeviceKind.Headphones), new BluetoothBatteryDevice("BB", "Pad", 40));
        _times.Bluetooth["AA"] = TimeSpan.FromHours(4);
        using var panel = CreatePanel();

        panel.ToggleAtPointer();

        Assert.True(panel.HasBatteries);
        Assert.Equal([Localizer.Instance.Get("StatsFlyout_Mouse"), "Buds", "Pad"], panel.Batteries.Select(row => row.Name));
        Assert.Equal([string.Empty, BatteryTimeText.Left(TimeSpan.FromHours(4), Localizer.Instance), string.Empty], panel.Batteries.Select(row => row.Detail));
    }

    [Fact]
    public void Hidden_and_switched_off_batteries_stay_off_the_panel()
    {
        _mouse.Report(60);
        _bluetooth.Report(new BluetoothBatteryDevice("AA", "Buds", 80), new BluetoothBatteryDevice("BB", "Pad", 40));
        using var panel = CreatePanel(s =>
        {
            s.StatsShowMouseBattery = false;
            s.HiddenBluetoothDevices = "AA";
        });

        panel.ToggleAtPointer();

        Assert.Equal(["Pad"], panel.Batteries.Select(row => row.Name));
    }

    [Fact]
    public void With_only_batteries_on_the_taskbar_the_panel_opens_with_just_those()
    {
        _mouse.Report(60);
        using var panel = CreatePanel(s => s.StatsShowCpu = s.StatsShowRam = s.StatsShowGpu = s.StatsShowNetwork = s.StatsShowDisk = false);

        panel.ToggleAtPointer();

        Assert.True(panel.IsVisible);
        Assert.Empty(panel.Rows);
        Assert.False(panel.ShowsApps);
        Assert.Equal(string.Empty, panel.Caption);
        Assert.Single(panel.Batteries);
    }

    [Fact]
    public void The_low_battery_warning_says_how_long_is_left()
    {
        _times.MouseTimeLeft = TimeSpan.FromHours(2);
        using var warning = new MouseBatteryFlyoutViewModel(_mouse, _settings, new FakeDelayTimer(), Localizer.Instance, times: _times);

        _mouse.Report(15);

        Assert.True(warning.IsVisible);
        Assert.EndsWith("\n" + BatteryTimeText.Left(TimeSpan.FromHours(2), Localizer.Instance), warning.Text, StringComparison.Ordinal);
    }
}
