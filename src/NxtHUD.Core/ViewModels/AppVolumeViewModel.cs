using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;

namespace NxtHUD.Core.ViewModels;

/// <summary>One row of the volume mixer: an app with its level and mute button.</summary>
public sealed class AppVolumeViewModel : ObservableObject
{
    private readonly IAudioMixerService _mixer;
    private string _name;
    private int _percent;
    private bool _isMuted;

    public AppVolumeViewModel(IAudioMixerService mixer, AppVolume app, string name)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        ArgumentNullException.ThrowIfNull(app);

        _mixer = mixer;
        _name = name;
        Id = app.Id;
        ExecutablePath = app.ExecutablePath;
        IsSystemSounds = app.IsSystemSounds;
        _percent = VolumeFlyoutViewModel.ToPercent(app.Level);
        _isMuted = app.IsMuted;
        ToggleMuteCommand = new RelayCommand(() => SetMuted(!IsMuted));
    }

    public string Id { get; }

    public string? ExecutablePath { get; }

    public bool IsSystemSounds { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>The level as a whole percentage. Setting it changes the app's volume, and unmutes it.</summary>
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

            if (_mixer.SetLevel(Id, percent / 100.0))
            {
                Show(percent, _isMuted);
                if (_isMuted && percent > 0)
                {
                    SetMuted(false);
                }
            }
            else
            {
                // Put the slider back to what the app really has.
                OnPropertyChanged();
            }
        }
    }

    public bool IsMuted => _isMuted;

    /// <summary>The speaker icon for the level and mute state.</summary>
    public string Glyph => VolumeFlyoutViewModel.GetGlyph(_percent, _isMuted);

    public IRelayCommand ToggleMuteCommand { get; }

    /// <summary>Takes over what the app has now, without writing it back.</summary>
    internal void Update(AppVolume app, string name)
    {
        Name = name;
        Show(VolumeFlyoutViewModel.ToPercent(app.Level), app.IsMuted);
    }

    private void SetMuted(bool muted)
    {
        if (_mixer.SetMuted(Id, muted))
        {
            Show(_percent, muted);
        }
    }

    private void Show(int percent, bool isMuted)
    {
        if (percent == _percent && isMuted == _isMuted)
        {
            return;
        }

        var percentChanged = percent != _percent;
        var mutedChanged = isMuted != _isMuted;
        _percent = percent;
        _isMuted = isMuted;
        if (percentChanged)
        {
            OnPropertyChanged(nameof(Percent));
        }

        if (mutedChanged)
        {
            OnPropertyChanged(nameof(IsMuted));
        }

        OnPropertyChanged(nameof(Glyph));
    }
}
