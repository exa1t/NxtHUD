using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the low mouse battery flyout: shown once when a supported wireless mouse drops below the
/// chosen level, and again only after it has been charged.
/// </summary>
public sealed class MouseBatteryFlyoutViewModel : FlyoutViewModelBase
{
    /// <summary>Battery glyph (10%) in Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public const string LowGlyph = "\uE851";

    private readonly IMouseBatterySource _source;
    private readonly Localizer _localizer;
    private readonly LowBatteryAlert _alert = new();

    private string _text = string.Empty;

    /// <param name="source">Where the battery level comes from.</param>
    /// <param name="settings">App settings.</param>
    /// <param name="hideTimer">Timer that drives auto-hide.</param>
    /// <param name="localizer">Source of the warning text.</param>
    /// <param name="isFullscreenAppActive">Returns true while a fullscreen app is in the foreground.</param>
    public MouseBatteryFlyoutViewModel(
        IMouseBatterySource source,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Localizer localizer,
        Func<bool>? isFullscreenAppActive = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localizer);

        _source = source;
        _localizer = localizer;
        _source.Changed += OnBatteryChanged;
    }

    public string Glyph => LowGlyph;

    /// <summary>For example "Mouse battery low: 15%".</summary>
    public string Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    protected override bool IsEnabled(AppSettings settings) => settings.MouseLowBatteryAlert;

    protected override void OnDisposed() => _source.Changed -= OnBatteryChanged;

    private void OnBatteryChanged(object? sender, EventArgs e)
    {
        var percent = _source.Percent;
        if (!_alert.Update(percent, Settings.Current.MouseLowBatteryPercent))
        {
            return;
        }

        Text = string.Format(_localizer.Culture, _localizer.Get("MouseBattery_Low"), percent);
        TryShow();
    }
}
