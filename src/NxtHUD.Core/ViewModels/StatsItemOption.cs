using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>One row of the "figures to show" list: a figure or a Bluetooth device, and where it goes.</summary>
public sealed class StatsItemOption : ObservableObject
{
    private readonly Action<string, StatsPlace> _setPlace;
    private string _name;
    private StatsPlace _place;

    /// <param name="key">What the row is about (see <see cref="Stats.StatsPlacement"/>).</param>
    /// <param name="name">What the user reads.</param>
    /// <param name="isDevice">True for a single Bluetooth device, listed under all of them.</param>
    /// <param name="place">Where it goes now.</param>
    /// <param name="setPlace">Saves a change.</param>
    public StatsItemOption(string key, string name, bool isDevice, StatsPlace place, Action<string, StatsPlace> setPlace)
    {
        ArgumentNullException.ThrowIfNull(setPlace);
        Key = key;
        _name = name;
        IsDevice = isDevice;
        _place = place;
        _setPlace = setPlace;
    }

    public string Key { get; }

    public bool IsDevice { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    public StatsPlace Place => _place;

    // One property per radio button. A button that is switched off needs no saving: the one
    // that was switched on in its place does that.

    public bool IsOff
    {
        get => _place == StatsPlace.Off;
        set => Pick(value, StatsPlace.Off);
    }

    public bool IsOnFirstLine
    {
        get => _place == StatsPlace.FirstLine;
        set => Pick(value, StatsPlace.FirstLine);
    }

    public bool IsOnSecondLine
    {
        get => _place == StatsPlace.SecondLine;
        set => Pick(value, StatsPlace.SecondLine);
    }

    /// <summary>Shows what the settings say, without saving it again.</summary>
    internal void Refresh(string name, StatsPlace place)
    {
        Name = name;
        if (place == _place)
        {
            return;
        }

        _place = place;
        OnPropertyChanged(nameof(Place));
        OnPropertyChanged(nameof(IsOff));
        OnPropertyChanged(nameof(IsOnFirstLine));
        OnPropertyChanged(nameof(IsOnSecondLine));
    }

    private void Pick(bool isChecked, StatsPlace place)
    {
        if (isChecked && place != _place)
        {
            Refresh(_name, place);
            _setPlace(Key, place);
        }
    }
}
