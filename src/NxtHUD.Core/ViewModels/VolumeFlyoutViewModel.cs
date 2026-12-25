using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the volume flyout: the system volume with a matching speaker icon and, when the user has
/// opened it, a mixer with a level for every app that has sound open.
/// </summary>
public sealed class VolumeFlyoutViewModel : FlyoutViewModelBase
{
    // Speaker glyphs in Segoe Fluent Icons / Segoe MDL2 Assets.
    public const string MutedGlyph = "";
    public const string LowGlyph = "";
    public const string MediumGlyph = "";
    public const string HighGlyph = "";

    private readonly IVolumeService _volume;
    private readonly IAudioMixerService? _mixer;

    private bool _isMixerOpen;
    private bool _isMixerEmpty;
    private bool _isAvailable;
    private int _percent;
    private bool _isMuted;
    private string _glyph = MutedGlyph;

    public VolumeFlyoutViewModel(
        IVolumeService volume,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Func<bool>? isFullscreenAppActive = null,
        IAudioMixerService? mixer = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(volume);
        _volume = volume;
        _mixer = mixer;
        ToggleMuteCommand = new RelayCommand(ToggleMute);
        ToggleMixerCommand = new RelayCommand(() => SetMixerOpen(!IsMixerOpen));
        _isMixerOpen = mixer is not null && settings.Current.VolumeMixerOpen;
    }

    public IRelayCommand ToggleMuteCommand { get; }

    /// <summary>Opens or closes the mixer below the system volume; the choice is remembered.</summary>
    public IRelayCommand ToggleMixerCommand { get; }

    public bool HasMixer => _mixer is not null;

    public bool IsMixerOpen
    {
        get => _isMixerOpen;
        private set => SetProperty(ref _isMixerOpen, value);
    }

    /// <summary>The apps in the mixer. Their order stays put while the flyout is open.</summary>
    public ObservableCollection<AppVolumeViewModel> Apps { get; } = new();

    /// <summary>True when the mixer is open and no app has sound open.</summary>
    public bool IsMixerEmpty
    {
        get => _isMixerEmpty;
        private set => SetProperty(ref _isMixerEmpty, value);
    }

    /// <summary>False when there is no playback device to report on.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        private set => SetProperty(ref _isAvailable, value);
    }

    /// <summary>The volume as a whole percentage, 0 to 100. Setting it changes the system volume, and unmutes it.</summary>
    public int Percent
    {
        get => _percent;
        set
        {
            var percent = Math.Clamp(value, 0, 100);
            if (percent == _percent)
            {
                return;
            }

            _volume.SetLevel(percent / 100.0);
            Refresh();
            if (_percent != percent)
            {
                // Some devices only have a few steps, and a device can be gone: show what it really has.
                OnPropertyChanged();
            }
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set => SetProperty(ref _isMuted, value);
    }

    /// <summary>The speaker icon for the current level and mute state.</summary>
    public string Glyph
    {
        get => _glyph;
        private set => SetProperty(ref _glyph, value);
    }

    /// <summary>Call after a volume key has taken effect: re-reads the volume and shows the flyout.</summary>
    public void OnVolumeKeyHandled()
    {
        Refresh();
        TryShow();
    }

    /// <summary>Shows the flyout with the mixer open, or hides it if that is what is showing. For the tray menu.</summary>
    public void ToggleMixerFlyout()
    {
        if (IsVisible && IsMixerOpen)
        {
            Hide();
            return;
        }

        Refresh();
        if (!IsAvailable)
        {
            return;
        }

        SetMixerOpen(true);
        Show();
    }

    /// <summary>
    /// Re-reads the volume. The window calls this on a fast tick while the flyout is visible,
    /// so it also follows changes made elsewhere (a held key, the taskbar slider).
    /// </summary>
    public void Refresh()
    {
        var state = _volume.GetState();
        if (state is not VolumeState current)
        {
            IsAvailable = false;
            return;
        }

        var percent = ToPercent(current.Level);

        IsAvailable = true;
        SetProperty(ref _percent, percent, nameof(Percent));
        IsMuted = current.IsMuted;
        Glyph = GetGlyph(percent, current.IsMuted);
    }

    /// <summary>
    /// Re-reads the apps in the mixer, while it is open. Slower than <see cref="Refresh"/>, so the
    /// window calls it less often.
    /// </summary>
    public void RefreshMixer()
    {
        if (_mixer is null || !IsMixerOpen)
        {
            return;
        }

        var apps = _mixer.GetApps().ToDictionary(app => app.Id);
        for (var i = Apps.Count - 1; i >= 0; i--)
        {
            if (apps.Remove(Apps[i].Id, out var app))
            {
                Apps[i].Update(app, NameOf(app));
            }
            else
            {
                Apps.RemoveAt(i);
            }
        }

        // What is new goes to the end, so nothing moves under the pointer. On opening, everything is
        // new: apps that are playing first, the system sounds last.
        foreach (var app in apps.Values
            .OrderBy(app => app.IsSystemSounds)
            .ThenByDescending(app => app.IsPlaying)
            .ThenBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
        {
            Apps.Add(new AppVolumeViewModel(_mixer, app, NameOf(app)));
        }

        IsMixerEmpty = Apps.Count == 0;
    }

    /// <summary>A level from 0.0 to 1.0 as a whole percentage.</summary>
    public static int ToPercent(double level) =>
        (int)Math.Round(Math.Clamp(level, 0.0, 1.0) * 100.0, MidpointRounding.AwayFromZero);

    public static string GetGlyph(int percent, bool isMuted)
    {
        if (isMuted || percent <= 0)
        {
            return MutedGlyph;
        }

        return percent switch
        {
            <= 33 => LowGlyph,
            <= 66 => MediumGlyph,
            _ => HighGlyph,
        };
    }

    protected override bool HasContent => IsAvailable;

    protected override bool IsEnabled(AppSettings settings) => settings.VolumeFlyoutEnabled;

    protected override void OnShowing()
    {
        Refresh();
        if (!IsVisible)
        {
            // A fresh list, so that what is playing now comes first.
            Apps.Clear();
            RefreshMixer();
        }
    }

    protected override void OnHidden() => _mixer?.Release();

    protected override void OnDisposed() => _mixer?.Release();

    protected override void OnSettingsChanged(SettingsChangedEventArgs e)
    {
        if (e.Previous.VolumeMixerOpen != e.Current.VolumeMixerOpen)
        {
            ApplyMixerOpen(e.Current.VolumeMixerOpen);
        }
    }

    private void SetMixerOpen(bool open)
    {
        if (_mixer is not null)
        {
            Settings.Update(s => s.VolumeMixerOpen = open);
        }
    }

    private void ApplyMixerOpen(bool open)
    {
        IsMixerOpen = _mixer is not null && open;
        Apps.Clear();
        IsMixerEmpty = false;
        if (!IsMixerOpen)
        {
            _mixer?.Release();
        }
        else if (IsVisible)
        {
            RefreshMixer();
        }
    }

    private void ToggleMute()
    {
        _volume.ToggleMute();
        Refresh();
    }

    private static string NameOf(AppVolume app) =>
        app.IsSystemSounds ? Localizer.Instance.Get("Mixer_SystemSounds")
        : app.Name.Length > 0 ? app.Name
        : Localizer.Instance.Get("Mixer_UnknownApp");
}
