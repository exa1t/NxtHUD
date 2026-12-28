namespace NxtHUD.Core.Audio;

/// <summary>What an output device looks like; decides its icon.</summary>
public enum AudioOutputKind
{
    Speakers,
    Headphones,
    Headset,
    Display,
}

/// <summary>A playback device that is connected right now.</summary>
/// <param name="Id">Windows' own id for it; not meant for people.</param>
/// <param name="Name">What the user reads, such as "Speakers (Realtek(R) Audio)".</param>
/// <param name="Kind">Decides its icon.</param>
/// <param name="IsDefault">Whether sound goes to it now.</param>
public sealed record AudioOutput(string Id, string Name, AudioOutputKind Kind, bool IsDefault);

/// <summary>Lists the playback devices and changes which one Windows plays through. Never waits for Windows.</summary>
public interface IAudioOutputService
{
    /// <summary>The connected playback devices. Empty when they cannot be read.</summary>
    Task<IReadOnlyList<AudioOutput>> GetOutputsAsync();

    /// <summary>Makes a device the one sound goes to. False when it is gone or Windows refused.</summary>
    Task<bool> SetDefaultAsync(string id);
}
