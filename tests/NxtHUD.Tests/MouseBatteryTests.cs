using System.Globalization;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

/// <summary>An <see cref="IMouseBatterySource"/> whose level the test sets by hand.</summary>
internal sealed class FakeMouseBatterySource : IMouseBatterySource
{
    public int? Percent { get; private set; }

    public bool IsCharging { get; private set; }

    public bool Active { get; private set; }

    public event EventHandler? Changed;

    public void SetActive(bool active) => Active = active;

    public void Report(int? percent, bool charging = false)
    {
        Percent = percent;
        IsCharging = charging;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public class YichipMouseBatteryTests
{
    [Fact]
    public void The_status_request_is_the_F7_command_padded_to_a_report()
    {
        var request = YichipMouseBattery.BuildStatusRequest();

        Assert.Equal(64, request.Length);
        Assert.Equal(0xF7, request[0]);
        Assert.All(request.Skip(1), b => Assert.Equal(0, b));
    }

    [Fact]
    public void The_battery_is_byte_2_of_the_reply()
    {
        // As captured from an AJAZZ AJ159 Pro at 76%.
        byte[] reply = [0x00, 0x00, 0x4C, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00, 0x01, 0x20, 0x03];

        Assert.Equal(76, YichipMouseBattery.ParseStatusReply(reply));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(255)]
    public void Empty_or_impossible_levels_mean_no_reading(byte level)
    {
        byte[] reply = [0x00, 0x00, level, 0x00];

        Assert.Null(YichipMouseBattery.ParseStatusReply(reply));
    }

    [Fact]
    public void A_short_reply_means_no_reading()
    {
        Assert.Null(YichipMouseBattery.ParseStatusReply(new byte[2]));
    }
}

public class LowBatteryAlertTests
{
    [Fact]
    public void Warns_once_when_the_level_drops_below_the_threshold()
    {
        var alert = new LowBatteryAlert();

        Assert.False(alert.Update(40, 20));
        Assert.False(alert.Update(20, 20));
        Assert.True(alert.Update(19, 20));
        Assert.False(alert.Update(15, 20));
        Assert.False(alert.Update(null, 20));
        Assert.False(alert.Update(10, 20));
    }

    [Fact]
    public void Warns_again_only_after_charging_well_above_the_threshold()
    {
        var alert = new LowBatteryAlert();
        Assert.True(alert.Update(18, 20));

        // Readings wobble around the threshold: no second warning.
        Assert.False(alert.Update(21, 20));
        Assert.False(alert.Update(19, 20));

        Assert.False(alert.Update(20 + LowBatteryAlert.Rearm, 20));
        Assert.True(alert.Update(19, 20));
    }

    [Fact]
    public void A_first_reading_that_is_already_low_warns()
    {
        Assert.True(new LowBatteryAlert().Update(8, 20));
    }
}

public class SleepingMouseLevelTests
{
    private static readonly TimeSpan Start = TimeSpan.FromHours(5);

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0x01, true)]
    public void The_yichip_reply_says_when_the_mouse_is_away(byte flag, bool away)
    {
        // As answered for an AJAZZ AJ159 Pro at 91%, moving and then asleep or off.
        byte[] reply = [0x00, 0x00, 0x5B, 0x01, flag, 0x01, 0x02, 0x00];

        Assert.Equal(91, YichipMouseBattery.ParseStatusReply(reply));
        Assert.Equal(away, YichipMouseBattery.IsMouseAway(reply));
    }

    [Fact]
    public void A_receiver_repeating_its_last_level_keeps_it_for_a_while()
    {
        var level = new SleepingMouseLevel();
        level.Update(true, 91, Start);

        // Asleep, the receiver keeps saying 91% (or a stale 93%): the wait runs from the last awake reading.
        Assert.Equal(91, level.Update(true, 93, Start + TimeSpan.FromMinutes(5), away: true));
        Assert.Null(level.Update(true, 93, Start + SleepingMouseLevel.Duration, away: true));
        Assert.Null(level.Update(true, 93, Start + SleepingMouseLevel.Duration + TimeSpan.FromMinutes(1), away: true));

        // Moved again: back at once.
        Assert.Equal(90, level.Update(true, 90, Start + TimeSpan.FromMinutes(12)));
    }

    [Fact]
    public void A_mouse_already_asleep_at_start_shows_its_last_level()
    {
        var level = new SleepingMouseLevel();

        Assert.Equal(91, level.Update(true, 91, Start, away: true));
        Assert.Equal(91, level.Update(true, 91, Start + TimeSpan.FromMinutes(9), away: true));
        Assert.Null(level.Update(true, 91, Start + SleepingMouseLevel.Duration, away: true));
    }

    [Fact]
    public void A_silent_mouse_keeps_its_level_for_a_while()
    {
        var level = new SleepingMouseLevel();
        Assert.Equal(98, level.Update(true, 98, Start));

        Assert.Equal(98, level.Update(true, null, Start + TimeSpan.FromMinutes(1)));
        Assert.Equal(98, level.Update(true, null, Start + SleepingMouseLevel.Duration - TimeSpan.FromSeconds(1)));
        Assert.Null(level.Update(true, null, Start + SleepingMouseLevel.Duration));
    }

    [Fact]
    public void Waking_up_starts_the_wait_again()
    {
        var level = new SleepingMouseLevel();
        level.Update(true, 98, Start);
        Assert.Equal(97, level.Update(true, 97, Start + TimeSpan.FromMinutes(9)));

        Assert.Equal(97, level.Update(true, null, Start + TimeSpan.FromMinutes(18)));
    }

    [Fact]
    public void Unplugging_the_dongle_drops_the_level_for_good()
    {
        var level = new SleepingMouseLevel();
        level.Update(true, 98, Start);

        Assert.Null(level.Update(false, null, Start + TimeSpan.FromSeconds(20)));
        Assert.Null(level.Update(true, null, Start + TimeSpan.FromSeconds(40)));
    }

    [Fact]
    public void A_mouse_that_never_answered_has_no_level()
    {
        Assert.Null(new SleepingMouseLevel().Update(true, null, TimeSpan.FromSeconds(30)));
    }
}

public class MouseBatteryFlyoutViewModelTests
{
    private readonly FakeMouseBatterySource _source = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeDelayTimer _timer = new();
    private readonly Localizer _localizer = new();

    public MouseBatteryFlyoutViewModelTests()
    {
        _localizer.SetLanguage("en");
    }

    private MouseBatteryFlyoutViewModel Create() => new(_source, _settings, _timer, _localizer);

    [Fact]
    public void Shows_the_level_when_the_battery_runs_low()
    {
        using var flyout = Create();

        _source.Report(50);
        Assert.False(flyout.IsVisible);

        _source.Report(15);
        Assert.True(flyout.IsVisible);
        Assert.Equal("Mouse battery low: 15%", flyout.Text);
    }

    [Fact]
    public void A_charging_mouse_warns_only_once_it_is_unplugged()
    {
        using var flyout = Create();

        _source.Report(10, charging: true);
        Assert.False(flyout.IsVisible);

        _source.Report(12);
        Assert.True(flyout.IsVisible);
    }

    [Fact]
    public void Follows_the_chosen_threshold()
    {
        _settings.Update(s => s.MouseLowBatteryPercent = 40);
        using var flyout = Create();

        _source.Report(35);

        Assert.True(flyout.IsVisible);
    }

    [Fact]
    public void Stays_hidden_when_switched_off()
    {
        _settings.Update(s => s.MouseLowBatteryAlert = false);
        using var flyout = Create();

        _source.Report(5);

        Assert.False(flyout.IsVisible);
    }
}

public class MouseBatteryStatsTests
{
    [Fact]
    public void The_mouse_battery_joins_the_first_line()
    {
        var stats = new SystemStats { CpuPercent = 13, MouseBatteryPercent = 76 };

        var (line1, _) = StatsFormatter.Format(stats, SystemStatsKinds.Cpu | SystemStatsKinds.MouseBattery, CultureInfo.InvariantCulture);

        Assert.Equal("CPU 13%  •  \uE962 76%", line1);
    }

    [Fact]
    public void A_charging_mouse_gets_a_bolt()
    {
        var stats = new SystemStats { CpuPercent = 13, MouseBatteryPercent = 76, MouseBatteryCharging = true };

        var (line1, _) = StatsFormatter.Format(stats, SystemStatsKinds.Cpu | SystemStatsKinds.MouseBattery, CultureInfo.InvariantCulture);

        Assert.Equal("CPU 13%  •  \uE962 " + StatsFormatter.ChargingGlyph + " 76%", line1);
    }

    [Fact]
    public void A_mouse_that_does_not_answer_is_left_out()
    {
        var stats = new SystemStats { CpuPercent = 13 };

        var (line1, _) = StatsFormatter.Format(stats, SystemStatsKinds.Cpu | SystemStatsKinds.MouseBattery, CultureInfo.InvariantCulture);

        Assert.Equal("CPU 13%", line1);
    }

    [Fact]
    public void The_setting_asks_for_the_mouse_battery()
    {
        var settings = new AppSettings { StatsShowMouseBattery = true };

        Assert.True(StatsFormatter.KindsFor(settings).HasFlag(SystemStatsKinds.MouseBattery));
        Assert.False(StatsFormatter.KindsFor(new AppSettings()).HasFlag(SystemStatsKinds.MouseBattery));
    }

    [Fact]
    public void The_panel_shows_the_latest_mouse_level()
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
            s.StatsShowMouseBattery = true;
        });
        var source = new FakeStatsSource();
        var mouse = new FakeMouseBatterySource();
        using var panel = new TaskbarStatsViewModel(settings, source, () => { }, mouse);

        mouse.Report(76);
        source.Emit(new SystemStats());

        Assert.True(panel.IsVisible);
        Assert.Contains("\uE962 76%", panel.Line1);

        mouse.Report(76, charging: true);
        source.Emit(new SystemStats());

        Assert.Contains("\uE962 " + StatsFormatter.ChargingGlyph + " 76%", panel.Line1);
    }

    [Fact]
    public void The_threshold_is_kept_in_range()
    {
        var low = new AppSettings { MouseLowBatteryPercent = 1 };
        var high = new AppSettings { MouseLowBatteryPercent = 99 };

        low.Normalize();
        high.Normalize();

        Assert.Equal(AppSettings.MinMouseLowBatteryPercent, low.MouseLowBatteryPercent);
        Assert.Equal(AppSettings.MaxMouseLowBatteryPercent, high.MouseLowBatteryPercent);
    }
}
