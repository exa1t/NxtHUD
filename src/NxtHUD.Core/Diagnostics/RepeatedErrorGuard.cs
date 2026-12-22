namespace NxtHUD.Core.Diagnostics;

/// <summary>
/// Notices when errors on the UI thread keep coming, which means the app is broken for good (WPF
/// can no longer draw, for example) and only a restart helps.
/// </summary>
/// <remarks>
/// A single failed callback is worth surviving. A stream of them is not: the app would sit in the
/// tray doing nothing, filling its log until the older entries are gone.
/// </remarks>
public sealed class RepeatedErrorGuard
{
    /// <summary>This many errors within <see cref="Window"/> mean the app is broken.</summary>
    public const int Limit = 20;

    /// <summary>How many errors within <see cref="Window"/> are worth logging in full.</summary>
    public const int LoggedInFull = 5;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    /// <summary>
    /// No restart sooner than this after starting, so that a problem a restart does not solve
    /// cannot make the app restart over and over.
    /// </summary>
    public static readonly TimeSpan MinimumUptime = TimeSpan.FromMinutes(5);

    private readonly Queue<TimeSpan> _errors = new();

    /// <summary>Records an error.</summary>
    /// <param name="uptime">How long the app has been running.</param>
    /// <returns>Whether to log the error, and whether to restart the app.</returns>
    public (bool Log, bool Restart) Record(TimeSpan uptime)
    {
        while (_errors.TryPeek(out var oldest) && uptime - oldest > Window)
        {
            _errors.Dequeue();
        }

        // No need to remember more than it takes to decide.
        if (_errors.Count == Limit)
        {
            _errors.Dequeue();
        }

        _errors.Enqueue(uptime);
        return (_errors.Count <= LoggedInFull, _errors.Count >= Limit && uptime >= MinimumUptime);
    }
}
