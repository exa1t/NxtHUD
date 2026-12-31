namespace NxtHUD.Core.Stats;

/// <summary>One point of a graph, both from 0 to 1: how far right (1 is now) and how high; no height where nothing was measured.</summary>
public readonly record struct StatsPoint(double X, double? Y);

/// <summary>The readings of the last few minutes, for the graphs. Kept in memory only.</summary>
public sealed class StatsHistory
{
    /// <summary>How far back it goes.</summary>
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Readings further apart than this have something missing in between (the PC was asleep), so
    /// they are not joined. The slowest pace is one reading every five seconds.
    /// </summary>
    public static readonly TimeSpan LongestStep = TimeSpan.FromSeconds(12);

    private readonly List<(TimeSpan Time, SystemStats Stats)> _readings = [];

    public int Count => _readings.Count;

    /// <summary>The newest reading, or null when there is none.</summary>
    public SystemStats? Latest => _readings.Count == 0 ? null : _readings[^1].Stats;

    /// <summary>Adds a reading and forgets the ones that are too old by now.</summary>
    /// <param name="now">Time on a clock that never goes back.</param>
    /// <param name="stats">The reading.</param>
    public void Add(TimeSpan now, SystemStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        _readings.Add((now, stats));

        // The last one before the start stays, so that the line reaches the left edge.
        var old = 0;
        while (old + 1 < _readings.Count && now - _readings[old + 1].Time >= Length)
        {
            old++;
        }

        _readings.RemoveRange(0, old);
    }

    public void Clear() => _readings.Clear();

    /// <summary>The largest value there is, or 0.</summary>
    public double Max(Func<SystemStats, double?> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _readings.Select(reading => value(reading.Stats) ?? 0).DefaultIfEmpty(0).Max();
    }

    /// <summary>The points of one figure's graph, oldest first.</summary>
    /// <param name="value">The figure.</param>
    /// <param name="top">The value at the top of the graph.</param>
    public IReadOnlyList<StatsPoint> Points(Func<SystemStats, double?> value, double top)
    {
        ArgumentNullException.ThrowIfNull(value);
        var points = new List<StatsPoint>(_readings.Count);
        for (var i = 0; i < _readings.Count; i++)
        {
            var x = PositionOf(_readings[i].Time);
            if (i > 0 && _readings[i].Time - _readings[i - 1].Time > LongestStep)
            {
                points.Add(new StatsPoint(x, null));
            }

            var y = value(_readings[i].Stats) is { } v && top > 0 ? Math.Clamp(v / top, 0, 1) : (double?)null;
            points.Add(new StatsPoint(x, y));
        }

        return points;
    }

    /// <summary>The reading nearest to a place on the graph and how old it is, or null when nothing was measured around then.</summary>
    /// <param name="x">0 for the left edge, 1 for now.</param>
    public (TimeSpan Age, SystemStats Stats)? At(double x)
    {
        if (_readings.Count == 0)
        {
            return null;
        }

        var time = _readings[^1].Time - (Length * (1 - Math.Clamp(x, 0, 1)));
        var nearest = _readings.MinBy(reading => (reading.Time - time).Duration());
        return (nearest.Time - time).Duration() > LongestStep / 2
            ? null
            : (_readings[^1].Time - nearest.Time, nearest.Stats);
    }

    private double PositionOf(TimeSpan time) => 1 - ((_readings[^1].Time - time) / Length);
}
