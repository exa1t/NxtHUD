using System.Runtime.InteropServices;
using NxtHUD.Core.Audio;
using static NxtHUD.Interop.CoreAudio;

namespace NxtHUD.Services;

/// <summary>
/// Reads and changes the master volume of the default playback device through the Windows
/// Core Audio API (IAudioEndpointVolume).
/// </summary>
/// <remarks>
/// The default device can change at any time (headphones plugged in), so the endpoint is
/// looked up for every call instead of being cached. Calls are cheap and only happen on key
/// presses and while the volume flyout is on screen.
/// </remarks>
internal sealed class CoreAudioVolumeService(AudioWorker worker) : IVolumeService
{
    /// <summary>
    /// A change that could not start within this time is dropped. Otherwise every key pressed while
    /// a device was stuck would take effect at once when it comes back.
    /// </summary>
    private const int StaleAfterMs = 1000;

    private bool _failureLogged;

    public Task<VolumeState?> GetStateAsync() => worker.Run(GetState);

    public Task<VolumeState?> StepUpAsync() =>
        Change(endpoint =>
        {
            var context = Guid.Empty;

            // Like the Windows volume keys: raising the volume also unmutes.
            Marshal.ThrowExceptionForHR(endpoint.GetMute(out var muted));
            if (muted)
            {
                Marshal.ThrowExceptionForHR(endpoint.SetMute(false, ref context));
            }

            Marshal.ThrowExceptionForHR(endpoint.VolumeStepUp(ref context));
        });

    public Task<VolumeState?> StepDownAsync() =>
        Change(endpoint =>
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(endpoint.VolumeStepDown(ref context));
        });

    public Task<VolumeState?> SetLevelAsync(double level) =>
        Change(endpoint =>
        {
            var context = Guid.Empty;
            var scalar = (float)Math.Clamp(level, 0.0, 1.0);
            Marshal.ThrowExceptionForHR(endpoint.SetMasterVolumeLevelScalar(scalar, ref context));
            Marshal.ThrowExceptionForHR(endpoint.GetMute(out var muted));
            if (muted && scalar > 0)
            {
                Marshal.ThrowExceptionForHR(endpoint.SetMute(false, ref context));
            }
        });

    public Task<VolumeState?> ToggleMuteAsync() =>
        Change(endpoint =>
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(endpoint.GetMute(out var muted));
            Marshal.ThrowExceptionForHR(endpoint.SetMute(!muted, ref context));
        });

    private Task<VolumeState?> Change(Action<IAudioEndpointVolume> change)
    {
        var asked = Environment.TickCount64;
        return worker.Run(() => Environment.TickCount64 - asked < StaleAfterMs && Use(change) ? GetState() : null);
    }

    private VolumeState? GetState()
    {
        VolumeState? state = null;

        Use(endpoint =>
        {
            Marshal.ThrowExceptionForHR(endpoint.GetMasterVolumeLevelScalar(out var level));
            Marshal.ThrowExceptionForHR(endpoint.GetMute(out var muted));
            state = new VolumeState(level, muted);
        });

        return state;
    }

    /// <summary>Runs an action against the default playback device. Returns false if there is none or it failed.</summary>
    private bool Use(Action<IAudioEndpointVolume> action)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        object? endpoint = null;

        try
        {
            enumerator = CreateDeviceEnumerator();
            var hr = enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleConsole, out device);
            if (hr != 0 || device is null)
            {
                // Typically "element not found": no playback device at the moment.
                return false;
            }

            var interfaceId = typeof(IAudioEndpointVolume).GUID;
            hr = device.Activate(ref interfaceId, ClsCtxAll, IntPtr.Zero, out endpoint);
            if (hr != 0 || endpoint is null)
            {
                return false;
            }

            action((IAudioEndpointVolume)endpoint);
            _failureLogged = false;
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException)
        {
            // The flyout polls while it is visible; log a persistent failure once, not ten times a second.
            if (!_failureLogged)
            {
                _failureLogged = true;
                Log.Error("Accessing the system volume failed.", ex);
            }

            return false;
        }
        finally
        {
            ReleaseCom(endpoint);
            ReleaseCom(device);
            ReleaseCom(enumerator);
        }
    }
}
