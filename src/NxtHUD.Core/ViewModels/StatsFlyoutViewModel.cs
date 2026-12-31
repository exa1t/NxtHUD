using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the stats flyout, which a click on the taskbar stats opens: a graph of the last few
/// minutes for each figure on the taskbar that has one.
/// </summary>
/// <remarks>
/// It only listens to the readings the taskbar stats ask for anyway, and remembers them even while
/// it is closed, so that the graphs are there at once. Unlike the other flyouts it stays until it
/// is closed: people open it to watch something.
/// </remarks>
public sealed class StatsFlyoutViewModel : FlyoutViewModelBase
{
    /// <summary>The figures with a graph, in the order they are shown.</summary>
    private static readonly SystemStatsKinds[] GraphKinds =
    [
        SystemStatsKinds.Cpu, SystemStatsKinds.Ram, SystemStatsKinds.Gpu, SystemStatsKinds.Network, SystemStatsKinds.Disk,
    ];

    /// <summary>Lowest top of a graph of transfer rates, so that a trickle does not look like a flood.</summary>
    private const double LowestTop = 100 * 1024;

    private readonly ISystemStatsSource _source;
    private readonly Action _openTaskManager;
    private readonly Localizer _localizer;
    private readonly Func<TimeSpan> _clock;
    private readonly IMouseBatterySource? _mouse;
    private readonly IBluetoothBatterySource? _bluetooth;
    private readonly IBatteryTimes? _batteryTimes;
    private readonly StatsHistory _history = new();
    private SystemStatsKinds _kinds;
    private double? _pointedAt;
    private bool _showsApps;
    private IReadOnlyList<BatteryRow> _batteries = [];
    private string _caption = string.Empty;

    /// <param name="settings">App settings.</param>
    /// <param name="source">Where the figures come from.</param>
    /// <param name="hideTimer">Not used: the flyout stays until it is closed.</param>
    /// <param name="openTaskManager">Opens Task Manager.</param>
    /// <param name="localizer">Source of the texts.</param>
    /// <param name="clock">Time on a clock that never goes back.</param>
    /// <param name="mouse">Battery of a mouse on a 2.4 GHz receiver.</param>
    /// <param name="bluetooth">Batteries of connected Bluetooth devices.</param>
    /// <param name="batteryTimes">How long they will last.</param>
    public StatsFlyoutViewModel(
        ISettingsService settings,
        ISystemStatsSource source,
        IDelayTimer hideTimer,
        Action openTaskManager,
        Localizer localizer,
        Func<TimeSpan> clock,
        IMouseBatterySource? mouse = null,
        IBluetoothBatterySource? bluetooth = null,
        IBatteryTimes? batteryTimes = null)
        : base(settings, hideTimer, null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(openTaskManager);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(clock);

        _source = source;
        _openTaskManager = openTaskManager;
        _localizer = localizer;
        _clock = clock;
        _mouse = mouse;
        _bluetooth = bluetooth;
        _batteryTimes = batteryTimes;
        _kinds = KindsFor(settings.Current);
        OpenTaskManagerCommand = new RelayCommand(OpenTaskManager);
        _source.Updated += OnUpdated;
    }

    public IRelayCommand OpenTaskManagerCommand { get; }

    /// <summary>One graph per figure.</summary>
    public ObservableCollection<StatsGraphRow> Rows { get; } = [];

    /// <summary>The apps that use the most processor time, now or where the pointer is.</summary>
    public IReadOnlyList<TopAppRow> TopCpu { get; } = CreateTopRows();

    /// <summary>The same for memory.</summary>
    public IReadOnlyList<TopAppRow> TopMemory { get; } = CreateTopRows();

    /// <summary>Whether the two lists are shown.</summary>
    public bool ShowsApps
    {
        get => _showsApps;
        private set => SetProperty(ref _showsApps, value);
    }

    /// <summary>The batteries that are on the taskbar. Always as they are now: they hardly change in a few minutes.</summary>
    public IReadOnlyList<BatteryRow> Batteries
    {
        get => _batteries;
        private set
        {
            // Not at every reading: a new list would take the tooltip away from under the pointer.
            if (!_batteries.SequenceEqual(value))
            {
                _batteries = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasBatteries));
            }
        }
    }

    public bool HasBatteries => Batteries.Count > 0;

    /// <summary>What the graphs cover, such as "Last 3 minutes", or how long ago the place under the pointer was.</summary>
    public string Caption
    {
        get => _caption;
        private set => SetProperty(ref _caption, value);
    }

    /// <summary>The place on the graphs the pointer is at, from 0 to 1 (now); null when it is elsewhere.</summary>
    public double? PointedAt
    {
        get => _pointedAt;
        private set => SetProperty(ref _pointedAt, value);
    }

    /// <summary>
    /// Opens or closes it, for a click on the taskbar stats. When there is nothing to show (only
    /// batteries, and none is connected) Task Manager opens instead.
    /// </summary>
    public void ToggleAtPointer() => Toggle(atPointer: true);

    /// <summary>The same for a shortcut, on the display flyouts go on.</summary>
    public void Toggle() => Toggle(atPointer: false);

    private void Toggle(bool atPointer)
    {
        if (IsVisible)
        {
            Hide();
        }
        else if (HasContent)
        {
            IsAtPointer = atPointer;
            Show();
        }
        else
        {
            _openTaskManager();
        }
    }

    /// <summary>Shows the values at a place on the graphs instead of the newest; null for the newest again.</summary>
    public void PointAt(double? x)
    {
        x = x is { } value ? Math.Clamp(value, 0, 1) : null;
        if (x != PointedAt)
        {
            PointedAt = x;
            ShowValues();
        }
    }

    protected override bool HidesByItself => false;

    protected override bool HasContent => _kinds != SystemStatsKinds.None || ReadBatteries().Count > 0;

    protected override bool IsEnabled(AppSettings settings) =>
        settings.TaskbarStatsEnabled && StatsFormatter.KindsFor(settings) != SystemStatsKinds.None;

    protected override void OnShowing()
    {
        if (!IsVisible)
        {
            PointedAt = null;
            BuildRows();
        }
    }

    protected override void OnHidden()
    {
        PointedAt = null;
        Rows.Clear();
    }

    protected override void OnDisposed() => _source.Updated -= OnUpdated;

    protected override void OnSettingsChanged(SettingsChangedEventArgs e)
    {
        var kinds = KindsFor(e.Current);
        if (!e.Current.TaskbarStatsEnabled)
        {
            _history.Clear();
        }

        if (kinds != _kinds)
        {
            _kinds = kinds;
            if (IsVisible)
            {
                BuildRows();
            }
        }
    }

    private static SystemStatsKinds KindsFor(AppSettings settings)
    {
        var graphs = GraphKinds.Aggregate(SystemStatsKinds.Apps, (all, kind) => all | kind);
        return settings.TaskbarStatsEnabled ? StatsFormatter.KindsFor(settings) & graphs : SystemStatsKinds.None;
    }

    private void OpenTaskManager()
    {
        Hide();
        _openTaskManager();
    }

    private void OnUpdated(object? sender, SystemStats stats)
    {
        // One that was still under way when the stats were switched off.
        if (!Settings.Current.TaskbarStatsEnabled)
        {
            return;
        }

        _history.Add(_clock(), stats);
        if (IsVisible)
        {
            ShowGraphs();
            ShowValues();
            Batteries = ReadBatteries();
        }
    }

    /// <summary>The batteries the taskbar shows, the mouse first as there.</summary>
    private List<BatteryRow> ReadBatteries()
    {
        var settings = Settings.Current;
        var rows = new List<BatteryRow>();
        if (!settings.TaskbarStatsEnabled)
        {
            return rows;
        }

        var culture = CultureInfo.CurrentCulture;
        string Left(TimeSpan? time) => time is { } left ? BatteryTimeText.Left(left, _localizer) : string.Empty;

        if (settings.StatsShowMouseBattery && _mouse?.Percent is { } level)
        {
            rows.Add(new BatteryRow(
                BluetoothBattery.Glyph(BluetoothDeviceKind.Mouse),
                _localizer.Get("StatsFlyout_Mouse"),
                _mouse.IsCharging ? _localizer.Get("StatsFlyout_Charging") : Left(_batteryTimes?.MouseTimeLeft),
                StatsFormatter.Percent(level, culture)));
        }

        if (settings.StatsShowBluetoothBattery && _bluetooth is not null)
        {
            var places = StatsPlacement.Parse(settings.StatsBatteryLines);
            rows.AddRange(BluetoothBattery.Visible(_bluetooth.Devices, settings.HiddenBluetoothDevices)
                .Where(device => StatsPlacement.PlaceOf(places, device.Id, settings.StatsBatteryLine) != StatsPlace.Off)
                .Select(device => new BatteryRow(
                    BluetoothBattery.Glyph(device.Kind),
                    device.Name,
                    Left(_batteryTimes?.TimeLeft(device.Id)),
                    StatsFormatter.Percent(device.Percent, culture))));
        }

        return rows;
    }

    private void BuildRows()
    {
        Rows.Clear();
        foreach (var kind in GraphKinds.Where(kind => _kinds.HasFlag(kind)))
        {
            Rows.Add(new StatsGraphRow(kind) { Name = _localizer.Get("Stats_" + kind) });
        }

        ShowsApps = _kinds.HasFlag(SystemStatsKinds.Apps);
        Batteries = ReadBatteries();

        ShowGraphs();
        ShowValues();
    }

    private void ShowGraphs()
    {
        foreach (var row in Rows)
        {
            var (first, second) = FiguresOf(row.Kind);
            var top = 100.0;
            if (second is not null)
            {
                top = StatsFormatter.RateScale(Math.Max(LowestTop, Math.Max(_history.Max(first), _history.Max(second))));
                row.Scale = StatsFormatter.Rate(top, CultureInfo.CurrentCulture);
                row.SecondPoints = _history.Points(second, top);
            }

            row.Points = _history.Points(first, top);
        }
    }

    private void ShowValues()
    {
        var stats = _history.Latest;
        if (PointedAt is { } x)
        {
            var there = _history.At(x);
            stats = there?.Stats;

            // Where nothing was measured, the time still says where the pointer is.
            var age = there?.Age ?? StatsHistory.Length * (1 - x);
            Caption = string.Format(CultureInfo.CurrentCulture, _localizer.Get("StatsFlyout_Ago"), age.ToString(@"m\:ss", CultureInfo.InvariantCulture));
        }
        else
        {
            // Without graphs there are only batteries, as they are now.
            Caption = Rows.Count == 0
                ? string.Empty
                : string.Format(CultureInfo.CurrentCulture, _localizer.Get("StatsFlyout_Last"), StatsHistory.Length.TotalMinutes);
        }

        foreach (var row in Rows)
        {
            ShowValues(row, stats ?? new SystemStats(), CultureInfo.CurrentCulture);
        }

        ShowApps(TopCpu, stats?.TopCpu, value => string.Format(CultureInfo.CurrentCulture, "{0:0.0}%", value));
        ShowApps(TopMemory, stats?.TopMemory, value => StatsFormatter.Size(value, CultureInfo.CurrentCulture));
    }

    private static List<TopAppRow> CreateTopRows() => Enumerable.Range(0, TopApps.Count).Select(_ => new TopAppRow()).ToList();

    private void ShowApps(IReadOnlyList<TopAppRow> rows, IReadOnlyList<AppUsage>? apps, Func<double, string> format)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (i < apps?.Count)
            {
                rows[i].Show(NameOf(apps[i]), apps[i].Path, format(apps[i].Value));
            }
            else
            {
                rows[i].Show(string.Empty, null, string.Empty);
            }
        }
    }

    /// <summary>Two parts of Windows that are often busy have names that say little.</summary>
    private string NameOf(AppUsage app) => app.Image.ToUpperInvariant() switch
    {
        "SVCHOST.EXE" => _localizer.Get("StatsFlyout_Services"),
        "MSMPENG.EXE" => "Microsoft Defender",
        _ => app.Name,
    };

    private static void ShowValues(StatsGraphRow row, SystemStats stats, CultureInfo culture)
    {
        var (first, second) = FiguresOf(row.Kind);
        if (second is not null)
        {
            row.Value = StatsFormatter.Rate(first(stats), culture);
            row.SecondValue = StatsFormatter.Rate(second(stats), culture);
            return;
        }

        row.Value = StatsFormatter.Percent(first(stats), culture);
        row.Detail = row.Kind switch
        {
            SystemStatsKinds.Ram when stats is { RamUsedBytes: { } used, RamTotalBytes: { } total } =>
                StatsFormatter.Size(used, culture) + " / " + StatsFormatter.Size(total, culture),
            SystemStatsKinds.Gpu => string.Join("  •  ", new[]
            {
                stats.VramBytes is { } vram ? StatsFormatter.Size(vram, culture) : null,
                stats.GpuTemperatureC is { } temperature ? string.Format(culture, "{0:0}°C", temperature) : null,
            }.Where(text => text is not null)),
            _ => string.Empty,
        };
    }

    /// <summary>What a graph's lines show. The filled one comes first: what most people look for.</summary>
    private static (Func<SystemStats, double?> First, Func<SystemStats, double?>? Second) FiguresOf(SystemStatsKinds kind) => kind switch
    {
        SystemStatsKinds.Cpu => (stats => stats.CpuPercent, null),
        SystemStatsKinds.Ram => (stats => stats.RamPercent, null),
        SystemStatsKinds.Gpu => (stats => stats.GpuPercent, null),
        SystemStatsKinds.Network => (stats => stats.NetworkDownBytesPerSecond, stats => stats.NetworkUpBytesPerSecond),
        _ => (stats => stats.DiskReadBytesPerSecond, stats => stats.DiskWriteBytesPerSecond),
    };
}
