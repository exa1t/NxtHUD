using System.Runtime.InteropServices;

namespace NxtHUD.Interop;

/// <summary>
/// The parts of Windows' Core Audio device API that the volume, mixer and output services share.
/// Only the members used here are named; the order must match the native vtables.
/// </summary>
internal static class CoreAudio
{
    internal const int DataFlowRender = 0;
    internal const int DataFlowCapture = 1;
    internal const int RoleConsole = 0;
    internal const int RoleMultimedia = 1;
    internal const int RoleCommunications = 2;
    internal const int DeviceStateActive = 1;
    internal const int ClsCtxAll = 23;

    private static readonly Guid DeviceEnumeratorClassId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    /// <summary>Creates the object that finds playback devices. Release it after use.</summary>
    internal static IMMDeviceEnumerator CreateDeviceEnumerator() => Create<IMMDeviceEnumerator>(DeviceEnumeratorClassId);

    /// <summary>Creates a COM object.</summary>
    /// <remarks>
    /// Not `new` on a [ComImport] coclass: NAudio (used for the spectrum capture) declares its
    /// own coclass with the same CLSID, and the runtime maps a CLSID to only one managed class
    /// per process. Once NAudio's is loaded, `new` here yields NAudio's RCW type and the cast
    /// fails. CoCreateInstance hands back a plain RCW typed only by the interface we ask for.
    /// </remarks>
    internal static T Create<T>(Guid classId)
        where T : class
    {
        var interfaceId = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref classId, IntPtr.Zero, ClsCtxAll, ref interfaceId, out var instance));
        return (T)instance!;
    }

    internal static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        ref Guid classId,
        IntPtr outer,
        int classContext,
        ref Guid interfaceId,
        [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection? devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int Item(int index, out IMMDevice? device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid interfaceId, int classContext, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

        [PreserveSig]
        int OpenPropertyStore(int access, out IPropertyStore? properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string? id);
    }

    /// <summary>The volume and mute switch of a device.</summary>
    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IntPtr notify);

        [PreserveSig]
        int UnregisterControlChangeNotify(IntPtr notify);

        [PreserveSig]
        int GetChannelCount(out uint channelCount);

        [PreserveSig]
        int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);

        [PreserveSig]
        int GetMasterVolumeLevel(out float levelDb);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float level);

        [PreserveSig]
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);

        [PreserveSig]
        int GetChannelVolumeLevel(uint channel, out float levelDb);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint channel, out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);

        [PreserveSig]
        int GetVolumeStepInfo(out uint step, out uint stepCount);

        [PreserveSig]
        int VolumeStepUp(ref Guid eventContext);

        [PreserveSig]
        int VolumeStepDown(ref Guid eventContext);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int GetAt(int index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey(Guid formatId, int propertyId)
    {
        public Guid FormatId = formatId;
        public int PropertyId = propertyId;
    }

    /// <summary>Just enough of PROPVARIANT to read a text or a whole number. Clear it after use.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        private const ushort VtUInt32 = 19;
        private const ushort VtText = 31;

        private readonly ushort _type;
        private readonly ushort _reserved1;
        private readonly ushort _reserved2;
        private readonly ushort _reserved3;
        private readonly IntPtr _value;
        private readonly IntPtr _value2;

        public readonly string? Text => _type == VtText ? Marshal.PtrToStringUni(_value) : null;

        public readonly uint? Number => _type == VtUInt32 ? unchecked((uint)_value.ToInt64()) : null;

        public void Clear() => _ = PropVariantClear(ref this);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
