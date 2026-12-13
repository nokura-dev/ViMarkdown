using Avalonia;
using Avalonia.Media;

namespace ViMarkdown;

internal static class ShapeResizeHandles
{
    internal static Point[] Positions(Rect rect) =>
    [
        rect.TopLeft, new(rect.Center.X, rect.Top), rect.TopRight, new(rect.Right, rect.Center.Y),
        rect.BottomRight, new(rect.Center.X, rect.Bottom), rect.BottomLeft, new(rect.Left, rect.Center.Y)
    ];

    internal static int Hit(Rect rect, Point pointer, double tolerance, Func<int, bool>? enabled = null)
    {
        var handles = Positions(rect);
        for (var index = 0; index < handles.Length; index++)
        {
            var delta = handles[index] - pointer;
            if (Math.Abs(delta.X) <= tolerance && Math.Abs(delta.Y) <= tolerance &&
                (enabled is null || enabled(index))) return index;
        }
        return -1;
    }

    internal static int HitEndpoint(Point start, Point end, Point pointer, double tolerance)
    {
        var startDistance = (start - pointer).Magnitude();
        var endDistance = (end - pointer).Magnitude();
        if (Math.Min(startDistance, endDistance) > tolerance) return -1;
        return startDistance <= endDistance ? 0 : 1;
    }

    internal static void DrawEndpoint(DrawingContext context, Point position, IPen pen, double radius) =>
        context.DrawEllipse(Brushes.White, pen, position, radius, radius);

    internal static void Draw(DrawingContext context, Point position, IPen pen, double radius) =>
        context.DrawRectangle(Brushes.White, pen,
            new Rect(position.X - radius, position.Y - radius, radius * 2, radius * 2));

    internal static Rect Resize(Rect rect, int handle, Point point, bool preserveRatio,
        double minimumX, double minimumY, double maximumX, double maximumY)
    {
        var left = handle is 0 or 6 or 7;
        var right = handle is 2 or 3 or 4;
        var top = handle is 0 or 1 or 2;
        var bottom = handle is 4 or 5 or 6;
        var width = Math.Max(1, right ? point.X - rect.Left : left ? rect.Right - point.X : rect.Width);
        var height = Math.Max(1, bottom ? point.Y - rect.Top : top ? rect.Bottom - point.Y : rect.Height);
        var sx = Math.Clamp(width / rect.Width, minimumX, maximumX);
        var sy = Math.Clamp(height / rect.Height, minimumY, maximumY);
        if (preserveRatio && handle % 2 == 0)
        {
            var scale = (width * rect.Width + height * rect.Height) /
                (rect.Width * rect.Width + rect.Height * rect.Height);
            var minimum = Math.Max(minimumX, minimumY);
            var maximum = Math.Min(maximumX, maximumY);
            if (minimum <= maximum) sx = sy = Math.Clamp(scale, minimum, maximum);
        }
        return new Rect(left ? rect.Right - rect.Width * sx : rect.Left,
            top ? rect.Bottom - rect.Height * sy : rect.Top, rect.Width * sx, rect.Height * sy);
    }
}
