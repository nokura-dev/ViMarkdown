using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public static partial class DiagramRenderer
{
    public const string UrlPrefix = "diagram://";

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

    public static Rect VisualBounds(DiagramRectangle shape) => DiagramStructure.DisplayBounds(shape).TransformToAABB(ShapeTransform(shape));

    public static void Draw(DrawingContext context, DiagramDocument document)
    {
        foreach(var parent in document.Shapes.Where(s=>DiagramStructure.IsContainer(s) && DiagramStructure.Visible(document,s)).OrderBy(s=>DiagramStructure.Ancestors(document,s).Count()))
            using(context.PushTransform(ShapeTransform(parent)))DrawStructure(context,document,parent,DiagramStructure.DisplayBounds(parent));
        foreach(var connector in document.Connectors.Where(c=>DiagramStructure.Visible(document,c))) DiagramConnectorGeometry.Draw(context,document,connector);
        foreach (var shape in document.Shapes.Where(s=>DiagramStructure.Visible(document,s)).OrderBy(s=>DiagramStructure.Ancestors(document,s).Count()))
        {
            if(shape.Kind=="group" || DiagramStructure.IsContainer(shape))continue;
            var bounds = DiagramStructure.DisplayBounds(shape);
            using (context.PushTransform(ShapeTransform(shape)))
            {
                if(DrawStructure(context,document,shape,bounds))continue;
                DiagramShapeLibrary.Find(shape.Kind)!.Draw(context,bounds);
            }
            // Mirroring the outline must keep the label readable.
            var center=bounds.Center;
            using var textTransform=context.PushTransform(Matrix.CreateTranslation(-center.X,-center.Y)*
                Matrix.CreateRotation(shape.Rotation*Math.PI/180)*Matrix.CreateTranslation(center.X,center.Y));
            using var clip = context.PushClip(bounds.Deflate(1));
            using var text = new TextLayout(shape.Text, Typography.BodyTypeface, shape.FontSize, WorkspaceColors.Text,
                textAlignment: shape.HorizontalAlignment switch { "left" => TextAlignment.Left, "right" => TextAlignment.Right, _ => TextAlignment.Center },
                textWrapping: shape.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, maxWidth: Math.Max(1,shape.Width - 8));
            var y = shape.VerticalAlignment switch
            {
                "top" => shape.Y + 4,
                "bottom" => shape.Y + Math.Max(4,shape.Height-text.Height-4),
                _ => shape.Y + Math.Max(4,(shape.Height-text.Height)/2)
            };
            text.Draw(context,new Point(shape.X+4,y));
        }
    }

    public static Rect ContentBounds(DiagramDocument document)
    {
        var rectangles=document.Shapes.Where(s=>DiagramStructure.Visible(document,s)).Select(VisualBounds).Concat(document.Connectors.Where(c=>DiagramStructure.Visible(document,c)).Select(c=>DiagramConnectorGeometry.Bounds(document,c))).ToArray();
        return rectangles.Length==0 ? new Rect(0,0,160,100) : rectangles.Aggregate((a,b)=>a.Union(b));
    }

    public static byte[] RenderPng(DiagramDocument document)
    {
        // Validate before allocating a render surface. PNG never becomes a stored asset.
        _ = document.ToJson();
        var bounds = document.Shapes.Count==0 && document.Connectors.Count==0 ? ContentBounds(document) : ContentBounds(document).Inflate(16);
        var width = (int)Math.Ceiling(bounds.Width);
        var height = (int)Math.Ceiling(bounds.Height);
        if (width > 8192 || height > 8192 || (long)width * height > 32000000)
            throw new InvalidOperationException("出力画像が大きすぎます。図形を近づけるか、図面を小さくしてください。");
        var visual = new DiagramPngSurface(document, bounds.TopLeft);
        visual.Measure(new Size(width, height));
        visual.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(visual);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private sealed class DiagramPngSurface(DiagramDocument document, Point origin) : Control
    {
        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
            using var transform = context.PushTransform(Matrix.CreateTranslation(-origin.X,-origin.Y));
            Draw(context, document);
        }
    }
}
