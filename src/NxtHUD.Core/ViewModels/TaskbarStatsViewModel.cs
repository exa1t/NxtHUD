using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the system stats panel on the taskbar: two lines of text (load figures, then transfer
/// rates) that refresh at the pace the user chose, and a click that opens Task Manager.
/// </summary>
/// <remarks>
/// The stats source only measures while the panel is switched on and has something to show,
/// and only the figures that are switched on, so the panel costs nothing when it is off.
/// </remarks>
public sealed class TaskbarStatsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsService _settings;
    private readonly ISystemStatsSource _source;
    private readonly IMouseBatterySource? _mouseBattery;
    private readonly IBluetoothBatterySource? _bluetoothBattery;

    private SystemStatsKinds _kinds;
    private StatsBatteryLine _batteryLine;
    private string _batteryLines = string.Empty;
    private IReadOnlyList<(string Line1, string Line2)> _variants = [(string.Empty, string.Empty)];
    private string _batteryDetails = string.Empty;
    private int _intervalMs;
    private bool _refreshed;
    private bool _isVisible;
    private string _line1 = string.Empty;
    private string _line2 = string.Empty;

    /// <param name="settings">App settings.</param>
    /// <param name="source">Where the figures come from.</param>
    /// <param name="openDetails">Called when the panel is clicked (the app opens Task Manager).</param>
    /// <param name="mouseBattery">Battery of a supported wireless mouse; null when there is none to ask.</param>
    /// <param name="bluetoothBattery">Battery levels of connected Bluetooth devices; null when there is none to ask.</param>
    public TaskbarStatsViewModel(
        ISettingsService settings,
        ISystemStatsSource source,
        Action openDetails,
        IMouseBatterySource? mouseBattery = null,
        IBluetoothBatterySource? bluetoothBattery = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(openDetails);

        _settings = settings;
        _source = source;
        _mouseBattery = mouseBattery;
        _bluetoothBattery = bluetoothBattery;
        OpenDetailsCommand = new RelayCommand(openDetails);

        _source.Updated += OnUpdated;
        _settings.Changed += OnSettingsChanged;
        Refresh();
    }

    public IRelayCommand OpenDetailsCommand { get; }

    /// <summary>
    /// The text from fullest to sparest (see <see cref="StatsFormatter.FormatVariants"/>); the
    /// panel shows the fullest one that fits. The first is always <see cref="Line1"/> and <see cref="Line2"/>.
    /// </summary>
    public IReadOnlyList<(string Line1, string Line2)> Variants
    {
        get => _variants;
        private set => SetProperty(ref _variants, value);
    }

    /// <summary>The shown Bluetooth devices by full name and level, one a line, for the tooltip. Empty when none.</summary>
    public string BatteryDetails
    {
        get => _batteryDetails;
        private set => SetProperty(ref _batteryDetails, value);
    }

    /// <summary>True while the panel is switched on and at least one figure is chosen.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>Load figures, such as "CPU 13%  •  RAM 68%  •  GPU 5%". Empty when none are chosen.</summary>
    public string Line1
    {
        get => _line1;
        private set => SetProperty(ref _line1, value);
    }

    /// <summary>Transfer rates, such as "▲ 12 KB/s  ▼ 340 KB/s  •  Disk R 1.2 MB/s  W 0 KB/s". Empty when none are chosen.</summary>
    public string Line2
    {
        get => _line2;
        private set => SetProperty(ref _line2, value);
    }

    public void Dispose()
    {
        _source.Updated -= OnUpdated;
        _settings.Changed -= OnSettingsChanged;
        _source.SetActive(SystemStatsKinds.None, TimeSpan.Zero);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e) => Refresh();

    private void OnUpdated(object? sender, SystemStats stats)
    {
        if (!IsVisible)
        {
            return;
        }

        var bluetooth = _bluetoothBattery is null || !_kinds.HasFlag(SystemStatsKinds.BluetoothBattery)
            ? null
            : BluetoothBattery.Visible(_bluetoothBattery.Devices, _settings.Current.HiddenBluetoothDevices);
        BatteryDetails = bluetooth is null ? string.Empty : BluetoothBattery.Details(bluetooth, System.Globalization.CultureInfo.CurrentCulture);
        var shown = stats with
        {
            MouseBatteryPercent = _mouseBattery?.Percent,
            MouseBatteryCharging = _mouseBattery?.IsCharging == true,
            BluetoothBatteries = bluetooth,
        };
        Show(StatsFormatter.FormatVariants(shown, _kinds, null, _batteryLine, _batteryLines));
    }

    private void Show(IReadOnlyList<(string Line1, string Line2)> variants)
    {
        Variants = variants;
        (Line1, Line2) = variants[0];
    }

    private void Refresh()
    {
        var settings = _settings.Current;
        var kinds = StatsFormatter.KindsFor(settings);
        var visible = settings.TaskbarStatsEnabled && kinds != SystemStatsKinds.None;
        var interval = settings.StatsIntervalMs;
        var batteryLine = settings.StatsBatteryLine;
        var batteryLines = settings.StatsBatteryLines;

        // Most settings changes have nothing to do with the panel: leave the figures alone.
        if (_refreshed && visible == IsVisible && kinds == _kinds && interval == _intervalMs && batteryLine == _batteryLine && batteryLines == _batteryLines)
        {
            return;
        }

        _refreshed = true;
        _kinds = kinds;
        _intervalMs = interval;
        _batteryLine = batteryLine;
        _batteryLines = batteryLines;
        IsVisible = visible;

        if (IsVisible)
        {
            // Show the labels straight away, with dashes until the first reading arrives.
            Show(StatsFormatter.FormatVariants(new SystemStats(), _kinds, null, _batteryLine, _batteryLines));
            _source.SetActive(_kinds, TimeSpan.FromMilliseconds(interval));
        }
        else
        {
            _source.SetActive(SystemStatsKinds.None, TimeSpan.Zero);
            Show([(string.Empty, string.Empty)]);
            BatteryDetails = string.Empty;
        }
    }
}
