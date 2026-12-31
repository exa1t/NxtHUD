using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the low battery flyout: shown once when a supported wireless mouse, or a connected
/// Bluetooth device, drops below its chosen level, and again only after it has been charged.
/// </summary>
/// <remarks>
/// A warning that comes up while a fullscreen game or app is in the way waits until that ends,
/// and warnings that come up together share the flyout, one a line.
/// </remarks>
public sealed class MouseBatteryFlyoutViewModel : FlyoutViewModelBase
{
    /// <summary>Battery glyph (10%) in Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public const string LowGlyph = "\uE851";

    private readonly IMouseBatterySource _source;
    private readonly Localizer _localizer;

    /// <summary>How often a warning held back by a fullscreen app tries again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    /// <summary>Stands for the wireless mouse among the Bluetooth addresses in the lists below.</summary>
    private const string MouseKey = "MOUSE";

    private readonly IDelayTimer? _retryTimer;
    private readonly IBatteryTimes? _times;

    /// <summary>Devices whose warning is due but has not been on screen yet, in order.</summary>
    private readonly List<string> _due = new();

    /// <summary>Devices named in the flyout as it was last shown.</summary>
    private readonly List<string> _shown = new();

    private readonly LowBatteryAlert _alert = new();
    private readonly IBluetoothBatterySource? _bluetooth;
    private readonly Dictionary<string, LowBatteryAlert> _bluetoothAlerts = new(StringComparer.OrdinalIgnoreCase);

    private string _text = string.Empty;

    /// <param name="source">Where the battery level comes from.</param>
    /// <param name="settings">App settings.</param>
    /// <param name="hideTimer">Timer that drives auto-hide.</param>
    /// <param name="localizer">Source of the warning text.</param>
    /// <param name="isFullscreenAppActive">Returns true while a fullscreen app is in the foreground.</param>
    /// <param name="bluetooth">Battery levels of connected Bluetooth devices, when they should be watched too.</param>
    /// <param name="retryTimer">Timer that tries again when a fullscreen app held a warning back.</param>
    /// <param name="times">How long the batteries will last, to say so in the warning.</param>
    public MouseBatteryFlyoutViewModel(
        IMouseBatterySource source,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Localizer localizer,
        Func<bool>? isFullscreenAppActive = null,
        IBluetoothBatterySource? bluetooth = null,
        IDelayTimer? retryTimer = null,
        IBatteryTimes? times = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localizer);

        _source = source;
        _localizer = localizer;
        _times = times;
        _source.Changed += OnBatteryChanged;
        _bluetooth = bluetooth;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed += OnBluetoothChanged;
        }

        _retryTimer = retryTimer;
        if (_retryTimer is not null)
        {
            _retryTimer.Elapsed += OnRetryTimerElapsed;
        }
    }

    public string Glyph => LowGlyph;

    /// <summary>For example "Mouse battery low: 15%" or "soundcore R60i NC battery low: 15%"; one a line.</summary>
    public string Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    protected override bool IsEnabled(AppSettings settings) => settings.MouseLowBatteryAlert || settings.BluetoothLowBatteryAlert;

    protected override void OnDisposed()
    {
        _source.Changed -= OnBatteryChanged;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed -= OnBluetoothChanged;
        }

        if (_retryTimer is not null)
        {
            _retryTimer.Elapsed -= OnRetryTimerElapsed;
            _retryTimer.Stop();
        }
    }

    private void OnBatteryChanged(object? sender, EventArgs e)
    {
        // A mouse on its charger needs no warning; if it is unplugged while still low, it warns then.
        var percent = _source.IsCharging ? null : _source.Percent;
        if (_alert.Update(percent, Settings.Current.MouseLowBatteryPercent) && Settings.Current.MouseLowBatteryAlert)
        {
            AddDue(MouseKey);
        }

        ShowDue();
    }

    private void OnBluetoothChanged(object? sender, EventArgs e)
    {
        var settings = Settings.Current;
        if (!settings.BluetoothLowBatteryAlert || _bluetooth is null)
        {
            return;
        }

        foreach (var device in BluetoothBattery.Visible(_bluetooth.Devices, settings.HiddenBluetoothDevices))
        {
            if (!_bluetoothAlerts.TryGetValue(device.Id, out var alert))
            {
                alert = new LowBatteryAlert();
                _bluetoothAlerts[device.Id] = alert;
            }

            if (alert.Update(device.Percent, settings.BluetoothLowBatteryPercent))
            {
                AddDue(device.Id);
            }
        }

        ShowDue();
    }

    private void OnRetryTimerElapsed(object? sender, EventArgs e) => ShowDue();

    private void AddDue(string key)
    {
        if (!_due.Contains(key))
        {
            _due.Add(key);
        }
    }

    /// <summary>Shows every warning that is due and still true; keeps them for later if a fullscreen app is in the way.</summary>
    private void ShowDue()
    {
        _due.RemoveAll(IsChargedAgain);

        // Away or on its charger right now: say nothing, but keep the warning for when it is back.
        var ready = _due.Where(key => Warning(key) is not null).ToList();
        if (ready.Count == 0)
        {
            return;
        }

        // Still on screen with another device's warning: add to it rather than replace it.
        var keys = IsVisible ? _shown.Except(ready).Concat(ready).ToList() : ready;
        Text = string.Join('\n', keys.Select(Warning).OfType<string>());
        if (TryShow())
        {
            _due.RemoveAll(ready.Contains);
            _shown.Clear();
            _shown.AddRange(keys);
        }
        else
        {
            _retryTimer?.Start(RetryInterval);
        }
    }

    /// <summary>The level a device reports now, or null while it is away, charging, hidden or its warning is off.</summary>
    private int? Level(string key)
    {
        var settings = Settings.Current;
        if (key == MouseKey)
        {
            return settings.MouseLowBatteryAlert && !_source.IsCharging ? _source.Percent : null;
        }

        return settings.BluetoothLowBatteryAlert ? FindBluetooth(key)?.Percent : null;
    }

    private BluetoothBatteryDevice? FindBluetooth(string id) => _bluetooth is null
        ? null
        : BluetoothBattery.Visible(_bluetooth.Devices, Settings.Current.HiddenBluetoothDevices).FirstOrDefault(device => device.Id == id);

    private int Threshold(string key) =>
        key == MouseKey ? Settings.Current.MouseLowBatteryPercent : Settings.Current.BluetoothLowBatteryPercent;

    private bool IsChargedAgain(string key) => Level(key) is { } level && level >= Threshold(key);

    /// <summary>The warning line for a device, or null when there is nothing to warn about right now.</summary>
    private string? Warning(string key)
    {
        if (Level(key) is not { } level || level >= Threshold(key))
        {
            return null;
        }

        var warning = key == MouseKey
            ? string.Format(_localizer.Culture, _localizer.Get("MouseBattery_Low"), level)
            : string.Format(_localizer.Culture, _localizer.Get("BluetoothBattery_Low"), BluetoothBattery.ShortName(FindBluetooth(key)!.Name, 22), level);
        return (key == MouseKey ? _times?.MouseTimeLeft : _times?.TimeLeft(key)) is { } left
            ? warning + "\n" + BatteryTimeText.Left(left, _localizer)
            : warning;
    }
}
