using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

internal static class DiagramConnectorDrawing
{
    public static TextLayout Label(DiagramConnector connector)
        => new(connector.Text, Typography.BodyTypeface, connector.FontSize,
            new SolidColorBrush(Color.Parse(connector.LabelColor)), textWrapping: TextWrapping.Wrap, maxWidth: 320);

    private static Rect RouteBounds(IReadOnlyList<Point> points)
    {
        var minX = points[0].X;
        var minY = points[0].Y;
        var maxX = minX;
        var maxY = minY;
        for (var i = 1; i < points.Count; i++)
        {
            var point = points[i];
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }
        return new Rect(new Point(minX, minY), new Point(maxX, maxY));
    }

    private static Rect LabelBounds(IReadOnlyList<Point> points, TextLayout text, double padding = 0)
    {
        var center = DiagramConnectorGeometry.LabelPoint(points);
        return new Rect(center.X - text.Width / 2 - padding, center.Y - text.Height / 2,
            text.Width + padding * 2, text.Height);
    }

    private static void DrawRoute(DrawingContext context, IReadOnlyList<Point> points, Pen pen, Rect? label)
    {
        // Clip only this route so a nearby label remains visible.
        using var clip = label is { } bounds
            ? context.PushGeometryClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(RouteBounds(points).Inflate(pen.Thickness + 1)),
                new RectangleGeometry(bounds.Inflate(new Thickness(3, 0)))))
            : default;
        for (var i = 1; i < points.Count; i++)
            context.DrawLine(pen, points[i - 1], points[i]);
    }

    public static void DrawSelectedRoute(DrawingContext context, DiagramConnector connector,
        IReadOnlyList<Point> points, Pen pen)
    {
        using var text = connector.Text.Length > 0 ? Label(connector) : null;
        DrawRoute(context, points, pen, text is null ? null : LabelBounds(points, text));
    }

    public static Rect Bounds(DiagramConnector connector, IReadOnlyList<Point> points)
    {
        var rect = RouteBounds(points).Inflate(Math.Max(24, connector.Width * 3));
        if (connector.Text.Length == 0) return rect;
        using var text = Label(connector);
        return rect.Union(LabelBounds(points, text, padding: 4));
    }

    public static void Draw(DrawingContext context, DiagramConnector connector, IReadOnlyList<Point> points)
    {
        var brush = new SolidColorBrush(Color.Parse(connector.Color));
        var pen = new Pen(brush, connector.Width, connector.LineStyle switch
        {
            "dash" => new DashStyle([5d, 3d], 0),
            "dot" => new DashStyle([1d, 3d], 0),
            _ => null
        });
        using var text = connector.Text.Length > 0 ? Label(connector) : null;
        Rect? label = text is null ? null : LabelBounds(points, text);
        DrawRoute(context, points, pen, label);
        DrawArrow(context, brush, connector.Width, points[0], points[1], connector.StartArrow);
        DrawArrow(context, brush, connector.Width, points[^1], points[^2], connector.EndArrow);
        if (text is not null && label is { } bounds)
            text.Draw(context, bounds.TopLeft);
    }

    private static void DrawArrow(DrawingContext context, IBrush brush, double width, Point tip, Point previous, string kind)
    {
        if (kind == "none") return;
        var vector = tip - previous;
        var length = vector.Magnitude();
        if (length < .001) return;
        vector /= length;
        var normal = new Vector(-vector.Y, vector.X);
        var size = 8 + width;
        if (kind == "circle")
        {
            context.DrawEllipse(brush, null, tip - vector * size / 2, size / 2, size / 2);
            return;
        }
        var back = tip - vector * size;
        var left = back + normal * size * .5;
        var right = back - normal * size * .5;
        if (kind == "arrow")
        {
            var pen = new Pen(brush, width);
            context.DrawLine(pen, left, tip);
            context.DrawLine(pen, tip, right);
            return;
        }

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(tip, true);
            path.LineTo(left);
            if (kind == "diamond") path.LineTo(tip - vector * size * 2);
            path.LineTo(right);
            path.EndFigure(true);
        }
        context.DrawGeometry(brush, null, geometry);
    }
}
