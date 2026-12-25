using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Devices;

namespace NxtHUD.Core.ViewModels;

/// <summary>One connected Bluetooth device in the settings list, with a box to show or hide it.</summary>
public sealed class BluetoothDeviceOption : ObservableObject
{
    private readonly Action<string, bool> _setShown;
    private bool _isShown;

    /// <param name="device">The device and its battery level.</param>
    /// <param name="isShown">Whether it is shown in the stats panel and warned about.</param>
    /// <param name="setShown">Saves a change of <see cref="IsShown"/>.</param>
    public BluetoothDeviceOption(
        BluetoothBatteryDevice device,
        bool isShown,
        Action<string, bool> setShown)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(setShown);

        Id = device.Id;
        Name = device.Name;
        Percent = device.Percent;
        _isShown = isShown;
        _setShown = setShown;
    }

    public string Id { get; }

    public string Name { get; }

    public int Percent { get; }

    /// <summary>For example "80%".</summary>
    public string PercentText => $"{Percent}%";

    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (SetProperty(ref _isShown, value))
            {
                _setShown(Id, value);
            }
        }
    }
}
