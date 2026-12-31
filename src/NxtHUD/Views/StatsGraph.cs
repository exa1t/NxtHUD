using System.Windows;
using System.Windows.Media;
using NxtHUD.Core.Stats;

namespace NxtHUD.Views;

/// <summary>
/// Draws one graph of the stats flyout: a filled line, a second plain one where two figures share
/// the graph, and a cursor with a dot on each line where the pointer is.
/// </summary>
public sealed class StatsGraph : FrameworkElement
{
    private const double LineWidth = 1.5;
    private const double DotRadius = 3.5;
    private const double CornerRadius = 4;

    public static readonly DependencyProperty PointsProperty = Register<IReadOnlyList<StatsPoint>?>(nameof(Points));
    public static readonly DependencyProperty SecondPointsProperty = Register<IReadOnlyList<StatsPoint>?>(nameof(SecondPoints));
    public static readonly DependencyProperty PointedAtProperty = Register<double?>(nameof(PointedAt));
    public static readonly DependencyProperty StrokeProperty = Register<Brush?>(nameof(Stroke));
    public static readonly DependencyProperty SecondStrokeProperty = Register<Brush?>(nameof(SecondStroke));
    public static readonly DependencyProperty InkProperty = Register<Brush?>(nameof(Ink));

    public IReadOnlyList<StatsPoint>? Points
    {
        get => (IReadOnlyList<StatsPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IReadOnlyList<StatsPoint>? SecondPoints
    {
        get => (IReadOnlyList<StatsPoint>?)GetValue(SecondPointsProperty);
        set => SetValue(SecondPointsProperty, value);
    }

    /// <summary>Where the cursor goes, from 0 to 1; null for none.</summary>
    public double? PointedAt
    {
        get => (double?)GetValue(PointedAtProperty);
        set => SetValue(PointedAtProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush? SecondStroke
    {
        get => (Brush?)GetValue(SecondStrokeProperty);
        set => SetValue(SecondStrokeProperty, value);
    }

    /// <summary>The text colour, which the background and the cursor are tints of.</summary>
    public Brush? Ink
    {
        get => (Brush?)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        drawingContext.PushClip(new RectangleGeometry(area, CornerRadius, CornerRadius));

        drawingContext.PushOpacity(0.06);
        drawingContext.DrawRectangle(Ink, null, area);
        drawingContext.DrawRectangle(Ink, null, new Rect(0, Math.Round(area.Height / 2), area.Width, 1));
        drawingContext.Pop();

        drawingContext.PushOpacity(0.22);
        drawingContext.DrawGeometry(Stroke, null, Trace(Points, area, filled: true));
        drawingContext.Pop();

        drawingContext.DrawGeometry(null, LinePen(SecondStroke), Trace(SecondPoints, area, filled: false));
        drawingContext.DrawGeometry(null, LinePen(Stroke), Trace(Points, area, filled: false));

        if (PointedAt is { } x)
        {
            drawingContext.PushOpacity(0.4);
            drawingContext.DrawRectangle(Ink, null, new Rect(Math.Clamp(Math.Round(x * area.Width), 0, area.Width - 1), 0, 1, area.Height));
            drawingContext.Pop();

            DrawDot(drawingContext, SecondStroke, SecondPoints, x, area);
            DrawDot(drawingContext, Stroke, Points, x, area);
        }

        drawingContext.Pop();
    }

    private static DependencyProperty Register<T>(string name) => DependencyProperty.Register(
        name,
        typeof(T),
        typeof(StatsGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Pen LinePen(Brush? brush) => new(brush, LineWidth) { LineJoin = PenLineJoin.Round };

    private static Point Place(StatsPoint point, Rect area)
    {
        // The line stays whole at 0% and at 100%.
        const double Inset = LineWidth / 2;
        return new Point(point.X * area.Width, Inset + ((1 - (point.Y ?? 0)) * (area.Height - (2 * Inset))));
    }

    /// <summary>The line through the points, in pieces where some were not measured; or the area below it.</summary>
    private static StreamGeometry Trace(IReadOnlyList<StatsPoint>? points, Rect area, bool filled)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var piece = new List<Point>();
            foreach (var point in points ?? [])
            {
                if (point.Y is not null)
                {
                    piece.Add(Place(point, area));
                    continue;
                }

                AddPiece(context, piece, area, filled);
            }

            AddPiece(context, piece, area, filled);
        }

        geometry.Freeze();
        return geometry;
    }

    private static void AddPiece(StreamGeometryContext context, List<Point> piece, Rect area, bool filled)
    {
        if (piece.Count > 1)
        {
            if (filled)
            {
                context.BeginFigure(new Point(piece[0].X, area.Bottom), isFilled: true, isClosed: true);
                context.PolyLineTo(piece, isStroked: false, isSmoothJoin: false);
                context.LineTo(new Point(piece[^1].X, area.Bottom), isStroked: false, isSmoothJoin: false);
            }
            else
            {
                context.BeginFigure(piece[0], isFilled: false, isClosed: false);
                context.PolyLineTo(piece.GetRange(1, piece.Count - 1), isStroked: true, isSmoothJoin: true);
            }
        }

        piece.Clear();
    }

    private static void DrawDot(DrawingContext drawingContext, Brush? brush, IReadOnlyList<StatsPoint>? points, double x, Rect area)
    {
        if (points is not { Count: > 0 })
        {
            return;
        }

        var nearest = points.MinBy(point => Math.Abs(point.X - x));
        if (nearest.Y is not null && Math.Abs(nearest.X - x) <= StatsHistory.LongestStep / 2 / StatsHistory.Length)
        {
            drawingContext.DrawEllipse(brush, null, Place(nearest, area), DotRadius, DotRadius);
        }
    }
}
