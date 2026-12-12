using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public static partial class DiagramRenderer
{
    public const string UrlPrefix = "diagram://";

    private static IBrush ShapeColor(string? color) =>
        color is null ? WorkspaceColors.Text : new SolidColorBrush(Color.Parse(color));

    public static string? IdFromUrl(string? url) => url is not null && url.StartsWith(UrlPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(url[UrlPrefix.Length..], "N", out _) ? url[UrlPrefix.Length..] : null;

    public static Rect ShapeBounds(DiagramRectangle shape) => new(shape.X, shape.Y, shape.Width, shape.Height);

    public static Matrix ShapeTransform(DiagramRectangle shape)
    {
        var center = DiagramStructure.DisplayBounds(shape).Center;
        return Matrix.CreateTranslation(-center.X,-center.Y) *
            Matrix.CreateScale(shape.FlipHorizontal ? -1 : 1,shape.FlipVertical ? -1 : 1) *
            Matrix.CreateRotation(shape.Rotation * Math.PI / 180) * Matrix.CreateTranslation(center.X,center.Y);
    }

    public static Rect VisualBounds(DiagramRectangle shape)
    {
        var body = DiagramStructure.DisplayBounds(shape);
        var transform = ShapeTransform(shape);
        var bounds = body.TransformToAABB(transform);
        if (shape.Kind != DiagramCallout.Kind) return bounds;
        var tip = transform.Transform(DiagramCallout.Tip(body, shape));
        return new Rect(new Point(Math.Min(bounds.Left, tip.X), Math.Min(bounds.Top, tip.Y)),
            new Point(Math.Max(bounds.Right, tip.X), Math.Max(bounds.Bottom, tip.Y)));
    }

    public static void Draw(DrawingContext context, DiagramDocument document)
    {
        var findShape = DiagramStructure.IndexShapes(document);
        var shapes = VisibleShapes(document, findShape).OrderBy(item => item.Depth).Select(item => item.Shape).ToArray();
        foreach (var parent in shapes.Where(DiagramStructure.IsContainer))
            using (context.PushTransform(ShapeTransform(parent)))
                DrawStructure(context, document, parent, DiagramStructure.DisplayBounds(parent));
        foreach (var (connector, start, end) in VisibleConnectors(document, findShape))
            DiagramConnectorDrawing.Draw(context, connector, DiagramConnectorGeometry.Route(connector, start, end));
        foreach (var shape in shapes)
        {
            if(shape.Kind=="group" || DiagramStructure.IsContainer(shape))continue;
            var bounds = DiagramStructure.DisplayBounds(shape);
            using (context.PushTransform(ShapeTransform(shape)))
            {
                if(DrawStructure(context,document,shape,bounds))continue;
                var stroke = ShapeColor(shape.StrokeColor);
                var fill = DiagramColors.FillFor(shape.StrokeColor);
                if (shape.Kind == DiagramCallout.Kind)
                    DiagramCallout.Draw(context, bounds, DiagramCallout.Tip(bounds, shape), stroke, fill);
                else
                    DiagramShapeLibrary.Find(shape.Kind)!.Draw(context, bounds, stroke, fill);
            }
            // Mirroring the outline must keep the label readable.
            var center=bounds.Center;
            using var textTransform=context.PushTransform(Matrix.CreateTranslation(-center.X,-center.Y)*
                Matrix.CreateRotation(shape.Rotation*Math.PI/180)*Matrix.CreateTranslation(center.X,center.Y));
            using var clip = context.PushClip(bounds.Deflate(1));
            using var text = new TextLayout(shape.Text, Typography.BodyTypeface, shape.FontSize, ShapeColor(shape.TextColor),
                textAlignment: shape.HorizontalAlignment switch { "left" => TextAlignment.Left, "right" => TextAlignment.Right, _ => TextAlignment.Center },
                textWrapping: shape.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, maxWidth: Math.Max(1,shape.Width - 8));
            var y = shape.VerticalAlignment switch
            {
                "top" => shape.Y + 4,
                "bottom" => shape.Y + Math.Max(4,shape.Height-text.Height-4),
                _ => shape.Y + (shape.Height - text.Height) / 2
            };
            text.Draw(context,new Point(shape.X+4,y));
        }
    }

    public static Rect ContentBounds(DiagramDocument document)
    {
        var findShape = DiagramStructure.IndexShapes(document);
        Rect? bounds = null;
        foreach (var (shape, _) in VisibleShapes(document, findShape))
        {
            var rect = VisualBounds(shape);
            bounds = bounds?.Union(rect) ?? rect;
        }
        foreach (var (connector, start, end) in VisibleConnectors(document, findShape))
        {
            var rect = DiagramConnectorDrawing.Bounds(connector, DiagramConnectorGeometry.Route(connector, start, end));
            bounds = bounds?.Union(rect) ?? rect;
        }
        return bounds ?? new Rect(0, 0, 160, 100);
    }

    private static IEnumerable<(DiagramRectangle Shape, int Depth)> VisibleShapes(DiagramDocument document,
        Func<string, DiagramRectangle?> findShape)
    {
        foreach (var shape in document.Shapes)
        {
            var depth = 0;
            bool visible = true;
            foreach (var ancestor in DiagramStructure.Ancestors(shape, findShape))
            {
                if (findShape(ancestor)?.Collapsed == true)
                {
                    visible = false;
                    break;
                }
                depth++;
            }
            if (visible) yield return (shape, depth);
        }
    }

    private static IEnumerable<(DiagramConnector Connector, DiagramRectangle? Start, DiagramRectangle? End)> VisibleConnectors(
        DiagramDocument document, Func<string, DiagramRectangle?> findShape)
    {
        foreach (var connector in document.Connectors)
        {
            var start = DiagramStructure.Representative(connector.Start.ShapeId, findShape);
            var end = DiagramStructure.Representative(connector.End.ShapeId, findShape);
            if (DiagramStructure.Visible(connector, start, end)) yield return (connector, start, end);
        }
    }

    public static byte[] RenderPng(DiagramDocument document, int scale = 1)
    {
        // Validate before allocating a render surface. PNG never becomes a stored asset.
        document.Validate();
        var bounds = ContentBounds(document);
        if (document.Shapes.Count != 0 || document.Connectors.Count != 0) bounds = bounds.Inflate(16);
        var width = (int)Math.Ceiling(bounds.Width * scale);
        var height = (int)Math.Ceiling(bounds.Height * scale);
        if (width > 8192 || height > 8192 || (long)width * height > 32000000)
            throw new InvalidOperationException("出力画像が大きすぎます。図形を近づけるか、図面を小さくしてください。");
        var visual = new DiagramPngSurface(document, bounds.TopLeft, scale);
        visual.Measure(new Size(width, height));
        visual.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(visual);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private sealed class DiagramPngSurface(DiagramDocument document, Point origin, int scale) : Control
    {
        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
            using var transform = context.PushTransform(
                Matrix.CreateTranslation(-origin.X, -origin.Y) * Matrix.CreateScale(scale, scale));
            Draw(context, document);
        }
    }
}
