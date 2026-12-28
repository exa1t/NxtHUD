namespace NxtHUD.Core.Audio;

/// <summary>What a sound device looks like; decides its icon.</summary>
public enum AudioDeviceKind
{
    Speakers,
    Headphones,
    Headset,
    Display,
    Microphone,
}

/// <summary>A playback device or microphone that is connected right now.</summary>
/// <param name="Id">Windows' own id for it; not meant for people.</param>
/// <param name="Name">What the user reads, such as "Speakers (Realtek(R) Audio)".</param>
/// <param name="Kind">Decides its icon.</param>
/// <param name="IsDefault">Whether it is the one in use.</param>
public sealed record AudioDevice(string Id, string Name, AudioDeviceKind Kind, bool IsDefault);

/// <summary>Lists the playback devices, or the microphones, and changes which one Windows uses. Never waits for Windows.</summary>
public interface IAudioDeviceService
{
    /// <summary>The connected devices. Empty when they cannot be read.</summary>
    Task<IReadOnlyList<AudioDevice>> GetDevicesAsync();

    /// <summary>Makes a device the one in use. False when it is gone or Windows refused.</summary>
    Task<bool> SetDefaultAsync(string id);
}
