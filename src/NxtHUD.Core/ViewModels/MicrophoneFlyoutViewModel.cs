using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Whether the microphone is muted, for everything that shows it: the flyout after the shortcut,
/// the button in the volume mixer and the icon on the taskbar.
/// </summary>
public sealed class MicrophoneFlyoutViewModel : FlyoutViewModelBase
{
    // Segoe Fluent Icons / Segoe MDL2 Assets.
    public const string OnGlyph = "\uE720";
    public const string MutedGlyph = "\uF781";

    private readonly IMicrophoneService _microphone;
    private readonly Localizer _localizer;

    /// <summary>Goes up with every change, so that a read from before it does not undo it.</summary>
    private int _changes;

    private bool _isReading;
    private bool _isAvailable;
    private bool _isMuted;
    private string _text = string.Empty;

    /// <param name="microphone">Mutes and unmutes.</param>
    /// <param name="settings">App settings.</param>
    /// <param name="hideTimer">Timer that drives auto-hide.</param>
    /// <param name="localizer">Source of the texts.</param>
    /// <param name="isFullscreenAppActive">Returns true while a fullscreen app is in the foreground.</param>
    public MicrophoneFlyoutViewModel(
        IMicrophoneService microphone,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Localizer localizer,
        Func<bool>? isFullscreenAppActive = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(microphone);
        ArgumentNullException.ThrowIfNull(localizer);

        _microphone = microphone;
        _localizer = localizer;
        ToggleCommand = new RelayCommand(() => _ = ToggleAsync(showFlyout: false));
    }

    /// <summary>Mutes or unmutes without the flyout, for buttons that show the result themselves.</summary>
    public IRelayCommand ToggleCommand { get; }

    /// <summary>False while there is no microphone.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        private set => SetProperty(ref _isAvailable, value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set
        {
            if (SetProperty(ref _isMuted, value))
            {
                OnPropertyChanged(nameof(Glyph));
            }
        }
    }

    public string Glyph => IsMuted ? MutedGlyph : OnGlyph;

    /// <summary>For example "Microphone is muted".</summary>
    public string Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    /// <summary>Mutes or unmutes the microphone.</summary>
    /// <param name="showFlyout">Whether to say so on screen: for the shortcut and the tray menu.</param>
    public async Task ToggleAsync(bool showFlyout)
    {
        _changes++;
        var muted = await _microphone.ToggleMutedAsync();
        _changes++;
        Apply(muted);
        if (showFlyout)
        {
            TryShow();
        }
    }

    /// <summary>Re-reads the state, which other apps and Windows' settings can change too.</summary>
    public async Task RefreshAsync()
    {
        if (_isReading)
        {
            return;
        }

        _isReading = true;
        var changes = _changes;
        var muted = await _microphone.GetMutedAsync();
        _isReading = false;
        if (changes == _changes)
        {
            Apply(muted);
        }
    }

    protected override bool IsEnabled(AppSettings settings) => true;

    protected override void OnShowing() =>
        Text = _localizer.Get(!IsAvailable ? "Microphone_None" : IsMuted ? "Microphone_Muted" : "Microphone_On");

    private void Apply(bool? muted)
    {
        IsAvailable = muted is not null;
        IsMuted = muted == true;
        if (IsVisible)
        {
            OnShowing();
        }
    }
}
