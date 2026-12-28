using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;

namespace NxtHUD.Core.ViewModels;

/// <summary>One playback device in the volume flyout's list of outputs.</summary>
public sealed class AudioOutputOption : ObservableObject
{
    // Segoe Fluent Icons / Segoe MDL2 Assets.
    public const string SpeakersGlyph = "\uE7F5";
    public const string HeadphonesGlyph = "\uE7F6";
    public const string HeadsetGlyph = "\uE95B";
    public const string DisplayGlyph = "\uE7F4";

    private string _name;
    private bool _isDefault;

    /// <param name="output">The device.</param>
    /// <param name="select">Called with its id when the user picks it.</param>
    public AudioOutputOption(AudioOutput output, Action<string> select)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(select);

        Id = output.Id;
        Glyph = GetGlyph(output.Kind);
        _name = output.Name;
        _isDefault = output.IsDefault;
        SelectCommand = new RelayCommand(() => select(Id));
    }

    public string Id { get; }

    public string Glyph { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>Whether sound goes to this device now.</summary>
    public bool IsDefault
    {
        get => _isDefault;
        private set => SetProperty(ref _isDefault, value);
    }

    public IRelayCommand SelectCommand { get; }

    internal void Update(AudioOutput output)
    {
        Name = output.Name;
        IsDefault = output.IsDefault;
    }

    private static string GetGlyph(AudioOutputKind kind) => kind switch
    {
        AudioOutputKind.Headphones => HeadphonesGlyph,
        AudioOutputKind.Headset => HeadsetGlyph,
        AudioOutputKind.Display => DisplayGlyph,
        _ => SpeakersGlyph,
    };
}
