using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>One connected Bluetooth device in the settings list, with a box to show or hide it and the stats line it goes on.</summary>
public sealed class BluetoothDeviceOption : ObservableObject
{
    private readonly Action<string, bool> _setShown;
    private readonly Action<string, StatsBatteryLine>? _setLine;
    private bool _isShown;
    private StatsBatteryLine _line;

    /// <param name="device">The device and its battery level.</param>
    /// <param name="isShown">Whether it is shown in the stats panel and warned about.</param>
    /// <param name="setShown">Saves a change of <see cref="IsShown"/>.</param>
    /// <param name="line">The stats line it goes on.</param>
    /// <param name="setLine">Saves a change of <see cref="Line"/>.</param>
    public BluetoothDeviceOption(
        BluetoothBatteryDevice device,
        bool isShown,
        Action<string, bool> setShown,
        StatsBatteryLine line = StatsBatteryLine.FirstLine,
        Action<string, StatsBatteryLine>? setLine = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(setShown);

        Id = device.Id;
        Name = device.Name;
        Percent = device.Percent;
        _isShown = isShown;
        _setShown = setShown;
        _line = line;
        _setLine = setLine;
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

    /// <summary>The line of the stats panel this device's battery goes on.</summary>
    public StatsBatteryLine Line
    {
        get => _line;
        set
        {
            if (SetProperty(ref _line, value))
            {
                _setLine?.Invoke(Id, value);
            }
        }
    }
}
