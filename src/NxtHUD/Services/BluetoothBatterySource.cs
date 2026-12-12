using System.Windows.Threading;
using NxtHUD.Core.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace NxtHUD.Services;

/// <summary>
/// Reads the battery levels Windows keeps for connected Bluetooth devices, about once a minute on
/// a worker thread, while something wants them.
/// </summary>
/// <remarks>
/// Lists the connected Bluetooth and Bluetooth LE devices, then reads the battery property from
/// the device nodes in each one's container (for headsets it sits on the hands-free node, for LE
/// devices on the device node). Nothing is sent to the devices: Windows already polls them.
/// </remarks>
internal sealed class BluetoothBatterySource : IBluetoothBatterySource, IDisposable
{
    private const string ContainerIdProperty = "System.Devices.Aep.ContainerId";
    private const string CategoryProperty = "System.Devices.Aep.Category";
    private const string InstanceIdProperty = "System.Devices.DeviceInstanceId";

    private static readonly TimeSpan FirstRead = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(60);

    private static readonly string[] Selectors =
    [
        BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
        BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
    ];

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _reading;
    private bool _loggedFailure;
    private IReadOnlyList<BluetoothBatteryDevice> _devices = [];
    private string _logged = string.Empty;

    /// <param name="dispatcher">UI thread dispatcher; <see cref="Changed"/> is raised there.</param>
    public BluetoothBatterySource(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<BluetoothBatteryDevice> Devices => _devices;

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
        }

        Publish([]);
    }

    /// <summary>Reads again soon, for example when the settings page opens.</summary>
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

        IReadOnlyList<BluetoothBatteryDevice>? devices = null;
        try
        {
            devices = Read();
            LogDevices(devices);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
        {
            // No Bluetooth radio, or the Bluetooth service is off: keep the last list cleared.
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Log.Error("Reading Bluetooth battery levels failed.", ex);
            }

            devices = [];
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
                Publish(devices);
            }
        });
    }

    private static List<BluetoothBatteryDevice> Read()
    {
        var found = new Dictionary<string, BluetoothBatteryDevice>(StringComparer.Ordinal);
        foreach (var selector in Selectors)
        {
            var endpoints = Wait(DeviceInformation.FindAllAsync(selector, [ContainerIdProperty, CategoryProperty]));
            foreach (var endpoint in endpoints)
            {
                var address = BluetoothBattery.AddressFromEndpointId(endpoint.Id);
                if (address is null || found.ContainsKey(address)
                    || !endpoint.Properties.TryGetValue(ContainerIdProperty, out var container) || container is not Guid containerId)
                {
                    continue;
                }

                if (ReadBattery(containerId) is { } percent)
                {
                    var name = string.IsNullOrWhiteSpace(endpoint.Name) ? address : endpoint.Name.Trim();
                    var categories = endpoint.Properties.TryGetValue(CategoryProperty, out var category) ? category as string[] : null;
                    found[address] = new BluetoothBatteryDevice(address, name, percent, BluetoothBattery.KindFromCategory(categories));
                }
            }
        }

        return found.Values.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(device => device.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>The battery level on any device node in the container, or null when none has one.</summary>
    private static int? ReadBattery(Guid containerId)
    {
        var nodes = Wait(DeviceInformation.FindAllAsync(
            $"System.Devices.ContainerId:=\"{{{containerId}}}\"",
            [BluetoothBattery.BatteryProperty, InstanceIdProperty],
            DeviceInformationKind.Device));

        foreach (var node in nodes)
        {
            if (node.Properties.TryGetValue(BluetoothBattery.BatteryProperty, out var value) && BluetoothBattery.ToPercent(value) is { } percent)
            {
                return percent;
            }
        }

        return null;
    }

    private static T Wait<T>(Windows.Foundation.IAsyncOperation<T> operation) =>
        operation.AsTask().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();

    /// <summary>Logs the devices when the set of connected ones changes, not every reading.</summary>
    private void LogDevices(IReadOnlyList<BluetoothBatteryDevice> devices)
    {
        var key = string.Join(", ", devices.Select(device => device.Name));
        if (key == _logged)
        {
            return;
        }

        _logged = key;
        Log.Info(devices.Count == 0
            ? "Bluetooth battery: no connected device reports a battery level."
            : "Bluetooth battery: " + string.Join(", ", devices.Select(device => $"{device.Name} {device.Percent}%")) + ".");
    }

    private void Publish(IReadOnlyList<BluetoothBatteryDevice> devices)
    {
        if (_devices.SequenceEqual(devices))
        {
            return;
        }

        _devices = devices;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
