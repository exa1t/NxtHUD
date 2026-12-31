using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;

namespace NxtHUD.Core.ViewModels;

/// <summary>One device in an <see cref="AudioDeviceChoice"/>.</summary>
public sealed class AudioDeviceOption : ObservableObject
{
    // Segoe Fluent Icons / Segoe MDL2 Assets.
    public const string SpeakersGlyph = "\uE7F5";
    public const string HeadphonesGlyph = "\uE7F6";
    public const string HeadsetGlyph = "\uE95B";
    public const string DisplayGlyph = "\uE7F4";
    public const string MicrophoneGlyph = "\uE720";

    private string _name;
    private bool _isDefault;

    /// <param name="device">The device.</param>
    /// <param name="select">Called with its id when the user picks it.</param>
    public AudioDeviceOption(AudioDevice device, Action<string> select)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(select);

        Id = device.Id;
        Glyph = GetGlyph(device.Kind);
        _name = device.Name;
        _isDefault = device.IsDefault;
        SelectCommand = new RelayCommand(() => select(Id));
    }

    public string Id { get; }

    public string Glyph { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>Whether it is the one in use.</summary>
    public bool IsDefault
    {
        get => _isDefault;
        private set => SetProperty(ref _isDefault, value);
    }

    public IRelayCommand SelectCommand { get; }

    internal void Update(AudioDevice device)
    {
        Name = device.Name;
        IsDefault = device.IsDefault;
    }

    internal static string GetGlyph(AudioDeviceKind kind) => kind switch
    {
        AudioDeviceKind.Headphones => HeadphonesGlyph,
        AudioDeviceKind.Headset => HeadsetGlyph,
        AudioDeviceKind.Display => DisplayGlyph,
        AudioDeviceKind.Microphone => MicrophoneGlyph,
        _ => SpeakersGlyph,
    };
}
