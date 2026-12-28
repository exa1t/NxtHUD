namespace NxtHUD.Core.Audio;

/// <summary>One app in the volume mixer.</summary>
/// <param name="Id">Identifies the app for as long as it plays; not meant for people.</param>
/// <param name="Name">What the user reads; empty for the system sounds.</param>
/// <param name="ExecutablePath">Where its icon comes from, or null when unknown.</param>
/// <param name="Level">0.0 (silent) to 1.0 (as loud as the system volume).</param>
/// <param name="IsMuted">Whether the app is muted.</param>
/// <param name="IsPlaying">Whether it is making sound right now, rather than just able to.</param>
/// <param name="IsSystemSounds">True for Windows' own notification sounds.</param>
public sealed record AppVolume(
    string Id,
    string Name,
    string? ExecutablePath,
    double Level,
    bool IsMuted,
    bool IsPlaying,
    bool IsSystemSounds = false);

/// <summary>Reads and changes the volume of single apps on the default playback device.</summary>
/// <remarks>
/// Nothing here waits for Windows, which can take its time while a device wakes up. Calls are
/// carried out in the order they were made.
/// </remarks>
public interface IAudioMixerService
{
    /// <summary>Every app with sound open right now, each listed once. Empty when it cannot be read.</summary>
    Task<IReadOnlyList<AppVolume>> GetAppsAsync();

    /// <summary>Sets an app's level, 0.0 to 1.0. Does nothing when the app is gone; the next read tells.</summary>
    void SetLevel(string id, double level);

    /// <summary>Mutes or unmutes an app. Does nothing when the app is gone; the next read tells.</summary>
    void SetMuted(string id, bool muted);

    /// <summary>Lets go of what the last <see cref="GetAppsAsync"/> held on to; call when the mixer closes.</summary>
    void Release();
}
