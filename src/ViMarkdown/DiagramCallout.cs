using Avalonia;
using Avalonia.Media;

namespace ViMarkdown;

internal static class DiagramCallout
{
    public const string Kind = "callout";
    public const double MaxTipOffset = 100_000;
    public static Point Tip(Rect body, DiagramRectangle? shape = null) => body.Center + new Vector(
        shape?.CalloutTipX ?? -body.Width * 0.55,
        shape?.CalloutTipY ?? body.Height * 0.94);

    public static Geometry Outline(Rect body, Point tip)
    {
        var radius = Math.Min(body.Width, body.Height) * 0.16;
        var direction = tip - body.Center;
        var x = direction.X / (body.Width / 2);
        var y = direction.Y / (body.Height / 2);
        // Number the sides clockwise from the top. A tip inside the body hides the tail.
        var side = Math.Max(Math.Abs(x), Math.Abs(y)) <= 1 ? -1
            : Math.Abs(x) > Math.Abs(y) ? (x > 0 ? 1 : 3) : (y > 0 ? 2 : 0);
        Point[] corners = [body.TopLeft, body.TopRight, body.BottomRight, body.BottomLeft];
        Vector[] tangents = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(corners[0] + tangents[0] * radius, true);
        for (var i = 0; i < corners.Length; i++)
        {
            var next = (i + 1) % corners.Length;
            var length = i % 2 == 0 ? body.Width : body.Height;
            var tangent = tangents[i];
            if (i == side)
            {
                var halfBase = Math.Min(length * 0.065, 12);
                var fromCorner = tip - corners[i];
                var projected = fromCorner.X * tangent.X + fromCorner.Y * tangent.Y;
                var center = Math.Clamp(projected, radius + halfBase, length - radius - halfBase);
                path.LineTo(corners[i] + tangent * (center - halfBase));
                path.LineTo(tip);
                path.LineTo(corners[i] + tangent * (center + halfBase));
            }
            path.LineTo(corners[next] - tangent * radius);
            path.QuadraticBezierTo(corners[next], corners[next] + tangents[next] * radius);
        }
        path.EndFigure(true);
        return geometry;
    }

    public static void Draw(DrawingContext context, Rect body, Point tip, IBrush? stroke = null, IBrush? fill = null) =>
        context.DrawGeometry(fill ?? Brushes.White, new Pen(stroke ?? WorkspaceColors.Text, DiagramDocument.DefaultStrokeWidth), Outline(body, tip));
}
