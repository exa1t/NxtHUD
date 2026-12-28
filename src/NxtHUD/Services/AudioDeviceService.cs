using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using NxtHUD.Core.Audio;
using static NxtHUD.Interop.CoreAudio;

namespace NxtHUD.Services;

/// <summary>Lists the connected playback devices, or the microphones, and changes the default one.</summary>
/// <remarks>
/// Windows has no official way for an app to change the default device. This uses the interface its
/// own sound settings use (IPolicyConfig), unchanged since Windows 7 and what other audio switchers
/// rely on too. Should a future Windows drop it, <see cref="SetDefaultAsync"/> reports failure and
/// everything else keeps working.
/// </remarks>
internal sealed class AudioDeviceService(AudioWorker worker, int dataFlow) : IAudioDeviceService
{
    private static readonly Guid PolicyConfigClassId = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    // PKEY_Device_FriendlyName, PKEY_Device_DeviceDesc and PKEY_AudioEndpoint_FormFactor.
    private static readonly PropertyKey FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly PropertyKey Description = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 2);
    private static readonly PropertyKey FormFactor = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);

    private bool _failureLogged;

    public Task<IReadOnlyList<AudioDevice>> GetDevicesAsync() => worker.Run(GetDevices);

    public Task<bool> SetDefaultAsync(string id) => worker.Run(() => SetDefault(id));

    private IReadOnlyList<AudioDevice> GetDevices()
    {
        var found = new List<AudioDevice>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? devices = null;
        try
        {
            enumerator = CreateDeviceEnumerator();
            var current = GetDefaultId(enumerator, RoleConsole);
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(dataFlow, DeviceStateActive, out devices));
            Marshal.ThrowExceptionForHR(devices!.GetCount(out var count));
            for (var i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    if (devices.Item(i, out device) == 0 && device is not null && device.GetId(out var id) == 0 && id is not null)
                    {
                        found.Add(Describe(device, id, id == current));
                    }
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    // This one was unplugged while it was being read.
                }
                finally
                {
                    ReleaseCom(device);
                }
            }

            _failureLogged = false;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // Asked for twice a second while the mixer is open; log a persistent failure once.
            if (!_failureLogged)
            {
                _failureLogged = true;
                Log.Error("Reading the sound devices failed.", ex);
            }
        }
        finally
        {
            ReleaseCom(devices);
            ReleaseCom(enumerator);
        }

        return found;
    }

    private bool SetDefault(string id)
    {
        IMMDeviceEnumerator? enumerator = null;
        IPolicyConfig? policy = null;
        try
        {
            enumerator = CreateDeviceEnumerator();

            // Calls normally follow the rest of the sound. Someone who gave them a device of their own wants to keep that.
            var callsFollow = GetDefaultId(enumerator, RoleCommunications) == GetDefaultId(enumerator, RoleConsole);

            policy = Create<IPolicyConfig>(PolicyConfigClassId);
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, RoleConsole));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, RoleMultimedia));
            if (callsFollow)
            {
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, RoleCommunications));
            }

            return true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Log.Error("Changing the sound device failed.", ex);
            return false;
        }
        finally
        {
            ReleaseCom(policy);
            ReleaseCom(enumerator);
        }
    }

    private string? GetDefaultId(IMMDeviceEnumerator enumerator, int role)
    {
        IMMDevice? device = null;
        try
        {
            return enumerator.GetDefaultAudioEndpoint(dataFlow, role, out device) == 0 && device?.GetId(out var id) == 0 ? id : null;
        }
        finally
        {
            ReleaseCom(device);
        }
    }

    private AudioDevice Describe(IMMDevice device, string id, bool isDefault)
    {
        IPropertyStore? properties = null;
        try
        {
            if (device.OpenPropertyStore(0, out properties) != 0 || properties is null)
            {
                return new AudioDevice(id, string.Empty, AudioDeviceKind.Speakers, isDefault);
            }

            var name = Read(properties, FriendlyName).Text ?? Read(properties, Description).Text ?? string.Empty;
            var kind = Read(properties, FormFactor).Number switch
            {
                3 => AudioDeviceKind.Headphones,
                5 => AudioDeviceKind.Headset,
                9 => AudioDeviceKind.Display,
                _ => dataFlow == DataFlowCapture ? AudioDeviceKind.Microphone : AudioDeviceKind.Speakers,
            };
            return new AudioDevice(id, name.Trim(), kind, isDefault);
        }
        finally
        {
            ReleaseCom(properties);
        }
    }

    private static (string? Text, uint? Number) Read(IPropertyStore properties, PropertyKey key)
    {
        if (properties.GetValue(ref key, out var value) != 0)
        {
            return default;
        }

        var result = (value.Text, value.Number);
        value.Clear();
        return result;
    }

    private static bool IsExpected(Exception ex) =>
        ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException
            or ArgumentException or Win32Exception or FileNotFoundException;

    /// <summary>Undocumented. The ten members before the one used only hold their place in the vtable.</summary>
    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();

        void GetDeviceFormat();

        void ResetDeviceFormat();

        void SetDeviceFormat();

        void GetProcessingPeriod();

        void SetProcessingPeriod();

        void GetShareMode();

        void SetShareMode();

        void GetPropertyValue();

        void SetPropertyValue();

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }
}
