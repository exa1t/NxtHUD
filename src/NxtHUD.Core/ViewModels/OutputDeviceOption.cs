using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Audio;

namespace NxtHUD.Core.ViewModels;

/// <summary>One playback device in the settings, with a box for whether the shortcut switches to it.</summary>
public sealed class OutputDeviceOption : ObservableObject
{
    private readonly Action<string, bool> _setIncluded;
    private bool _isIncluded;

    internal OutputDeviceOption(AudioDevice device, bool isIncluded, Action<string, bool> setIncluded)
    {
        Id = device.Id;
        Name = device.Name;
        _isIncluded = isIncluded;
        _setIncluded = setIncluded;
    }

    public string Id { get; }

    public string Name { get; }

    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (SetProperty(ref _isIncluded, value))
            {
                _setIncluded(Id, value);
            }
        }
    }
}
