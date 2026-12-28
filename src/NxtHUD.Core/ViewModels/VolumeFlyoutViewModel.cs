using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the volume flyout: the system volume with a matching speaker icon and, when the user has
/// opened it, a mixer with a level for every app that has sound open and a choice of playback device.
/// </summary>
public sealed class VolumeFlyoutViewModel : FlyoutViewModelBase
{
    // Speaker glyphs in Segoe Fluent Icons / Segoe MDL2 Assets.
    public const string MutedGlyph = "";
    public const string LowGlyph = "";
    public const string MediumGlyph = "";
    public const string HighGlyph = "";

    /// <summary>
    /// How long opening the mixer may wait for the apps, so that the flyout appears at its full size.
    /// Usually a few milliseconds are enough; after this the apps follow when Windows has answered.
    /// </summary>
    private static readonly TimeSpan OpeningPatience = TimeSpan.FromMilliseconds(100);

    private readonly IVolumeService _volume;
    private readonly IAudioMixerService? _mixer;
    private readonly IAudioOutputService? _outputs;

    /// <summary>Goes up with everything that makes a read under way out of date.</summary>
    private int _changes;

    private bool _isReading;

    /// <summary>The same for the system volume.</summary>
    private int _volumeChanges;

    private bool _isReadingVolume;
    private bool _isSendingLevel;
    private int? _nextLevel;
    private bool _isMixerOpen;
    private bool _isMixerEmpty;
    private bool _isOutputListOpen;
    private AudioOutputOption? _currentOutput;
    private bool _isAvailable;
    private int _percent;
    private bool _isMuted;
    private string _glyph = MutedGlyph;

    public VolumeFlyoutViewModel(
        IVolumeService volume,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Func<bool>? isFullscreenAppActive = null,
        IAudioMixerService? mixer = null,
        IAudioOutputService? outputs = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(volume);
        _volume = volume;
        _mixer = mixer;
        _outputs = outputs;
        ToggleMuteCommand = new RelayCommand(ToggleMute);
        ToggleMixerCommand = new RelayCommand(() => SetMixerOpen(!IsMixerOpen));
        ToggleOutputListCommand = new RelayCommand(() => IsOutputListOpen = !IsOutputListOpen);
        _isMixerOpen = mixer is not null && settings.Current.VolumeMixerOpen;
    }

    public IRelayCommand ToggleMuteCommand { get; }

    /// <summary>Opens or closes the mixer below the system volume; the choice is remembered.</summary>
    public IRelayCommand ToggleMixerCommand { get; }

    /// <summary>Unfolds or folds the list of playback devices.</summary>
    public IRelayCommand ToggleOutputListCommand { get; }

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

    /// <summary>The connected playback devices, read while the mixer is open.</summary>
    public ObservableCollection<AudioOutputOption> Outputs { get; } = new();

    /// <summary>The device sound goes to, or null when unknown.</summary>
    public AudioOutputOption? CurrentOutput
    {
        get => _currentOutput;
        private set => SetProperty(ref _currentOutput, value);
    }

    /// <summary>Whether there is a device to switch to.</summary>
    public bool HasOutputChoice => Outputs.Count > 1;

    /// <summary>Whether the list of devices is unfolded. Not remembered: picking one folds it again.</summary>
    public bool IsOutputListOpen
    {
        get => _isOutputListOpen;
        private set => SetProperty(ref _isOutputListOpen, value);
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

            // Follow the pointer at once; what the device made of it comes with the answer.
            _percent = percent;
            OnPropertyChanged();
            Glyph = GetGlyph(percent, IsMuted);
            SendLevel(percent);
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

    /// <summary>Call after a volume key: shows the flyout with the volume that is the result of it.</summary>
    /// <param name="state">The volume after the key, or null when it could not be read.</param>
    public void OnVolumeKeyHandled(VolumeState? state)
    {
        _volumeChanges++;
        Apply(state);
        TryShow();
    }

    /// <summary>Shows the flyout with the mixer open, or hides it if that is what is showing. For the tray menu.</summary>
    public async Task ToggleMixerFlyoutAsync()
    {
        if (IsVisible && IsMixerOpen)
        {
            Hide();
            return;
        }

        Apply(await _volume.GetStateAsync());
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
    public async void Refresh()
    {
        if (_isReadingVolume || _isSendingLevel)
        {
            return;
        }

        _isReadingVolume = true;
        var changes = _volumeChanges;
        var state = await _volume.GetStateAsync();
        _isReadingVolume = false;
        if (changes == _volumeChanges)
        {
            // Otherwise it was read before the user changed it.
            Apply(state);
        }
    }

    /// <summary>
    /// Sends the level the bar is dragged to. While one is under way only the newest is kept, so
    /// that a slow device does not have to work through every position in between.
    /// </summary>
    private async void SendLevel(int percent)
    {
        _volumeChanges++;
        _nextLevel = percent;
        if (_isSendingLevel)
        {
            return;
        }

        _isSendingLevel = true;
        try
        {
            while (_nextLevel is { } next)
            {
                _nextLevel = null;
                var state = await _volume.SetLevelAsync(next / 100.0);
                if (_nextLevel is null)
                {
                    // Some devices only have a few steps, and a device can be gone: show what it really has.
                    Apply(state);
                }
            }
        }
        finally
        {
            _isSendingLevel = false;
        }
    }

    private void Apply(VolumeState? state)
    {
        if (state is not { } current)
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
    /// Re-reads the apps in the mixer and the playback devices, while the mixer is open. Slower than <see cref="Refresh"/>, so the
    /// window calls it less often.
    /// </summary>
    public void RefreshMixer() => ReadMixer(TimeSpan.Zero);

    private async void ReadMixer(TimeSpan patience)
    {
        if (_mixer is null || !IsMixerOpen || _isReading)
        {
            return;
        }

        _isReading = true;
        var changes = _changes;
        var reading = ReadAsync(_mixer, _outputs);
        if (patience > TimeSpan.Zero)
        {
            Task.WaitAny([reading], patience);
        }

        var (apps, outputs) = await reading;
        if (changes != _changes)
        {
            // Read before the user moved a slider or closed the mixer; the next one has it right.
            return;
        }

        _isReading = false;
        ShowOutputs(outputs);
        ShowApps(_mixer, apps);
    }

    private static async Task<(IReadOnlyList<AppVolume> Apps, IReadOnlyList<AudioOutput> Outputs)> ReadAsync(
        IAudioMixerService mixer,
        IAudioOutputService? outputs)
    {
        var devices = outputs?.GetOutputsAsync();
        var apps = await mixer.GetAppsAsync().ConfigureAwait(false);
        return (apps, devices is null ? [] : await devices.ConfigureAwait(false));
    }

    /// <summary>Makes a read that is still under way count for nothing, and lets a new one start.</summary>
    private void DropReading()
    {
        _changes++;
        _isReading = false;
    }

    private void ShowApps(IAudioMixerService mixer, IReadOnlyList<AppVolume> current)
    {
        var apps = current.ToDictionary(app => app.Id);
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

        // What is new goes to the end, so no app moves under the pointer; only the system sounds make
        // way, to stay last. On opening, everything is new: apps that are playing come first.
        foreach (var app in apps.Values
            .OrderBy(app => app.IsSystemSounds)
            .ThenByDescending(app => app.IsPlaying)
            .ThenBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new AppVolumeViewModel(mixer, app, NameOf(app), DropReading);
            Apps.Insert(Apps.Count > 0 && Apps[^1].IsSystemSounds ? Apps.Count - 1 : Apps.Count, row);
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
            IsOutputListOpen = false;

            // A fresh list, so that what is playing now comes first.
            StartMixer();
        }
    }

    protected override void OnHidden() => StopMixer();

    protected override void OnDisposed() => StopMixer();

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
        IsOutputListOpen = false;
        if (!IsMixerOpen)
        {
            Apps.Clear();
            StopMixer();
        }
        else if (IsVisible)
        {
            StartMixer();
        }
    }

    private void StartMixer()
    {
        Apps.Clear();
        IsMixerEmpty = false;
        DropReading();
        ReadMixer(OpeningPatience);
    }

    private void StopMixer()
    {
        DropReading();
        _mixer?.Release();
    }

    private void ShowOutputs(IReadOnlyList<AudioOutput> outputs)
    {
        if (outputs.Select(output => output.Id).SequenceEqual(Outputs.Select(option => option.Id)))
        {
            for (var i = 0; i < outputs.Count; i++)
            {
                Outputs[i].Update(outputs[i]);
            }
        }
        else
        {
            // A device came or went.
            Outputs.Clear();
            foreach (var output in outputs)
            {
                Outputs.Add(new AudioOutputOption(output, SelectOutput));
            }

            OnPropertyChanged(nameof(HasOutputChoice));
        }

        CurrentOutput = Outputs.FirstOrDefault(option => option.IsDefault);
        if (!HasOutputChoice)
        {
            IsOutputListOpen = false;
        }
    }

    private async void SelectOutput(string id)
    {
        if (_outputs is null || id == CurrentOutput?.Id)
        {
            IsOutputListOpen = false;
            return;
        }

        DropReading();
        var switched = await _outputs.SetDefaultAsync(id);

        // Each device has its own level, and its own apps. After a refusal the device may be gone.
        _volumeChanges++;
        _isReadingVolume = false;
        Refresh();
        DropReading();
        RefreshMixer();
        if (switched)
        {
            IsOutputListOpen = false;
        }
    }

    private async void ToggleMute()
    {
        _volumeChanges++;
        Apply(await _volume.ToggleMuteAsync());
    }

    private static string NameOf(AppVolume app) =>
        app.IsSystemSounds ? Localizer.Instance.Get("Mixer_SystemSounds")
        : app.Name.Length > 0 ? app.Name
        : Localizer.Instance.Get("Mixer_UnknownApp");
}
