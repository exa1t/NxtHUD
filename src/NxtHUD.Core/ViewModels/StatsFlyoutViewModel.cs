using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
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
    private readonly StatsHistory _history = new();
    private SystemStatsKinds _kinds;
    private double? _pointedAt;
    private string _caption = string.Empty;

    /// <param name="settings">App settings.</param>
    /// <param name="source">Where the figures come from.</param>
    /// <param name="hideTimer">Not used: the flyout stays until it is closed.</param>
    /// <param name="openTaskManager">Opens Task Manager.</param>
    /// <param name="localizer">Source of the texts.</param>
    /// <param name="clock">Time on a clock that never goes back.</param>
    public StatsFlyoutViewModel(
        ISettingsService settings,
        ISystemStatsSource source,
        IDelayTimer hideTimer,
        Action openTaskManager,
        Localizer localizer,
        Func<TimeSpan> clock)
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
        _kinds = KindsFor(settings.Current);
        OpenTaskManagerCommand = new RelayCommand(OpenTaskManager);
        _source.Updated += OnUpdated;
    }

    public IRelayCommand OpenTaskManagerCommand { get; }

    /// <summary>One graph per figure.</summary>
    public ObservableCollection<StatsGraphRow> Rows { get; } = [];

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
    /// Opens or closes it, for a click on the taskbar stats. Without a figure that has a graph
    /// (only batteries, say) there is nothing to show, and Task Manager opens instead.
    /// </summary>
    public void ToggleAtPointer()
    {
        if (IsVisible)
        {
            Hide();
        }
        else if (HasContent)
        {
            IsAtPointer = true;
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

    protected override bool HasContent => _kinds != SystemStatsKinds.None;

    protected override bool IsEnabled(AppSettings settings) => KindsFor(settings) != SystemStatsKinds.None;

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
        var graphs = GraphKinds.Aggregate((all, kind) => all | kind);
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
        }
    }

    private void BuildRows()
    {
        Rows.Clear();
        foreach (var kind in GraphKinds.Where(kind => _kinds.HasFlag(kind)))
        {
            Rows.Add(new StatsGraphRow(kind) { Name = _localizer.Get("Stats_" + kind) });
        }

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
            Caption = string.Format(CultureInfo.CurrentCulture, _localizer.Get("StatsFlyout_Last"), StatsHistory.Length.TotalMinutes);
        }

        foreach (var row in Rows)
        {
            ShowValues(row, stats ?? new SystemStats(), CultureInfo.CurrentCulture);
        }
    }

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
