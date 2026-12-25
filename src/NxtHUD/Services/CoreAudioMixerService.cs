using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using NxtHUD.Core.Audio;

namespace NxtHUD.Services;

/// <summary>
/// The volume of single apps on the default playback device, through the Windows Core Audio
/// session API: the same levels the Windows volume mixer shows.
/// </summary>
/// <remarks>
/// An app can have several sessions (a browser has one per process that plays). They are shown as
/// one app and changed together. The sessions' volume controls are kept from one
/// <see cref="GetApps"/> to the next, so that dragging a slider does not look everything up again
/// for every step. UI thread only.
/// </remarks>
internal sealed class CoreAudioMixerService : IAudioMixerService
{
    private const int DataFlowRender = 0;
    private const int RoleConsole = 0;
    private const int ClsCtxAll = 23;
    private const int SessionStateActive = 1;
    private const int SessionStateExpired = 2;
    private const string SystemSoundsId = "system-sounds";

    private readonly Dictionary<string, List<ISimpleAudioVolume>> _controls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Path and name by process, for the time the mixer is open. Not longer: Windows reuses process ids.
    /// </summary>
    private readonly Dictionary<uint, (string? Path, string Name)> _processes = new();

    private bool _failureLogged;

    public IReadOnlyList<AppVolume> GetApps()
    {
        ReleaseControls();

        var apps = new List<AppVolume>();
        object? enumerator = null;
        IMMDevice? device = null;
        object? manager = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            // CoCreateInstance rather than `new`: see CoreAudioVolumeService.
            var classId = MMDeviceEnumeratorClassId;
            var enumeratorId = typeof(IMMDeviceEnumerator).GUID;
            Marshal.ThrowExceptionForHR(CoCreateInstance(ref classId, IntPtr.Zero, ClsCtxAll, ref enumeratorId, out enumerator));
            if (((IMMDeviceEnumerator)enumerator!).GetDefaultAudioEndpoint(DataFlowRender, RoleConsole, out device) != 0 || device is null)
            {
                // No playback device at the moment.
                return apps;
            }

            var managerId = typeof(IAudioSessionManager2).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref managerId, ClsCtxAll, IntPtr.Zero, out manager));
            Marshal.ThrowExceptionForHR(((IAudioSessionManager2)manager!).GetSessionEnumerator(out sessions));
            Marshal.ThrowExceptionForHR(sessions!.GetCount(out var count));
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) == 0 && session is not null)
                {
                    AddSession(apps, session);
                }
            }

            _failureLogged = false;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // The mixer asks twice a second while it is open; log a persistent failure once.
            if (!_failureLogged)
            {
                _failureLogged = true;
                Log.Error("Reading the volume of the apps failed.", ex);
            }
        }
        finally
        {
            Release(sessions);
            Release(manager);
            Release(device);
            Release(enumerator);
        }

        return apps;
    }

    public bool SetLevel(string id, double level) =>
        Change(id, control =>
        {
            var context = Guid.Empty;
            return control.SetMasterVolume((float)Math.Clamp(level, 0.0, 1.0), ref context);
        });

    public bool SetMuted(string id, bool muted) =>
        Change(id, control =>
        {
            var context = Guid.Empty;
            return control.SetMute(muted, ref context);
        });

    public void Release()
    {
        ReleaseControls();
        _processes.Clear();
    }

    /// <summary>Applies a change to all of an app's sessions; true when at least one took it.</summary>
    private bool Change(string id, Func<ISimpleAudioVolume, int> change)
    {
        if (!_controls.TryGetValue(id, out var controls))
        {
            return false;
        }

        var changed = false;
        foreach (var control in controls)
        {
            try
            {
                changed |= change(control) >= 0;
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                // This one session ended just now; the next refresh drops it.
            }
        }

        return changed;
    }

    /// <summary>Adds a session to the app it belongs to. Takes over <paramref name="session"/>.</summary>
    private void AddSession(List<AppVolume> apps, object session)
    {
        var keep = false;
        try
        {
            var control = (IAudioSessionControl2)session;
            if (control.GetState(out var state) != 0 || state == SessionStateExpired)
            {
                return;
            }

            // Answers S_OK for the system sounds and S_FALSE for everything else.
            var isSystemSounds = control.IsSystemSoundsSession() == 0;

            // GetProcessId answers with a success code other than S_OK when several processes share a session.
            if (control.GetProcessId(out var processId) < 0 && !isSystemSounds)
            {
                return;
            }

            if (processId == Environment.ProcessId)
            {
                // Listening to the output for the visualizer opens a session of our own.
                return;
            }

            var volume = (ISimpleAudioVolume)session;
            if (volume.GetMasterVolume(out var level) != 0 || volume.GetMute(out var isMuted) != 0)
            {
                return;
            }

            var (path, name) = isSystemSounds ? (null, string.Empty) : Describe(processId, control);
            var id = isSystemSounds ? SystemSoundsId
                : path is null ? $"process:{processId}"
                : $"{path}|{name}";
            var isPlaying = state == SessionStateActive;

            if (_controls.TryGetValue(id, out var known))
            {
                known.Add(volume);
                keep = true;

                // Several sessions of one app: show the loudest, and "muted" only when all of them are.
                var index = apps.FindIndex(app => app.Id == id);
                var app = apps[index];
                apps[index] = app with
                {
                    Level = Math.Max(app.Level, level),
                    IsMuted = app.IsMuted && isMuted,
                    IsPlaying = app.IsPlaying || isPlaying,
                };
                return;
            }

            _controls[id] = [volume];
            keep = true;
            apps.Add(new AppVolume(id, name, path, level, isMuted, isPlaying, isSystemSounds));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // The app closed while it was being read.
        }
        finally
        {
            if (!keep)
            {
                Release(session);
            }
        }
    }

    /// <summary>
    /// The app's path and name. The session's own name wins: apps that play through a shared
    /// process (such as WebView2) can only be told apart by it.
    /// </summary>
    private (string? Path, string Name) Describe(uint processId, IAudioSessionControl2 control)
    {
        if (!_processes.TryGetValue(processId, out var known))
        {
            var path = GetPath(processId);
            known = (path, path is null ? string.Empty : GetFileDescription(path));
            _processes[processId] = known;
        }

        // "@file.dll,-123" is a reference to a text, not a name.
        return control.GetDisplayName(out var own) == 0 && !string.IsNullOrWhiteSpace(own) && !own.StartsWith('@')
            ? (known.Path, own.Trim())
            : known;
    }

    private static string GetFileDescription(string path)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description))
            {
                return description;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Fall back to the file name.
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    private static string? GetPath(uint processId)
    {
        // The limited right is granted for elevated apps too, unlike what Process.MainModule needs.
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var length = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref length) ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private void ReleaseControls()
    {
        foreach (var control in _controls.Values.SelectMany(controls => controls))
        {
            Release(control);
        }

        _controls.Clear();
    }

    private static bool IsExpected(Exception ex) =>
        ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException or Win32Exception;

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }

    // ----- Windows (only the members used here are named; the order must match the native vtables) -----

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly Guid MMDeviceEnumeratorClassId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        ref Guid classId,
        IntPtr outer,
        int classContext,
        ref Guid interfaceId,
        [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid interfaceId, int classContext, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
    }

    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig]
        int GetAudioSessionControl(IntPtr sessionId, uint streamFlags, out IntPtr control);

        [PreserveSig]
        int GetSimpleAudioVolume(IntPtr sessionId, uint streamFlags, out IntPtr volume);

        [PreserveSig]
        int GetSessionEnumerator(out IAudioSessionEnumerator? sessions);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object? session);
    }

    [ComImport]
    [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig]
        int GetState(out int state);

        [PreserveSig]
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string? name);

        [PreserveSig]
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);

        [PreserveSig]
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string? path);

        [PreserveSig]
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);

        [PreserveSig]
        int GetGroupingParam(out Guid grouping);

        [PreserveSig]
        int SetGroupingParam(ref Guid grouping, ref Guid eventContext);

        [PreserveSig]
        int RegisterAudioSessionNotification(IntPtr events);

        [PreserveSig]
        int UnregisterAudioSessionNotification(IntPtr events);

        [PreserveSig]
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);

        [PreserveSig]
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);

        [PreserveSig]
        int GetProcessId(out uint processId);

        [PreserveSig]
        int IsSystemSoundsSession();
    }

    [ComImport]
    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig]
        int SetMasterVolume(float level, ref Guid eventContext);

        [PreserveSig]
        int GetMasterVolume(out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
