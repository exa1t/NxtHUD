using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using NxtHUD.Core.Devices;

namespace NxtHUD.Services;

/// <summary>
/// Reads the battery of a mouse on a Yichip 2.4 GHz receiver (see <see cref="YichipMouseBattery"/>)
/// about once a minute, on a worker thread, while something wants it.
/// </summary>
/// <remarks>
/// It only sends the read-only status request the maker's software also polls (every 10 s), so
/// both can run side by side. Without such a receiver it costs one HID device lookup a minute.
/// </remarks>
internal sealed class YichipMouseBatterySource : IMouseBatterySource, IDisposable
{
    private static readonly TimeSpan FirstRead = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(60);

    /// <summary>Time the receiver needs to fill in its reply.</summary>
    private static readonly TimeSpan ReplyDelay = TimeSpan.FromMilliseconds(20);

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _reading;
    private int? _percent;
    private bool _loggedFound;
    private bool _loggedFailure;

    public YichipMouseBatterySource(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public event EventHandler? Changed;

    public int? Percent => _percent;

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

        Publish(null);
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
        try
        {
            var path = FindReceiver();
            if (path is not null)
            {
                percent = Query(path);
                if (!_loggedFound)
                {
                    _loggedFound = true;
                    Log.Info($"Found a Yichip mouse receiver; battery {(percent is { } p ? p + "%" : "not reported yet")}.");
                }
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ExternalException)
        {
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Log.Error("Reading the mouse battery failed.", ex);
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
                Publish(percent);
            }
        });
    }

    private void Publish(int? percent)
    {
        if (_percent == percent)
        {
            return;
        }

        _percent = percent;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sends the status request and reads the reply; null when the mouse does not answer.</summary>
    private static int? Query(string path)
    {
        using var handle = CreateFileW(path, GenericRead | GenericWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        // Feature reports carry a leading report id; these receivers use none (0).
        var request = new byte[YichipMouseBattery.ReportLength + 1];
        YichipMouseBattery.BuildStatusRequest().CopyTo(request, 1);
        if (!HidD_SetFeature(handle, request, request.Length))
        {
            return null;
        }

        Thread.Sleep(ReplyDelay);

        var reply = new byte[YichipMouseBattery.ReportLength + 1];
        return HidD_GetFeature(handle, reply, reply.Length)
            ? YichipMouseBattery.ParseStatusReply(reply.AsSpan(1))
            : null;
    }

    /// <summary>Device path of the receiver's vendor interface, or null when none is plugged in.</summary>
    private static string? FindReceiver()
    {
        var match = $"vid_{YichipMouseBattery.VendorId:x4}&pid_{YichipMouseBattery.ReceiverProductId:x4}&mi_{YichipMouseBattery.VendorInterface:x2}";

        HidD_GetHidGuid(out var hidGuid);
        var set = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == InvalidHandle)
        {
            return null;
        }

        try
        {
            for (var index = 0; ; index++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data))
                {
                    return null;
                }

                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero);
                if (size <= 0)
                {
                    continue;
                }

                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: a DWORD plus one WCHAR, padded.
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, size, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    var path = Marshal.PtrToStringUni(buffer + 4);
                    if (path is not null && path.Contains(match, StringComparison.OrdinalIgnoreCase))
                    {
                        return path;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const int DigcfPresent = 0x02;
    private const int DigcfDeviceInterface = 0x10;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] buffer, int length);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] buffer, int length);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr deviceInfo, ref Guid classGuid, int index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int detailSize, out int requiredSize, IntPtr deviceInfo);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
