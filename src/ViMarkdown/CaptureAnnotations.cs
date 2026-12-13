using Avalonia;
using SkiaSharp;

namespace ViMarkdown;

internal enum CaptureTool { Select, Arrow, Line, Rectangle, Text, Highlight, Fill, Mosaic, Freehand, Ellipse }

internal sealed record CaptureAnnotation(CaptureTool Tool, Point[] Points, string Color, int Width,
    string Text = "", int BlockSize = 6, int FontSize = 64)
{
    internal Rect Bounds => ShapeGeometry.Bounds(Points);
    internal bool HasEndpoints => Tool is CaptureTool.Arrow or CaptureTool.Line;
}

internal sealed record CaptureEdit(PixelSize Size, CaptureAnnotation[] Annotations, Rect? SourceRegion = null)
{
    private const int HighlightWidthMultiplier = 2;
    private const double ArrowHeadLengthMultiplier = 3.3;
    private const double ArrowHeadHalfWidthRatio = .64;
    private const int MosaicPixelsPerLevel = 4;

    internal CaptureEdit Crop(PixelRect crop)
    {
        var selected = new Rect(crop.X / (double)Size.Width, crop.Y / (double)Size.Height,
            crop.Width / (double)Size.Width, crop.Height / (double)Size.Height);
        var source = SourceRegion ?? new Rect(0, 0, 1, 1);
        var region = new Rect(source.X + selected.X * source.Width, source.Y + selected.Y * source.Height,
            selected.Width * source.Width, selected.Height * source.Height);

        bool TouchesCrop(Rect bounds) => bounds.Right >= selected.Left && bounds.Left <= selected.Right &&
            bounds.Bottom >= selected.Top && bounds.Top <= selected.Bottom;
        var annotations = Annotations.Where(mark =>
                TouchesCrop(mark.Bounds.Inflate(mark.Width * StrokeHalfWidthMultiplier(mark.Tool) /
                    Math.Min(Size.Width, Size.Height))) ||
                AnnotationTextBounds(mark) is { } text && TouchesCrop(text))
            .Select(mark => mark with
            {
                Points = mark.Points.Select(point => new Point((point.X - selected.X) / selected.Width,
                    (point.Y - selected.Y) / selected.Height)).ToArray()
            }).ToArray();
        return new CaptureEdit(new PixelSize(crop.Width, crop.Height), annotations, region);
    }

    private static double StrokeHalfWidthMultiplier(CaptureTool tool) => tool switch
    {
        CaptureTool.Highlight => HighlightWidthMultiplier * .5,
        CaptureTool.Arrow => ArrowHeadLengthMultiplier * ArrowHeadHalfWidthRatio,
        _ => .5
    };

    internal void DrawBase(SKCanvas canvas, SKBitmap input, SKPaint paint, bool alreadyCropped = false)
    {
        var dest = new SKRect(0, 0, Size.Width, Size.Height);
        if (alreadyCropped || SourceRegion is not { } region)
            canvas.DrawBitmap(input, dest, paint);
        else
            canvas.DrawBitmap(input, new SKRect((float)(region.Left * input.Width), (float)(region.Top * input.Height),
                (float)(region.Right * input.Width), (float)(region.Bottom * input.Height)), dest, paint);
    }

    internal byte[] Render(byte[] original, PixelSize originalSize)
    {
        if (Size == originalSize && Annotations.Length == 0 && SourceRegion is null) return original;
        using var input = SKBitmap.Decode(original) ?? throw new InvalidOperationException("撮影画像を読み込めません。");
        using var bitmap = new SKBitmap(Size.Width, Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (bitmap.GetPixels() == IntPtr.Zero) throw new InvalidOperationException("画像用のメモリを確保できません。");
        Draw(input, bitmap);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("画像をPNGに変換できません。");
        return png.ToArray();
    }

    internal void Draw(SKBitmap input, SKBitmap bitmap, double styleScale = 1, bool preview = false)
    {
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = preview ? SKFilterQuality.Low : SKFilterQuality.High };
        DrawBase(canvas, input, paint, alreadyCropped: preview);

        foreach (var mark in Annotations)
        {
            var bounds = mark.Bounds;
            var lineWidth = (float)(mark.Width * styleScale);
            var rect = new SKRect((float)(bounds.X * Size.Width), (float)(bounds.Y * Size.Height),
                (float)(bounds.Right * Size.Width), (float)(bounds.Bottom * Size.Height));
            paint.IsAntialias = true;
            paint.Color = SKColor.Parse(mark.Color);
            paint.StrokeWidth = lineWidth;
            paint.StrokeCap = SKStrokeCap.Round;
            paint.Style = SKPaintStyle.Stroke;
            SKPoint Map(Point p) => new((float)(p.X * Size.Width), (float)(p.Y * Size.Height));

            switch (mark.Tool)
            {
                case CaptureTool.Rectangle:
                    canvas.DrawRect(rect, paint);
                    break;
                case CaptureTool.Ellipse:
                    canvas.DrawOval(rect, paint);
                    break;
                case CaptureTool.Fill:
                    paint.Style = SKPaintStyle.Fill;
                    paint.IsAntialias = false;
                    canvas.DrawRect(rect, paint);
                    break;
                case CaptureTool.Line:
                    canvas.DrawLine(Map(mark.Points[0]), Map(mark.Points[^1]), paint);
                    break;
                case CaptureTool.Arrow:
                    DrawTaperedArrow(canvas, paint, Map(mark.Points[0]), Map(mark.Points[^1]), lineWidth);
                    break;
                case CaptureTool.Highlight:
                case CaptureTool.Freehand:
                    if (mark.Tool == CaptureTool.Highlight)
                    {
                        paint.Color = paint.Color.WithAlpha(110);
                        paint.StrokeWidth = lineWidth * HighlightWidthMultiplier;
                    }
                    paint.StrokeJoin = SKStrokeJoin.Round;
                    if (mark.Points.All(point => point == mark.Points[0]))
                    {
                        canvas.DrawPoint(Map(mark.Points[0]), paint);
                        break;
                    }
                    using (var path = new SKPath())
                    {
                        path.MoveTo(Map(mark.Points[0]));
                        foreach (var point in mark.Points.Skip(1)) path.LineTo(Map(point));
                        canvas.DrawPath(path, paint);
                    }
                    break;
                case CaptureTool.Mosaic:
                    DrawMosaic(canvas, bitmap, paint, rect,
                        Math.Max(1, (int)Math.Round(mark.BlockSize * MosaicPixelsPerLevel * styleScale)));
                    break;
            }
            if (!string.IsNullOrWhiteSpace(mark.Text)) DrawAnnotationText(canvas, mark, styleScale);
        }
        canvas.Flush();
    }

    private static void DrawMosaic(SKCanvas canvas, SKBitmap bitmap, SKPaint paint, SKRect rect, int blockSize)
    {
        if (blockSize <= 1) return;
        var left = Math.Clamp((int)Math.Floor(rect.Left), 0, bitmap.Width);
        var top = Math.Clamp((int)Math.Floor(rect.Top), 0, bitmap.Height);
        var right = Math.Clamp((int)Math.Ceiling(rect.Right), left, bitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(rect.Bottom), top, bitmap.Height);
        canvas.Flush();
        // Both the export bitmap and the gesture preview use premultiplied BGRA8888.
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        paint.Style = SKPaintStyle.Fill;
        paint.IsAntialias = false;
        paint.BlendMode = SKBlendMode.Src;
        for (var y = top; y < bottom; y += blockSize)
        for (var x = left; x < right; x += blockSize)
        {
            var xEnd = Math.Min(right, x + blockSize);
            var yEnd = Math.Min(bottom, y + blockSize);
            int blue = 0, green = 0, red = 0, alpha = 0;
            for (var row = y; row < yEnd; row++)
            {
                var offset = row * stride + 4 * x;
                for (var column = x; column < xEnd; column++, offset += 4)
                {
                    blue += pixels[offset];
                    green += pixels[offset + 1];
                    red += pixels[offset + 2];
                    alpha += pixels[offset + 3];
                }
            }
            var count = (xEnd - x) * (yEnd - y);
            paint.Color = alpha == 0 ? SKColors.Transparent : new SKColor(
                (byte)((red * 255 + alpha / 2) / alpha),
                (byte)((green * 255 + alpha / 2) / alpha),
                (byte)((blue * 255 + alpha / 2) / alpha),
                (byte)((alpha + count / 2) / count));
            canvas.DrawRect(new SKRect(x, y, xEnd, yEnd), paint);
        }
        paint.BlendMode = SKBlendMode.SrcOver;
    }

    private static void DrawTaperedArrow(SKCanvas canvas, SKPaint paint, SKPoint start, SKPoint tip, double lineWidth)
    {
        var vector = new Vector(tip.X - start.X, tip.Y - start.Y);
        var length = vector.Length;
        if (length < .001) return;

        var along = vector / length;
        var across = new Vector(-along.Y, along.X);
        var width = Math.Min(lineWidth, length / 6);
        var tailHalfWidth = width * .09;
        var neckHalfWidth = width * .55;
        var headLength = width * ArrowHeadLengthMultiplier;
        var headHalfWidth = headLength * ArrowHeadHalfWidthRatio;
        var wingX = length - headLength;
        var neckX = length - headLength * .73;
        var rounding = width * .34;

        SKPoint At(double x, double y) =>
            new((float)(start.X + along.X * x + across.X * y),
                (float)(start.Y + along.Y * x + across.Y * y));

        using var path = new SKPath();
        path.MoveTo(At(tailHalfWidth, tailHalfWidth));
        path.LineTo(At(neckX, neckHalfWidth));
        path.LineTo(At(wingX + rounding * .45, headHalfWidth - rounding));
        path.QuadTo(At(wingX - rounding * .45, headHalfWidth + rounding * .55),
            At(wingX + rounding, headHalfWidth - rounding * .55));
        path.LineTo(tip);
        path.LineTo(At(wingX + rounding, -headHalfWidth + rounding * .55));
        path.QuadTo(At(wingX - rounding * .45, -headHalfWidth - rounding * .55),
            At(wingX + rounding * .45, -headHalfWidth + rounding));
        path.LineTo(At(neckX, -neckHalfWidth));
        path.LineTo(At(tailHalfWidth, -tailHalfWidth));
        path.QuadTo(At(-tailHalfWidth, 0), At(tailHalfWidth, tailHalfWidth));
        path.Close();
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawPath(path, paint);
    }

    private static string[] TextLines(string text) => text.Replace("\r", "").Split('\n');

    private static SKPaint CreateTextPaint(CaptureAnnotation mark, double styleScale, SKTypeface? typeface)
    {
        var color = SKColor.Parse(mark.Color);
        if (mark.Tool == CaptureTool.Fill)
            color = ContrastColor(color);

        return new SKPaint
        {
            Typeface = typeface ?? SKTypeface.Default,
            FakeBoldText = typeface is null,
            TextSize = (float)(mark.FontSize * styleScale),
            Color = color,
            IsAntialias = true
        };
    }

    private static SKColor ContrastColor(SKColor color) =>
        color.Red * 299 + color.Green * 587 + color.Blue * 114 > 140_000 ? SKColors.Black : SKColors.White;

    private static Rect MeasureTextBounds(CaptureAnnotation mark, SKPaint paint)
    {
        var baseline = -paint.FontMetrics.Ascent;
        Rect? measured = null;
        foreach (var line in TextLines(mark.Text))
        {
            var ink = new SKRect();
            paint.MeasureText(line, ref ink);
            if (!ink.IsEmpty)
            {
                var bounds = new Rect(ink.Left, ink.Top + baseline, ink.Width, ink.Height);
                measured = measured?.Union(bounds) ?? bounds;
            }
            baseline += paint.FontSpacing;
        }
        return measured ?? default;
    }

    private Point TextOrigin(CaptureAnnotation mark, Rect ink, double styleScale)
    {
        Point Map(Point p) => new(p.X * Size.Width, p.Y * Size.Height);
        var start = Map(mark.Points[0]);
        if (mark.Tool == CaptureTool.Text) return start;

        var center = Map(mark.Bounds.Center);
        var placement = new Point(center.X - ink.Width / 2, center.Y - ink.Height / 2);
        if (mark.HasEndpoints)
        {
            var direction = Map(mark.Points[^1]) - start;
            var gap = (mark.Width / 2.0 + 16) * styleScale;
            placement = Math.Abs(direction.X) >= Math.Abs(direction.Y)
                ? new Point(direction.X >= 0 ? start.X - gap - ink.Width : start.X + gap, start.Y - ink.Height / 2)
                : new Point(start.X - ink.Width / 2, direction.Y >= 0 ? start.Y - gap - ink.Height : start.Y + gap);
            // At the canvas edge, move the label sideways rather than covering the line.
            if (placement.X < 0 || placement.X + ink.Width > Size.Width ||
                placement.Y < 0 || placement.Y + ink.Height > Size.Height)
            {
                placement = Math.Abs(direction.X) >= Math.Abs(direction.Y)
                    ? new Point(start.X - ink.Width / 2, start.Y >= ink.Height + gap ? start.Y - gap - ink.Height : start.Y + gap)
                    : new Point(start.X >= ink.Width + gap ? start.X - gap - ink.Width : start.X + gap, start.Y - ink.Height / 2);
            }
        }

        return new Point(Math.Clamp(placement.X, 0, Math.Max(0, Size.Width - ink.Width)) - ink.X,
            Math.Clamp(placement.Y, 0, Math.Max(0, Size.Height - ink.Height)) - ink.Y);
    }

    internal Rect? AnnotationTextBounds(CaptureAnnotation mark)
    {
        if (string.IsNullOrWhiteSpace(mark.Text)) return null;
        using var typeface = LoadTypeface();
        using var paint = CreateTextPaint(mark, 1, typeface);
        var ink = MeasureTextBounds(mark, paint);
        var origin = TextOrigin(mark, ink, 1);
        return new Rect((ink.X + origin.X) / Size.Width, (ink.Y + origin.Y) / Size.Height,
            ink.Width / Size.Width, ink.Height / Size.Height);
    }

    internal Rect? AnnotationTextSelectionBounds(CaptureAnnotation mark)
    {
        if (string.IsNullOrWhiteSpace(mark.Text)) return null;
        using var typeface = LoadTypeface();
        using var paint = CreateTextPaint(mark, 1, typeface);
        var ink = MeasureTextBounds(mark, paint);
        var origin = TextOrigin(mark, ink, 1);
        var lines = TextLines(mark.Text);
        var width = lines.Max(line => paint.MeasureText(line.TrimEnd()));
        var metrics = paint.FontMetrics;
        var height = metrics.Descent - metrics.Ascent + (lines.Length - 1) * paint.FontSpacing;
        var layout = new Rect(0, 0, width, height).Union(ink);
        return new Rect((origin.X + layout.X) / Size.Width, (origin.Y + layout.Y) / Size.Height,
            layout.Width / Size.Width, layout.Height / Size.Height);
    }

    private void DrawAnnotationText(SKCanvas canvas, CaptureAnnotation mark, double styleScale)
    {
        using var typeface = LoadTypeface();
        using var paint = CreateTextPaint(mark, styleScale, typeface);
        var origin = TextOrigin(mark, MeasureTextBounds(mark, paint), styleScale);
        canvas.Save();
        try
        {
            canvas.Translate((float)origin.X, (float)origin.Y);
            var y = -paint.FontMetrics.Ascent;
            foreach (var line in TextLines(mark.Text))
            {
                canvas.DrawText(line, 0, y, paint);
                y += paint.FontSpacing;
            }
        }
        finally { canvas.Restore(); }
    }

    private static SKTypeface? LoadTypeface()
    {
        foreach (var folder in new[] { Path.Combine(AppContext.BaseDirectory, "Fonts"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Fonts")) })
        {
            foreach (var path in new[] { Path.Combine(folder, "migmix-1m-bold.ttf"),
                Path.Combine(folder, "MigMix1M", "migmix-1m-bold.ttf") })
                if (File.Exists(path) && SKTypeface.FromFile(path) is { } typeface) return typeface;
        }
        return null;
    }
}
