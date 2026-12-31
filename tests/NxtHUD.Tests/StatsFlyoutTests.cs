using System.Globalization;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public class StatsHistoryTests
{
    private static SystemStats Cpu(double? percent) => new() { CpuPercent = percent };

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void The_newest_reading_is_at_the_right_edge()
    {
        var history = new StatsHistory();
        history.Add(S(1000), Cpu(20));
        history.Add(S(1009), Cpu(50));

        var points = history.Points(s => s.CpuPercent, 100);

        Assert.Equal(2, points.Count);
        Assert.Equal(0.95, points[0].X, 6);
        Assert.Equal(0.2, points[0].Y!.Value, 6);
        Assert.Equal(new StatsPoint(1, 0.5), points[1]);
    }

    [Fact]
    public void Old_readings_go_except_the_one_that_reaches_the_left_edge()
    {
        var history = new StatsHistory();
        for (var second = 0; second <= 1000; second++)
        {
            history.Add(S(second), Cpu(second % 100));
        }

        Assert.Equal(181, history.Count);
        Assert.Equal(0, history.Points(s => s.CpuPercent, 100)[0].X, 6);
    }

    [Fact]
    public void A_peak_that_is_too_old_no_longer_counts()
    {
        var history = new StatsHistory();
        history.Add(S(0), Cpu(90));
        Assert.Equal(90, history.Max(s => s.CpuPercent));

        for (var second = 1; second <= 182; second++)
        {
            history.Add(S(second), Cpu(10));
        }

        Assert.Equal(10, history.Max(s => s.CpuPercent));
    }

    [Fact]
    public void The_line_breaks_where_the_pc_was_asleep()
    {
        var history = new StatsHistory();
        history.Add(S(0), Cpu(10));
        history.Add(S(5), Cpu(10));
        history.Add(S(60), Cpu(10));

        Assert.Equal([true, true, false, true], history.Points(s => s.CpuPercent, 100).Select(p => p.Y is not null));
    }

    [Fact]
    public void A_figure_that_could_not_be_read_has_no_height()
    {
        var history = new StatsHistory();
        history.Add(S(0), Cpu(null));
        history.Add(S(1), Cpu(140));

        var points = history.Points(s => s.CpuPercent, 100);

        Assert.Null(points[0].Y);
        Assert.Equal(1, points[1].Y);
    }

    [Fact]
    public void A_place_on_the_graph_gives_the_nearest_reading()
    {
        var history = new StatsHistory();
        Assert.Null(history.At(1));

        history.Add(S(0), Cpu(1));
        history.Add(S(90), Cpu(2));
        history.Add(S(91), Cpu(3));

        Assert.Equal((S(0), Cpu(3)), history.At(1));
        Assert.Equal((S(1), Cpu(2)), history.At(1 - (1.2 / 180)));
        Assert.Null(history.At(0.75));
    }

    [Theory]
    [InlineData(1, 1024)]
    [InlineData(1500, 2 * 1024)]
    [InlineData(100 * 1024, 100 * 1024)]
    [InlineData(101 * 1024, 200 * 1024)]
    [InlineData(1010 * 1024, 1024 * 1024)]
    [InlineData(2.1 * 1024 * 1024, 5 * 1024 * 1024)]
    [InlineData(700.0 * 1024 * 1024, 1000.0 * 1024 * 1024)]
    [InlineData(3.0 * 1024 * 1024 * 1024, 5.0 * 1024 * 1024 * 1024)]
    public void The_top_of_a_rate_graph_is_a_round_number(double highest, double expected)
    {
        Assert.Equal(expected, StatsFormatter.RateScale(highest));
    }
}

public class StatsFlyoutViewModelTests
{
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeStatsSource _source = new();
    private readonly FakeDelayTimer _timer = new();
    private TimeSpan _now = TimeSpan.FromHours(1);
    private int _taskManager;

    private StatsFlyoutViewModel Create(Action<AppSettings>? setup = null)
    {
        _settings.Update(s =>
        {
            s.TaskbarStatsEnabled = true;
            setup?.Invoke(s);
        });
        return new StatsFlyoutViewModel(_settings, _source, _timer, () => _taskManager++, Localizer.Instance, () => _now);
    }

    private void Emit(SystemStats stats)
    {
        _now += TimeSpan.FromSeconds(1);
        _source.Emit(stats);
    }

    [Fact]
    public void A_click_opens_a_graph_for_each_figure_and_another_closes_it()
    {
        using var flyout = Create(s => s.StatsShowGpu = false);

        flyout.ToggleAtPointer();

        Assert.True(flyout.IsVisible);
        Assert.True(flyout.IsAtPointer);
        Assert.Equal(
            [SystemStatsKinds.Cpu, SystemStatsKinds.Ram, SystemStatsKinds.Network, SystemStatsKinds.Disk],
            flyout.Rows.Select(row => row.Kind));

        flyout.ToggleAtPointer();

        Assert.False(flyout.IsVisible);
        Assert.Equal(0, _taskManager);
    }

    [Fact]
    public void A_shortcut_opens_it_on_the_usual_display_and_closes_it()
    {
        using var flyout = Create();

        flyout.Toggle();
        Assert.True(flyout.IsVisible);
        Assert.False(flyout.IsAtPointer);

        flyout.Toggle();
        Assert.False(flyout.IsVisible);
    }

    [Fact]
    public void It_stays_open_until_it_is_closed()
    {
        using var flyout = Create();
        flyout.ToggleAtPointer();

        flyout.OnPointerEntered();
        flyout.OnPointerExited();

        Assert.False(_timer.IsRunning);
        Assert.True(flyout.IsVisible);
    }

    [Fact]
    public void What_was_read_while_it_was_closed_is_there_at_once()
    {
        using var flyout = Create();
        Emit(new SystemStats { CpuPercent = 10 });
        Emit(new SystemStats { CpuPercent = 40 });

        flyout.ToggleAtPointer();

        Assert.Equal(2, flyout.Rows[0].Points.Count);
        Assert.Equal(StatsFormatter.Percent(40, CultureInfo.CurrentCulture), flyout.Rows[0].Value);
    }

    [Fact]
    public void Graphs_and_values_follow_while_it_is_open()
    {
        using var flyout = Create();
        flyout.ToggleAtPointer();
        Assert.Equal("–", flyout.Rows[0].Value);

        Emit(new SystemStats { CpuPercent = 25 });

        Assert.Equal(StatsFormatter.Percent(25, CultureInfo.CurrentCulture), flyout.Rows[0].Value);
        Assert.Equal(new StatsPoint(1, 0.25), Assert.Single(flyout.Rows[0].Points));
    }

    [Fact]
    public void Both_transfer_directions_share_one_scale()
    {
        using var flyout = Create();
        Emit(new SystemStats { NetworkDownBytesPerSecond = 4 * 1024 * 1024, NetworkUpBytesPerSecond = 1024 * 1024 });
        flyout.ToggleAtPointer();

        var network = flyout.Rows.Single(row => row.Kind == SystemStatsKinds.Network);

        Assert.True(network.HasSecond);
        Assert.Equal(StatsFormatter.Rate(5 * 1024 * 1024, CultureInfo.CurrentCulture), network.Scale);
        Assert.Equal(0.8, network.Points[0].Y!.Value, 6);
        Assert.Equal(0.2, network.SecondPoints[0].Y!.Value, 6);
        Assert.Equal(StatsFormatter.Rate(4 * 1024 * 1024, CultureInfo.CurrentCulture), network.Value);
        Assert.Equal(StatsFormatter.Rate(1024 * 1024, CultureInfo.CurrentCulture), network.SecondValue);
    }

    [Fact]
    public void Memory_and_gpu_say_more_than_a_percentage()
    {
        const double Gb = 1024.0 * 1024 * 1024;
        var culture = CultureInfo.CurrentCulture;
        using var flyout = Create();
        Emit(new SystemStats { RamPercent = 50, RamUsedBytes = 8 * Gb, RamTotalBytes = 16 * Gb, VramBytes = 2 * Gb, GpuTemperatureC = 55 });
        flyout.ToggleAtPointer();

        Assert.Equal($"{StatsFormatter.Size(8 * Gb, culture)} / {StatsFormatter.Size(16 * Gb, culture)}", flyout.Rows[1].Detail);
        Assert.Equal($"{StatsFormatter.Size(2 * Gb, culture)}  •  55°C", flyout.Rows[2].Detail);
    }

    [Fact]
    public void Pointing_at_a_graph_shows_the_values_from_then()
    {
        var culture = CultureInfo.CurrentCulture;
        using var flyout = Create();
        for (var i = 0; i <= 90; i++)
        {
            Emit(new SystemStats { CpuPercent = i });
        }

        flyout.ToggleAtPointer();
        var newest = flyout.Caption;

        flyout.PointAt(0.5);

        Assert.Equal(0.5, flyout.PointedAt);
        Assert.Contains("1:30", flyout.Caption, StringComparison.Ordinal);
        Assert.Equal(StatsFormatter.Percent(0, culture), flyout.Rows[0].Value);

        flyout.PointAt(0.1);
        Assert.Contains("2:42", flyout.Caption, StringComparison.Ordinal);
        Assert.Equal("–", flyout.Rows[0].Value);

        flyout.PointAt(null);
        Assert.Equal(newest, flyout.Caption);
        Assert.Equal(StatsFormatter.Percent(90, culture), flyout.Rows[0].Value);
    }

    [Fact]
    public void With_only_batteries_on_the_taskbar_a_click_opens_task_manager()
    {
        using var flyout = Create(s =>
        {
            s.StatsShowCpu = s.StatsShowRam = s.StatsShowGpu = s.StatsShowNetwork = s.StatsShowDisk = false;
            s.StatsShowBluetoothBattery = true;
        });

        flyout.ToggleAtPointer();

        Assert.False(flyout.IsVisible);
        Assert.Equal(1, _taskManager);
    }

    [Fact]
    public void Its_button_opens_task_manager_and_closes_it()
    {
        using var flyout = Create();
        flyout.ToggleAtPointer();

        flyout.OpenTaskManagerCommand.Execute(null);

        Assert.False(flyout.IsVisible);
        Assert.Equal(1, _taskManager);
    }

    [Fact]
    public void The_busiest_apps_are_listed_now_and_at_the_moment_pointed_at()
    {
        var culture = CultureInfo.CurrentCulture;
        using var flyout = Create();
        Emit(new SystemStats { CpuPercent = 95, TopCpu = [new("game.exe", "Game", @"C:\game.exe", 91.26)], TopMemory = [] });
        for (var i = 0; i < 90; i++)
        {
            Emit(new SystemStats
            {
                CpuPercent = 5,
                TopCpu = [new("svchost.exe", "Host Process for Windows Services", null, 3), new("a.exe", "A", null, 1)],
                TopMemory = [new("b.exe", "B", null, 2.0 * 1024 * 1024 * 1024)],
            });
        }

        flyout.ToggleAtPointer();

        Assert.True(flyout.ShowsApps);
        Assert.Equal(TopApps.Count, flyout.TopCpu.Count);
        Assert.Equal([Localizer.Instance.Get("StatsFlyout_Services"), "A", string.Empty], flyout.TopCpu.Select(row => row.Name));
        Assert.Equal(StatsFormatter.Size(2.0 * 1024 * 1024 * 1024, culture), flyout.TopMemory[0].Value);

        flyout.PointAt(0.5);
        Assert.Equal(["Game", string.Empty, string.Empty], flyout.TopCpu.Select(row => row.Name));
        Assert.Equal(string.Format(culture, "{0:0.0}%", 91.26), flyout.TopCpu[0].Value);
        Assert.Equal(@"C:\game.exe", flyout.TopCpu[0].Path);
        Assert.Equal(string.Empty, flyout.TopMemory[0].Name);
    }

    [Fact]
    public void The_lists_of_apps_can_be_switched_off()
    {
        using var flyout = Create(s => s.StatsShowApps = false);
        flyout.ToggleAtPointer();

        Assert.False(flyout.ShowsApps);
    }

    [Fact]
    public void Switching_a_figure_off_takes_its_graph_away()
    {
        using var flyout = Create();
        flyout.ToggleAtPointer();

        _settings.Update(s => s.StatsShowCpu = false);

        Assert.True(flyout.IsVisible);
        Assert.DoesNotContain(flyout.Rows, row => row.Kind == SystemStatsKinds.Cpu);
    }

    [Fact]
    public void Switching_the_stats_off_closes_it_and_forgets_the_readings()
    {
        using var flyout = Create();
        Emit(new SystemStats { CpuPercent = 10 });
        flyout.ToggleAtPointer();

        _settings.Update(s => s.TaskbarStatsEnabled = false);
        Assert.False(flyout.IsVisible);
        Emit(new SystemStats { CpuPercent = 10 });

        _settings.Update(s => s.TaskbarStatsEnabled = true);
        flyout.ToggleAtPointer();
        Assert.Empty(flyout.Rows[0].Points);
    }
}
