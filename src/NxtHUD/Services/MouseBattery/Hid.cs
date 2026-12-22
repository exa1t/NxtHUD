using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NxtHUD.Services.MouseBattery;

/// <summary>One HID top-level collection: Windows gives each its own device path.</summary>
internal sealed record HidInterface(
    string Path,
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    ushort Usage,
    int InputLength,
    int OutputLength,
    int FeatureLength)
{
    /// <summary>The USB interface number from the path ("mi_02"), or -1 for a single-interface device.</summary>
    public int InterfaceNumber
    {
        get
        {
            var at = Path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
            return at >= 0 && at + 6 <= Path.Length && int.TryParse(Path.AsSpan(at + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out var number)
                ? number
                : -1;
        }
    }
}

/// <summary>Plain Win32 HID access: listing collections, feature reports, and output/input reports.</summary>
internal static class Hid
{
    /// <summary>All present HID collections of a vendor, with their usages and report sizes.</summary>
    public static IReadOnlyList<HidInterface> Enumerate(ushort vendorId)
    {
        var result = new List<HidInterface>();
        var vid = $"vid_{vendorId:x4}";

        HidD_GetHidGuid(out var hidGuid);
        var set = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == InvalidHandle)
        {
            return result;
        }

        try
        {
            for (var index = 0; ; index++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data))
                {
                    break;
                }

                var path = GetPath(set, ref data);
                if (path is null || !path.Contains(vid, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Describe(path) is { } device)
                {
                    result.Add(device);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }

    /// <summary>
    /// Product ids of a vendor's devices that Windows has as a mouse. Read from the mouse device
    /// list, because a mouse's own HID collection is often closed even to querying.
    /// </summary>
    public static HashSet<ushort> MouseProductIds(ushort vendorId)
    {
        var result = new HashSet<ushort>();
        var vid = $"vid_{vendorId:x4}&pid_";
        var mouseGuid = MouseInterfaceGuid;
        var set = SetupDiGetClassDevsW(ref mouseGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == InvalidHandle)
        {
            return result;
        }

        try
        {
            for (var index = 0; ; index++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref mouseGuid, index, ref data))
                {
                    break;
                }

                var path = GetPath(set, ref data);
                var at = path?.IndexOf(vid, StringComparison.OrdinalIgnoreCase) ?? -1;
                if (at >= 0 && ushort.TryParse(path.AsSpan(at + vid.Length, 4), System.Globalization.NumberStyles.HexNumber, null, out var productId))
                {
                    result.Add(productId);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }

    /// <summary>
    /// Opens a collection for feature reports only. Windows keeps a mouse's or keyboard's own
    /// collection locked against reading and writing (error 5), but feature reports still work on
    /// a handle opened without read or write access, so that is the fallback.
    /// </summary>
    public static SafeFileHandle OpenForFeatures(string path)
    {
        var handle = Open(path);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        handle.Dispose();
        return CreateFileW(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
    }

    /// <summary>Opens a collection for reports; overlapped when it will be read with a timeout.</summary>
    public static SafeFileHandle Open(string path, bool overlapped = false) =>
        CreateFileW(path, GenericRead | GenericWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, overlapped ? FileFlagOverlapped : 0, IntPtr.Zero);

    /// <summary>Sends a feature report; <paramref name="report"/> starts with the report id.</summary>
    public static bool SetFeature(SafeFileHandle handle, byte[] report) => HidD_SetFeature(handle, report, report.Length);

    /// <summary>Reads a feature report into <paramref name="report"/>, whose first byte is the report id.</summary>
    public static bool GetFeature(SafeFileHandle handle, byte[] report) => HidD_GetFeature(handle, report, report.Length);

    private static HidInterface? Describe(string path)
    {
        // No access rights needed for attributes and capabilities, so this works on mice and
        // keyboards that Windows holds exclusively.
        using var handle = CreateFileW(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var attributes = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if (!HidD_GetAttributes(handle, ref attributes) || !HidD_GetPreparsedData(handle, out var preparsed))
        {
            return null;
        }

        try
        {
            if (HidP_GetCaps(preparsed, out var caps) != HidpStatusSuccess)
            {
                return null;
            }

            return new HidInterface(
                path,
                attributes.VendorID,
                attributes.ProductID,
                caps.UsagePage,
                caps.Usage,
                caps.InputReportByteLength,
                caps.OutputReportByteLength,
                caps.FeatureReportByteLength);
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private static string? GetPath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data)
    {
        SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero);
        if (size <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: a DWORD plus one WCHAR, padded.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            return SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, size, out _, IntPtr.Zero)
                ? Marshal.PtrToStringUni(buffer + 4)
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int DigcfPresent = 0x02;
    private const int DigcfDeviceInterface = 0x10;
    private const int HidpStatusSuccess = 0x00110000;
    private static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>GUID_DEVINTERFACE_MOUSE.</summary>
    private static readonly Guid MouseInterfaceGuid = new("378DE44C-56EF-11D1-BC8C-00A0C91405DD");

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;

        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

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

/// <summary>Output reports out, input reports in, with a time limit on each read.</summary>
internal sealed class HidChannel : IDisposable
{
    private readonly FileStream _stream;
    private readonly int _inputLength;

    private HidChannel(FileStream stream, int inputLength)
    {
        _stream = stream;
        _inputLength = inputLength;
    }

    public static HidChannel? Open(HidInterface device)
    {
        var handle = Hid.Open(device.Path, overlapped: true);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        return new HidChannel(new FileStream(handle, FileAccess.ReadWrite, 0, isAsync: true), device.InputLength);
    }

    /// <summary>Sends an output report; its length must match the collection's output report length.</summary>
    public bool Write(byte[] report)
    {
        try
        {
            _stream.Write(report, 0, report.Length);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>The next input report, or null when none arrives within <paramref name="timeout"/>.</summary>
    public byte[]? Read(TimeSpan timeout)
    {
        // The caller's deadline can pass just before this call. A negative timeout would throw, or
        // at -1 ms mean "wait forever".
        if (timeout <= TimeSpan.Zero)
        {
            return null;
        }

        var buffer = new byte[_inputLength];
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            var read = _stream.ReadAsync(buffer, cancel.Token).AsTask().GetAwaiter().GetResult();
            return read > 0 ? buffer[..read] : null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();
}
