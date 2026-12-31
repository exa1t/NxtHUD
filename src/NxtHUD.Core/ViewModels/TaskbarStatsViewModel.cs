using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the system stats panel on the taskbar: two lines of figures that refresh at the pace the user chose, and a click that opens the graphs.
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
    private readonly MicrophoneFlyoutViewModel? _microphone;

    private SystemStatsKinds _kinds;
    private StatsPlace _batteryLine;
    private string _batteryLines = string.Empty;
    private StatsContent _content = StatsContent.Empty;
    private string _batteryDetails = string.Empty;
    private int _intervalMs;
    private bool _refreshed;
    private bool _isVisible;
    private bool _showsStats;
    private bool _isMicrophoneMuted;
    private string _line1 = string.Empty;
    private string _line2 = string.Empty;

    /// <param name="settings">App settings.</param>
    /// <param name="source">Where the figures come from.</param>
    /// <param name="openDetails">Called when the panel is clicked (the app opens the stats flyout).</param>
    /// <param name="mouseBattery">Battery of a supported wireless mouse; null when there is none to ask.</param>
    /// <param name="bluetoothBattery">Battery levels of connected Bluetooth devices; null when there is none to ask.</param>
    /// <param name="microphone">Whether the microphone is muted; null to never show it.</param>
    public TaskbarStatsViewModel(
        ISettingsService settings,
        ISystemStatsSource source,
        Action openDetails,
        IMouseBatterySource? mouseBattery = null,
        IBluetoothBatterySource? bluetoothBattery = null,
        MicrophoneFlyoutViewModel? microphone = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(openDetails);

        _settings = settings;
        _source = source;
        _mouseBattery = mouseBattery;
        _bluetoothBattery = bluetoothBattery;
        _microphone = microphone;
        OpenDetailsCommand = new RelayCommand(openDetails);

        _source.Updated += OnUpdated;
        _settings.Changed += OnSettingsChanged;
        if (_microphone is not null)
        {
            _microphone.PropertyChanged += OnMicrophoneChanged;
        }

        Refresh();
    }

    public IRelayCommand OpenDetailsCommand { get; }

    /// <summary>Unmutes the microphone, for a click on its icon.</summary>
    public IRelayCommand? ToggleMicrophoneCommand => _microphone?.ToggleCommand;

    /// <summary>Whether to show that the microphone is muted. The panel appears for that alone, too.</summary>
    public bool IsMicrophoneMuted
    {
        get => _isMicrophoneMuted;
        private set => SetProperty(ref _isMicrophoneMuted, value);
    }

    /// <summary>The figures on each line; the panel leaves out what does not fit. All of it is <see cref="Line1"/> and <see cref="Line2"/>.</summary>
    public StatsContent Content
    {
        get => _content;
        private set => SetProperty(ref _content, value);
    }

    /// <summary>The shown Bluetooth devices by full name and level, one a line, for the tooltip. Empty when none.</summary>
    public string BatteryDetails
    {
        get => _batteryDetails;
        private set => SetProperty(ref _batteryDetails, value);
    }

    /// <summary>True while the panel is switched on and at least one figure is chosen, or the microphone is muted.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>The first line, such as "CPU 13%  •  RAM 68%  •  GPU 5%". Empty when nothing is on it.</summary>
    public string Line1
    {
        get => _line1;
        private set => SetProperty(ref _line1, value);
    }

    /// <summary>The second line, such as "▲ 12 KB/s  ▼ 340 KB/s  •  Disk R 1.2 MB/s  W 0 KB/s". Empty when nothing is on it.</summary>
    public string Line2
    {
        get => _line2;
        private set => SetProperty(ref _line2, value);
    }

    public void Dispose()
    {
        _source.Updated -= OnUpdated;
        _settings.Changed -= OnSettingsChanged;
        if (_microphone is not null)
        {
            _microphone.PropertyChanged -= OnMicrophoneChanged;
        }

        _source.SetActive(SystemStatsKinds.None, TimeSpan.Zero);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        Refresh();
        ShowMicrophone();
    }

    private void OnMicrophoneChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowMicrophone();

    private void ShowMicrophone()
    {
        IsMicrophoneMuted = _microphone?.IsMuted == true && _settings.Current.ShowMutedMicrophone;
        IsVisible = _showsStats || IsMicrophoneMuted;
    }

    private void OnUpdated(object? sender, SystemStats stats)
    {
        if (!_showsStats)
        {
            return;
        }

        var bluetooth = _bluetoothBattery is null || !_kinds.HasFlag(SystemStatsKinds.BluetoothBattery)
            ? null
            : ShownDevices(_bluetoothBattery.Devices);
        BatteryDetails = bluetooth is null ? string.Empty : BluetoothBattery.Details(bluetooth, System.Globalization.CultureInfo.CurrentCulture);
        var shown = stats with
        {
            MouseBatteryPercent = _mouseBattery?.Percent,
            MouseBatteryCharging = _mouseBattery?.IsCharging == true,
            BluetoothBatteries = bluetooth,
        };
        Show(StatsFormatter.Format(shown, _kinds, null, _batteryLine, _batteryLines));
    }

    /// <summary>
    /// Leaves out the devices the user hid, so that the numbers on two of a kind count only what is
    /// on the panel.
    /// </summary>
    private List<BluetoothBatteryDevice> ShownDevices(IReadOnlyList<BluetoothBatteryDevice> devices)
    {
        var places = StatsPlacement.Parse(_batteryLines);
        return BluetoothBattery.Visible(devices, _settings.Current.HiddenBluetoothDevices)
            .Where(device => StatsPlacement.PlaceOf(places, device.Id, _batteryLine) != StatsPlace.Off)
            .ToList();
    }

    private void Show(StatsContent content)
    {
        Content = content;
        (Line1, Line2) = content.Text;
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
        if (_refreshed && visible == _showsStats && kinds == _kinds && interval == _intervalMs && batteryLine == _batteryLine && batteryLines == _batteryLines)
        {
            return;
        }

        _refreshed = true;
        _kinds = kinds;
        _intervalMs = interval;
        _batteryLine = batteryLine;
        _batteryLines = batteryLines;
        _showsStats = visible;
        IsVisible = visible || IsMicrophoneMuted;

        if (visible)
        {
            // Show the labels straight away, with dashes until the first reading arrives.
            Show(StatsFormatter.Format(new SystemStats(), _kinds, null, _batteryLine, _batteryLines));
            _source.SetActive(_kinds, TimeSpan.FromMilliseconds(interval));
        }
        else
        {
            _source.SetActive(SystemStatsKinds.None, TimeSpan.Zero);
            Show(StatsContent.Empty);
            BatteryDetails = string.Empty;
        }
    }
}
