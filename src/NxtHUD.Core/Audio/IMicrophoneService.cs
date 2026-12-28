namespace NxtHUD.Core.Audio;

/// <summary>Mutes and unmutes the microphone for every app at once.</summary>
/// <remarks>
/// Nothing here waits for Windows. Every call ends with whether the microphone is muted
/// afterwards, or null when there is none or it could not be done.
/// </remarks>
public interface IMicrophoneService
{
    /// <summary>Whether the microphone is muted.</summary>
    Task<bool?> GetMutedAsync();

    /// <summary>Mutes the microphone when it is on, and the other way round.</summary>
    Task<bool?> ToggleMutedAsync();
}
