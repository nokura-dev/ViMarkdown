using Avalonia;

namespace ViMarkdown;

internal static class ShapeGeometry
{
    internal static Rect Bounds(IReadOnlyList<Point> points)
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
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    internal static (Point Left, Point Right) ArrowWings(Point tip, Vector direction, double length, double halfWidth)
    {
        var back = tip - direction * length;
        var normal = new Vector(-direction.Y, direction.X) * halfWidth;
        return (back + normal, back - normal);
    }
}
