using System.IO;
using System.Windows.Threading;
using NxtHUD.Core.Devices;
using NxtHUD.Services.MouseBattery;

namespace NxtHUD.Services;

/// <summary>
/// Watches the batteries that are read anyway, to learn how long each lasts, and keeps what was
/// learned in a file next to the settings. It never leaves the PC.
/// </summary>
internal sealed class BatteryUseService : IBatteryTimes, IDisposable
{
    private static readonly TimeSpan LookInterval = TimeSpan.FromMinutes(1);

    /// <summary>How often to write what was learned: losing a few minutes of it does no harm.</summary>
    private const int LooksPerSave = 5;

    /// <summary>In front of the names of mice read through a receiver, which have no address.</summary>
    private const string MousePrefix = "MOUSE:";

    private readonly BatteryUse _use = new();
    private readonly string _path;
    private readonly MouseBatterySource _mouse;
    private readonly BluetoothBatterySource _bluetooth;
    private readonly DispatcherTimer _timer;
    private int _looks;
    private bool _saveFailed;

    public BatteryUseService(string path, MouseBatterySource mouse, BluetoothBatterySource bluetooth, Dispatcher dispatcher)
    {
        _path = path;
        _mouse = mouse;
        _bluetooth = bluetooth;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = LookInterval };
    }

    public TimeSpan? MouseTimeLeft => _mouse.Device is { } device ? _use.TimeLeft(MousePrefix + device) : null;

    public TimeSpan? TimeLeft(string bluetoothId) => _use.TimeLeft(bluetoothId);

    public void Start()
    {
        try
        {
            if (File.Exists(_path) && !_use.Load(File.ReadAllText(_path)))
            {
                Log.Info("What was learned about the batteries could not be read; starting afresh.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Reading what was learned about the batteries failed.", ex);
        }

        _mouse.Changed += OnChanged;
        _bluetooth.Changed += OnChanged;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        _mouse.Changed -= OnChanged;
        _bluetooth.Changed -= OnChanged;
        Save();
    }

    private void OnChanged(object? sender, EventArgs e) => Look();

    private void OnTick(object? sender, EventArgs e)
    {
        Look();
        if (++_looks % LooksPerSave == 0)
        {
            Save();
        }
    }

    private void Look()
    {
        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (_mouse is { Device: { } device, Percent: { } percent })
        {
            _use.Observe(MousePrefix + device, percent, _mouse.IsCharging, now);
        }

        foreach (var bluetooth in _bluetooth.Devices)
        {
            // Windows does not say whether a Bluetooth device is charging; its level going up does.
            _use.Observe(bluetooth.Id, bluetooth.Percent, isCharging: false, now);
        }
    }

    private void Save()
    {
        if (!_use.HasChanges)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", _use.Save());
            File.Move(_path + ".tmp", _path, overwrite: true);
            _saveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailed)
            {
                _saveFailed = true;
                Log.Error("Saving what was learned about the batteries failed.", ex);
            }
        }
    }
}
