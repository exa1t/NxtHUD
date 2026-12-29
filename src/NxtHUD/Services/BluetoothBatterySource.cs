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
/// Device watchers on the same lists trigger a read as soon as a device connects or disconnects,
/// so a device that goes away leaves the taskbar within a second or two instead of a minute.
/// Some headphones stay on those lists after they are switched off, so the device nodes of each
/// shown device are watched as well: they leave the moment it does.
/// Right after connecting, Windows still gives the level from last time; see
/// <see cref="BluetoothBatterySettling"/>.
/// </remarks>
internal sealed class BluetoothBatterySource : IBluetoothBatterySource, IDisposable
{
    private const string ContainerIdProperty = "System.Devices.Aep.ContainerId";
    private const string CategoryProperty = "System.Devices.Aep.Category";
    private const string InstanceIdProperty = "System.Devices.DeviceInstanceId";
    private const string PresentProperty = "System.Devices.Present";

    private static readonly TimeSpan FirstRead = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan AfterConnectionChange = TimeSpan.FromSeconds(1);

    /// <summary>How often to read while a device that just connected may still report its real level.</summary>
    private static readonly TimeSpan AfterArrival = TimeSpan.FromSeconds(3);

    private static readonly string[] Selectors =
    [
        BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
        BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
    ];

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private Timer? _timer;
    private readonly List<DeviceWatcher> _watchers = [];
    private readonly Dictionary<Guid, DeviceWatcher> _nodeWatchers = [];
    private BluetoothBatterySettling _settling = new();
    private bool _readPending;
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
                StartWatchers();
                return;
            }

            StopWatchers();
            _timer?.Dispose();
            _timer = null;
            _settling = new BluetoothBatterySettling();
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

    /// <summary>Watches the connected-device lists; must hold <see cref="_gate"/>.</summary>
    private void StartWatchers()
    {
        foreach (var selector in Selectors)
        {
            try
            {
                var watcher = DeviceInformation.CreateWatcher(selector, [ContainerIdProperty], DeviceInformationKind.AssociationEndpoint);
                var started = false;
                watcher.EnumerationCompleted += (_, _) => started = true;

                // The first pass lists what is already connected; after it, each add or removal is a change.
                watcher.Added += (_, _) => { if (started) OnConnectionChanged(); };
                watcher.Removed += (_, _) => { if (started) OnConnectionChanged(); };
                watcher.Updated += (_, _) => { }; // Windows only reports changes to watchers that listen for all three.
                watcher.Start();
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
            {
                // No Bluetooth: the minute-by-minute reading still runs.
                Log.Error("Watching Bluetooth connections failed.", ex);
            }
        }
    }

    /// <summary>Stops the watchers; must hold <see cref="_gate"/>.</summary>
    private void StopWatchers()
    {
        foreach (var watcher in _watchers)
        {
            Stop(watcher);
        }

        _watchers.Clear();
        WatchNodes([]);
        _readPending = false;
    }

    /// <summary>
    /// Watches the present device nodes of each container in <paramref name="containers"/>, and
    /// stops watching the others; must hold <see cref="_gate"/>.
    /// </summary>
    private void WatchNodes(IReadOnlyCollection<Guid> containers)
    {
        foreach (var gone in _nodeWatchers.Keys.Where(id => !containers.Contains(id)).ToList())
        {
            Stop(_nodeWatchers[gone]);
            _nodeWatchers.Remove(gone);
        }

        foreach (var containerId in containers.Where(id => !_nodeWatchers.ContainsKey(id)))
        {
            try
            {
                var watcher = DeviceInformation.CreateWatcher(
                    $"System.Devices.ContainerId:=\"{{{containerId}}}\" AND {PresentProperty}:=System.StructuredQueryType.Boolean#True",
                    [],
                    DeviceInformationKind.Device);
                var started = false;
                watcher.EnumerationCompleted += (_, _) => started = true;
                watcher.Added += (_, _) => { };
                watcher.Removed += (_, _) => { if (started) OnConnectionChanged(); };
                watcher.Updated += (_, _) => { };
                watcher.Start();
                _nodeWatchers[containerId] = watcher;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The minute-by-minute reading still notices the device leave.
                Log.Error("Watching a Bluetooth device failed.", ex);
                break;
            }
        }
    }

    private static void Stop(DeviceWatcher watcher)
    {
        try
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Already stopping.
        }
    }

    /// <summary>A device connected or disconnected: read again shortly, once for a burst of changes.</summary>
    private void OnConnectionChanged()
    {
        lock (_gate)
        {
            if (_timer is null || _readPending)
            {
                return;
            }

            _readPending = true;
            _timer.Change(AfterConnectionChange, ReadInterval);
        }
    }

    private void ReadOnce()
    {
        BluetoothBatterySettling settling;
        lock (_gate)
        {
            if (_reading || _timer is null)
            {
                return;
            }

            _reading = true;
            _readPending = false;
            settling = _settling;
        }

        IReadOnlyList<BluetoothBatteryDevice>? devices = null;
        IReadOnlyCollection<Guid> containers = [];
        try
        {
            (var read, containers) = Read();
            devices = settling.Update(read, TimeSpan.FromMilliseconds(Environment.TickCount64));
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
                if (_timer is not null)
                {
                    WatchNodes(containers);
                }

                // A device came or went while reading: read once more to catch it.
                if (_readPending)
                {
                    _timer?.Change(AfterConnectionChange, ReadInterval);
                }
                else if (settling.ReadOften)
                {
                    _timer?.Change(AfterArrival, ReadInterval);
                }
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

    /// <summary>The connected devices with a battery level, and the containers they are in.</summary>
    private static (List<BluetoothBatteryDevice> Devices, HashSet<Guid> Containers) Read()
    {
        var found = new Dictionary<string, BluetoothBatteryDevice>(StringComparer.Ordinal);
        var containers = new HashSet<Guid>();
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
                    containers.Add(containerId);
                }
            }
        }

        var devices = found.Values.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(device => device.Id, StringComparer.Ordinal).ToList();
        return (devices, containers);
    }

    /// <summary>
    /// The battery level on any present device node in the container, or null when none has one.
    /// </summary>
    /// <remarks>
    /// The connected list can go stale: after standby, with the Bluetooth Support Service stopped,
    /// it kept a pair of headphones "connected" for hours after they were switched off. Their
    /// device nodes did leave, so a battery only counts on a node that is still present.
    /// </remarks>
    private static int? ReadBattery(Guid containerId)
    {
        var nodes = Wait(DeviceInformation.FindAllAsync(
            $"System.Devices.ContainerId:=\"{{{containerId}}}\"",
            [BluetoothBattery.BatteryProperty, InstanceIdProperty, PresentProperty],
            DeviceInformationKind.Device));

        foreach (var node in nodes)
        {
            var present = !node.Properties.TryGetValue(PresentProperty, out var flag) || flag is not false;
            if (present && node.Properties.TryGetValue(BluetoothBattery.BatteryProperty, out var value) && BluetoothBattery.ToPercent(value) is { } percent)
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
