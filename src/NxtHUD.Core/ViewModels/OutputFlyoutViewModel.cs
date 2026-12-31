using NxtHUD.Core.Audio;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Switches sound to the next playback device, for a shortcut, and says which one it is now.
/// </summary>
public sealed class OutputFlyoutViewModel : FlyoutViewModelBase
{
    /// <summary>Between the ids in <see cref="AppSettings.SkippedOutputDevices"/>; no id contains it.</summary>
    private const char Separator = ';';

    private readonly IAudioDeviceService _outputs;
    private readonly Localizer _localizer;
    private bool _isSwitching;
    private int _waiting;
    private string _glyph = AudioDeviceOption.SpeakersGlyph;
    private string _text = string.Empty;

    /// <param name="outputs">The playback devices.</param>
    /// <param name="settings">App settings.</param>
    /// <param name="hideTimer">Timer that drives auto-hide.</param>
    /// <param name="localizer">Source of the texts.</param>
    /// <param name="isFullscreenAppActive">Returns true while a fullscreen app is in the foreground.</param>
    public OutputFlyoutViewModel(
        IAudioDeviceService outputs,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Localizer localizer,
        Func<bool>? isFullscreenAppActive = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(localizer);
        _outputs = outputs;
        _localizer = localizer;
    }

    /// <summary>The icon of the device.</summary>
    public string Glyph
    {
        get => _glyph;
        private set => SetProperty(ref _glyph, value);
    }

    /// <summary>Its name, such as "Headphones (soundcore R60i NC)".</summary>
    public string Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    /// <summary>
    /// Makes the next device the one in use, leaving out the ones the user does not want in the
    /// round. Pressing again while Windows is still busy goes one further.
    /// </summary>
    public async Task SwitchAsync()
    {
        _waiting++;
        if (_isSwitching)
        {
            return;
        }

        _isSwitching = true;
        try
        {
            while (_waiting > 0)
            {
                _waiting--;
                await SwitchOnceAsync();
            }
        }
        finally
        {
            _isSwitching = false;
            _waiting = 0;
        }

        TryShow();
    }

    /// <summary>The device after the current one, or null when there is no other.</summary>
    public static AudioDevice? Next(IReadOnlyList<AudioDevice> devices, string skipped)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var ids = ParseSkipped(skipped);
        var current = devices.Select((device, index) => (device, index)).FirstOrDefault(entry => entry.device.IsDefault, (null!, -1)).index;
        for (var step = 1; step <= devices.Count; step++)
        {
            var device = devices[(current + step + devices.Count) % devices.Count];
            if (!device.IsDefault && !ids.Contains(device.Id))
            {
                return device;
            }
        }

        return null;
    }

    public static IReadOnlySet<string> ParseSkipped(string? skipped) =>
        (skipped ?? string.Empty).Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The list with one device added or taken out.</summary>
    public static string SetSkipped(string? skipped, string id, bool skip)
    {
        var ids = ParseSkipped(skipped).Where(other => !other.Equals(id, StringComparison.OrdinalIgnoreCase));
        return string.Join(Separator, (skip ? ids.Append(id) : ids).Order(StringComparer.OrdinalIgnoreCase));
    }

    protected override bool IsEnabled(AppSettings settings) => true;

    private async Task SwitchOnceAsync()
    {
        var devices = await _outputs.GetDevicesAsync();
        var shown = devices.FirstOrDefault(device => device.IsDefault);
        if (Next(devices, Settings.Current.SkippedOutputDevices) is { } next && await _outputs.SetDefaultAsync(next.Id))
        {
            shown = next;
        }

        Glyph = AudioDeviceOption.GetGlyph(shown?.Kind ?? AudioDeviceKind.Speakers);
        Text = shown?.Name ?? _localizer.Get("Output_None");
    }
}
