namespace NxtHUD.Core.Audio;

/// <summary>The master volume of the default playback device.</summary>
/// <param name="Level">0.0 (silent) to 1.0 (full).</param>
/// <param name="IsMuted">Whether the device is muted.</param>
public readonly record struct VolumeState(double Level, bool IsMuted);

/// <summary>Reads and changes the system volume.</summary>
/// <remarks>
/// Nothing here waits for Windows, which can take many seconds while a device wakes up. Every
/// call ends with the volume as it is afterwards, or null when it could not be done: there is no
/// playback device, it failed, or (for a change) Windows was so late that nobody expects it any more.
/// </remarks>
public interface IVolumeService
{
    /// <summary>Reads the current volume.</summary>
    Task<VolumeState?> GetStateAsync();

    /// <summary>Raises the volume one step, and unmutes.</summary>
    Task<VolumeState?> StepUpAsync();

    /// <summary>Lowers the volume one step.</summary>
    Task<VolumeState?> StepDownAsync();

    /// <summary>Sets the volume, 0.0 to 1.0, and unmutes unless that is silent.</summary>
    Task<VolumeState?> SetLevelAsync(double level);

    /// <summary>Mutes or unmutes.</summary>
    Task<VolumeState?> ToggleMuteAsync();
}
