namespace NxtHUD.Core.Stats;

/// <summary>One figure on the stats panel; the higher <paramref name="Priority"/>, the longer it stays when space is short.</summary>
public sealed record StatsFigure(string Text, int Priority);

/// <summary>What the stats panel shows: the figures on each of its two lines, in order.</summary>
public sealed class StatsContent(IReadOnlyList<StatsFigure> line1, IReadOnlyList<StatsFigure> line2)
{
    private const string Separator = "  •  ";

    public static StatsContent Empty { get; } = new([], []);

    /// <summary>Both lines with every figure on them.</summary>
    public (string Line1, string Line2) Text { get; } = (Join(line1), Join(line2));

    /// <summary>
    /// The fullest text that fits in <paramref name="room"/>, or null when not even one figure
    /// does. A line that is too wide loses its least important figures, one at a time; the other
    /// line is left alone, because shortening it would not make the panel any narrower.
    /// </summary>
    /// <param name="room">The width there is.</param>
    /// <param name="widthOf">The width a line of text needs, in the same unit.</param>
    public (string Line1, string Line2)? Fit(double room, Func<string, double> widthOf)
    {
        ArgumentNullException.ThrowIfNull(widthOf);

        var first = FitLine(line1, room, widthOf);
        var second = FitLine(line2, room, widthOf);
        return first.Length == 0 && second.Length == 0 ? null : (first, second);
    }

    private static string FitLine(IReadOnlyList<StatsFigure> figures, double room, Func<string, double> widthOf)
    {
        // Half a pixel of tolerance for rounding between device and logical pixels.
        const double Tolerance = 0.5;

        var left = figures.ToList();
        while (left.Count > 0)
        {
            var text = Join(left);
            if (widthOf(text) <= room + Tolerance)
            {
                return text;
            }

            // Among equals (two Bluetooth devices), the last one goes first.
            var lowest = left.Min(figure => figure.Priority);
            left.RemoveAt(left.FindLastIndex(figure => figure.Priority == lowest));
        }

        return string.Empty;
    }

    private static string Join(IEnumerable<StatsFigure> figures) =>
        string.Join(Separator, figures.Select(figure => figure.Text));
}
