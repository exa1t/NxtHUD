using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// A choice of device in the volume mixer: the one in use, which unfolds into the list of all of
/// them. There is one for where sound goes and one for the microphone.
/// </summary>
public sealed class AudioDeviceChoice : ObservableObject
{
    private readonly IAudioDeviceService _service;
    private readonly Action _switched;

    private bool _isListOpen;
    private AudioDeviceOption? _current;

    /// <param name="service">Changes the device.</param>
    /// <param name="switched">Called after every attempt to change it: what was read before is out of date.</param>
    internal AudioDeviceChoice(IAudioDeviceService service, Action switched)
    {
        _service = service;
        _switched = switched;
        ToggleListCommand = new RelayCommand(() => IsListOpen = !IsListOpen);
    }

    /// <summary>Unfolds or folds the list.</summary>
    public IRelayCommand ToggleListCommand { get; }

    /// <summary>The connected devices, read while the mixer is open.</summary>
    public ObservableCollection<AudioDeviceOption> Options { get; } = new();

    /// <summary>The device in use, or null when unknown.</summary>
    public AudioDeviceOption? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    /// <summary>Whether there is a device at all.</summary>
    public bool HasDevice => Options.Count > 0;

    /// <summary>Whether there is a device to switch to.</summary>
    public bool HasChoice => Options.Count > 1;

    /// <summary>Whether the list is unfolded. Not remembered: picking a device folds it again.</summary>
    public bool IsListOpen
    {
        get => _isListOpen;
        internal set => SetProperty(ref _isListOpen, value);
    }

    internal Task<IReadOnlyList<AudioDevice>> ReadAsync() => _service.GetDevicesAsync();

    internal void Show(IReadOnlyList<AudioDevice> devices)
    {
        if (devices.Select(device => device.Id).SequenceEqual(Options.Select(option => option.Id)))
        {
            for (var i = 0; i < devices.Count; i++)
            {
                Options[i].Update(devices[i]);
            }
        }
        else
        {
            // A device came or went.
            Options.Clear();
            foreach (var device in devices)
            {
                Options.Add(new AudioDeviceOption(device, Select));
            }

            OnPropertyChanged(nameof(HasDevice));
            OnPropertyChanged(nameof(HasChoice));
        }

        Current = Options.FirstOrDefault(option => option.IsDefault);
        if (!HasChoice)
        {
            IsListOpen = false;
        }
    }

    private async void Select(string id)
    {
        if (id == Current?.Id)
        {
            IsListOpen = false;
            return;
        }

        var switched = await _service.SetDefaultAsync(id);
        _switched();
        if (switched)
        {
            IsListOpen = false;
        }
    }
}
