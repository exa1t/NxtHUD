using System.Windows.Threading;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;

namespace NxtHUD.Services.MouseBattery;

/// <summary>
/// Watches the battery of a supported wireless mouse on a worker thread while something wants it:
/// the brand chosen in settings, or on Automatic the first brand that answers. Looks every few
/// seconds, so a mouse that is switched off leaves soon.
/// </summary>
/// <remarks>
/// Each reader only sends the read-only battery request the maker's own software also sends.
/// Only receivers are asked at every look; the readers ask the mouse itself no more often than
/// <see cref="LevelInterval"/>, to spare its battery. Without any supported receiver a look costs
/// one HID device lookup per brand.
/// </remarks>
internal sealed class MouseBatterySource : IMouseBatterySource, IDisposable
{
    private static readonly TimeSpan FirstRead = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(3);

    /// <summary>How often a mouse that has to answer over the air is asked for its level.</summary>
    internal static readonly TimeSpan LevelInterval = TimeSpan.FromSeconds(20);

    private readonly Dispatcher _dispatcher;
    private readonly Func<MouseBrand> _brand;
    private readonly IMouseBatteryReader[] _readers =
    [
        new YichipBatteryReader(),
        new AtkBatteryReader(),
        new RazerBatteryReader(),
    ];

    private readonly object _gate = new();
    private readonly HashSet<MouseBrand> _loggedFailure = new();
    private readonly Dictionary<MouseBrand, SleepingMouseLevel> _sleeping = new()
    {
        [MouseBrand.Atk] = new(),
        [MouseBrand.Yichip] = new(),
    };
    private Timer? _timer;
    private bool _reading;
    private int? _percent;
    private bool _isCharging;
    private string? _loggedDevice;

    /// <param name="dispatcher">UI thread dispatcher; <see cref="Changed"/> is raised there.</param>
    /// <param name="brand">Reads the brand chosen in settings.</param>
    public MouseBatterySource(Dispatcher dispatcher, Func<MouseBrand> brand)
    {
        _dispatcher = dispatcher;
        _brand = brand;
    }

    public event EventHandler? Changed;

    public int? Percent => _percent;

    public bool IsCharging => _isCharging;

    /// <summary>The mouse that answered last, to tell mice apart; null before one did.</summary>
    public string? Device { get; private set; }

    public void SetActive(bool active)
    {
        lock (_gate)
        {
            if (active == (_timer is not null))
            {
                return;
            }

            if (active)
            {
                _timer = new Timer(_ => ReadOnce(), null, FirstRead, ReadInterval);
                return;
            }

            _timer?.Dispose();
            _timer = null;
            foreach (var level in _sleeping.Values)
            {
                level.Clear();
            }
        }

        Publish(null, false);
    }

    /// <summary>Reads again soon, for example after the brand setting changed.</summary>
    public void ReadSoon()
    {
        lock (_gate)
        {
            _timer?.Change(TimeSpan.FromMilliseconds(200), ReadInterval);
        }
    }

    public void Dispose() => SetActive(false);

    private void ReadOnce()
    {
        lock (_gate)
        {
            if (_reading || _timer is null)
            {
                return;
            }

            _reading = true;
        }

        int? percent = null;
        var charging = false;
        string? device = null;
        int? asleep = null;
        try
        {
            var brand = _brand();
            foreach (var reader in _readers)
            {
                if (brand != MouseBrand.Automatic && reader.Brand != brand)
                {
                    continue;
                }

                var reading = TryRead(reader);
                if (_sleeping.TryGetValue(reader.Brand, out var sleeping))
                {
                    int? held;
                    lock (_gate)
                    {
                        held = sleeping.Update(reading is not null, reading?.Percent, TimeSpan.FromMilliseconds(Environment.TickCount64), reading?.Away == true);
                    }

                    if (reading is { Percent: null } or { Away: true })
                    {
                        // Asleep or off: keep its level for a moment unless another mouse answers,
                        // and log only once it is gone.
                        asleep ??= held;
                        if (held is null)
                        {
                            LogDevice(reading with { Percent = null });
                        }

                        continue;
                    }
                }

                if (reading is null)
                {
                    continue;
                }

                LogDevice(reading);
                if (reading.Percent is not null)
                {
                    percent = reading.Percent;
                    charging = reading.IsCharging;
                    device = reading.Device;
                    break;
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _reading = false;
            }
        }

        _dispatcher.InvokeAsync(() =>
        {
            if (_timer is not null)
            {
                Device = device ?? Device;
                Publish(percent ?? asleep, charging);
            }
        });
    }

    private MouseReading? TryRead(IMouseBatteryReader reader)
    {
        try
        {
            return reader.Read();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            if (_loggedFailure.Add(reader.Brand))
            {
                Log.Error($"Reading the {reader.Brand} mouse battery failed.", ex);
            }

            return null;
        }
    }

    /// <summary>Logs a device when it is first found and when it starts or stops answering or charging, not every reading.</summary>
    private void LogDevice(MouseReading reading)
    {
        var key = reading.Device + (reading.Percent is null ? ":silent" : reading.IsCharging ? ":charging" : ":answering");
        if (key == _loggedDevice)
        {
            return;
        }

        _loggedDevice = key;
        Log.Info(reading.Percent is { } percent
            ? $"Mouse battery: reading {reading.Device}; battery {percent}%{(reading.IsCharging ? ", charging" : string.Empty)}."
            : $"Mouse battery: found {reading.Device}, but the mouse does not report a battery level (off, asleep or not supported).");
    }

    private void Publish(int? percent, bool isCharging)
    {
        if (_percent == percent && _isCharging == isCharging)
        {
            return;
        }

        _percent = percent;
        _isCharging = isCharging;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
