namespace NxtHUD.Core.Updates;

/// <summary>
/// Decides when to look for an update next: once a day, but much sooner after a failed check.
/// </summary>
/// <remarks>
/// The first check runs shortly after sign-in, often before the network is up. The wait doubles
/// from five minutes to an hour, so a PC that stays offline is not kept busy.
/// </remarks>
public sealed class UpdateSchedule
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan LongestRetry = TimeSpan.FromHours(1);

    private TimeSpan _retry = FirstRetry;

    /// <summary>How long to wait after a check that ended with <paramref name="status"/>.</summary>
    public TimeSpan NextAfter(UpdateStatus status)
    {
        if (status != UpdateStatus.Failed)
        {
            _retry = FirstRetry;
            return CheckInterval;
        }

        var wait = _retry;
        _retry = _retry * 2 < LongestRetry ? _retry * 2 : LongestRetry;
        return wait;
    }
}
