using System.ComponentModel;
using System.Runtime.InteropServices;
using NxtHUD.Core.Audio;
using static NxtHUD.Interop.CoreAudio;

namespace NxtHUD.Services;

/// <summary>Mutes and unmutes the default microphone, which silences it in every app that uses it.</summary>
/// <remarks>
/// Windows can have one microphone for calls and another for everything else. Muted then means both:
/// someone who thinks they cannot be heard must be right about that.
/// </remarks>
internal sealed class CoreAudioMicrophoneService(AudioWorker worker) : IMicrophoneService
{
    /// <summary>
    /// A press that could not take effect within this time is dropped: the microphone must not turn
    /// on by itself half a minute later.
    /// </summary>
    private const int StaleAfterMs = 1000;

    private bool _failureLogged;

    public Task<bool?> GetMutedAsync() => worker.Run(() => Use(null));

    public Task<bool?> ToggleMutedAsync()
    {
        var asked = Environment.TickCount64;
        return worker.Run(() => Environment.TickCount64 - asked < StaleAfterMs ? Use(muted => !muted) : null);
    }

    /// <summary>Reads whether the microphones are muted, after changing it to what <paramref name="change"/> says.</summary>
    private bool? Use(Func<bool, bool>? change)
    {
        IMMDeviceEnumerator? enumerator = null;
        var endpoints = new List<IAudioEndpointVolume>();
        try
        {
            enumerator = CreateDeviceEnumerator();
            AddEndpoints(enumerator, endpoints);
            if (endpoints.Count == 0)
            {
                return null;
            }

            var muted = AreMuted(endpoints);
            if (change is not null)
            {
                var wanted = change(muted);
                var context = Guid.Empty;
                foreach (var endpoint in endpoints)
                {
                    Marshal.ThrowExceptionForHR(endpoint.SetMute(wanted, ref context));
                }

                muted = AreMuted(endpoints);
            }

            _failureLogged = false;
            return muted;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException or Win32Exception)
        {
            if (!_failureLogged)
            {
                _failureLogged = true;
                Log.Error("Accessing the microphone failed.", ex);
            }

            return null;
        }
        finally
        {
            endpoints.ForEach(ReleaseCom);
            ReleaseCom(enumerator);
        }
    }

    private static void AddEndpoints(IMMDeviceEnumerator enumerator, List<IAudioEndpointVolume> endpoints)
    {
        var seen = new HashSet<string>();
        foreach (var role in new[] { RoleConsole, RoleCommunications })
        {
            IMMDevice? device = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(DataFlowCapture, role, out device) != 0
                    || device is null
                    || device.GetId(out var id) != 0
                    || !seen.Add(id ?? string.Empty))
                {
                    continue;
                }

                var interfaceId = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref interfaceId, ClsCtxAll, IntPtr.Zero, out var endpoint) == 0 && endpoint is not null)
                {
                    endpoints.Add((IAudioEndpointVolume)endpoint);
                }
            }
            finally
            {
                ReleaseCom(device);
            }
        }
    }

    private static bool AreMuted(List<IAudioEndpointVolume> endpoints)
    {
        foreach (var endpoint in endpoints)
        {
            Marshal.ThrowExceptionForHR(endpoint.GetMute(out var muted));
            if (!muted)
            {
                return false;
            }
        }

        return true;
    }
}
