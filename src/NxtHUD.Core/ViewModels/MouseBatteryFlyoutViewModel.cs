using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the low battery flyout: shown once when a supported wireless mouse, or a connected
/// Bluetooth device, drops below its chosen level, and again only after it has been charged.
/// </summary>
public sealed class MouseBatteryFlyoutViewModel : FlyoutViewModelBase
{
    /// <summary>Battery glyph (10%) in Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public const string LowGlyph = "\uE851";

    private readonly IMouseBatterySource _source;
    private readonly Localizer _localizer;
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
    public MouseBatteryFlyoutViewModel(
        IMouseBatterySource source,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Localizer localizer,
        Func<bool>? isFullscreenAppActive = null,
        IBluetoothBatterySource? bluetooth = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localizer);

        _source = source;
        _localizer = localizer;
        _source.Changed += OnBatteryChanged;
        _bluetooth = bluetooth;
        if (_bluetooth is not null)
        {
            _bluetooth.Changed += OnBluetoothChanged;
        }
    }

    public string Glyph => LowGlyph;

    /// <summary>For example "Mouse battery low: 15%" or "soundcore R60i NC battery low: 15%".</summary>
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
    }

    private void OnBatteryChanged(object? sender, EventArgs e)
    {
        // A mouse on its charger needs no warning; if it is unplugged while still low, it warns then.
        var percent = _source.IsCharging ? null : _source.Percent;
        if (!_alert.Update(percent, Settings.Current.MouseLowBatteryPercent) || !Settings.Current.MouseLowBatteryAlert)
        {
            return;
        }

        Text = string.Format(_localizer.Culture, _localizer.Get("MouseBattery_Low"), percent);
        TryShow();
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
                Text = string.Format(_localizer.Culture, _localizer.Get("BluetoothBattery_Low"), BluetoothBattery.ShortName(device.Name, 22), device.Percent);
                TryShow();
            }
        }
    }
}
