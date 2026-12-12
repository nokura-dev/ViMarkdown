using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public sealed partial class RichTextLayout
{
    private readonly Dictionary<string, Geometry> _checkboxShapes = [];
    private readonly Dictionary<int, double> _checkboxLabelCenters = [];
    private readonly List<MappedUnit> _inlineCode = [];
    private readonly List<MappedUnit> _checkboxes = [];
    private readonly List<MappedUnit> _headingRules = [];
    private readonly IReadOnlyList<Rect> _codeBlockBackgrounds;
    private const double InlineCodeHorizontalPadding = 4;
    private const double CodeBlockLeftPadding = 8;
    // MigMix 1M uses half an em per half-width code character.
    private const double CodeBlockRightPadding = 4 * Typography.Code / 2;

    private IReadOnlyList<Rect> MeasureCodeBlockBackgrounds()
    {
        var backgrounds = new List<Rect>();
        var blocks = _mapping.Where(item => item.Unit.CodeBlockStart.HasValue)
            .GroupBy(item => item.Unit.CodeBlockStart);
        foreach (var block in blocks)
        {
            var left = double.PositiveInfinity;
            var right = double.NegativeInfinity;
            foreach (var row in block.Where(item => item.Unit.Code).GroupBy(item => DisplayLine(item.Start)))
            {
                var start = row.First().Start;
                var last = row.Last();
                foreach (var bounds in Layout.TextLines[row.Key].GetTextBounds(start, last.Start + last.Length - start))
                {
                    left = Math.Min(left, bounds.Rectangle.Left);
                    right = Math.Max(right, bounds.Rectangle.Right);
                }
            }
            if (right <= left) continue;
            var firstLine = DisplayLine(block.First().Start);
            var lastLine = DisplayLine(block.Last().Start);
            var top = _lineTops[firstLine];
            backgrounds.Add(new Rect(left - CodeBlockLeftPadding, top,
                right - left + CodeBlockLeftPadding + CodeBlockRightPadding,
                _lineTops[lastLine] + _lineHeights[lastLine] - top));
        }
        return backgrounds;
    }

    public void DrawBackground(DrawingContext context, Rect? viewport = null)
    {
        foreach (var rect in _codeBlockBackgrounds)
            if (Visible(rect.Top, rect.Height, viewport))
                context.FillRectangle(WorkspaceColors.CodeBackground, rect);
        foreach (var item in _inlineCode)
        {
            var first = DisplayLine(item.Start);
            var last = DisplayLine(item.Start + Math.Max(0, item.Length - 1));
            if (!Visible(_lineTops[first], _lineTops[last] + _lineHeights[last] - _lineTops[first], viewport)) continue;
            foreach (var rect in TextRangeBounds(item.Start, item.Length))
                if (Visible(rect.Top, rect.Height, viewport))
                    context.FillRectangle(WorkspaceColors.CodeBackground,
                        new Rect(rect.X - InlineCodeHorizontalPadding, rect.Y,
                            rect.Width + 2 * InlineCodeHorizontalPadding, rect.Height));
        }
        foreach (var obj in _objects.Where(o => o.Unit.Table is not null && Visible(o.Top, o.Height, viewport)))
            foreach (var (cell, bounds) in obj.Cells)
            {
                var origin = CellOrigin(obj, cell, bounds);
                using (context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y)))
                    cell.DrawBackground(context, viewport?.Translate(-origin));
            }
    }

    public void Draw(DrawingContext context, Rect? viewport = null)
    {
        for (var i = 0; i < Layout.TextLines.Count; i++)
            if (Visible(_lineTops[i], _lineHeights[i], viewport))
                Layout.TextLines[i].Draw(context, new Point(0, _lineTops[i]));
        foreach (var item in _checkboxes)
        {
            var index = DisplayLine(item.Start);
            if (!Visible(_lineTops[index], _lineHeights[index], viewport)) continue;
            if (!_checkboxShapes.TryGetValue(item.Unit.Text, out var shape))
            {
                using var label = new TextLayout(item.Unit.Text, Typography.BodyTypeface, item.Unit.Size, WorkspaceColors.Text);
                var glyph = label.TextLines[0].TextRuns.OfType<ShapedTextRun>().First();
                _checkboxShapes[item.Unit.Text] = shape = glyph.GlyphRun.BuildGeometry();
            }
            if (!_checkboxLabelCenters.TryGetValue(item.Start, out var labelCenter))
            {
                labelCenter = TextInkAlignment.CenterYAfter(Layout.TextLines[index], item.Start + item.Length);
                _checkboxLabelCenters[item.Start] = labelCenter;
            }
            var center = new Point(TextBounds(item.Start).Center.X, _lineTops[index] + labelCenter);
            var translation = center - shape.Bounds.Center;
            using (context.PushTransform(Matrix.CreateTranslation(translation.X, translation.Y)))
                context.DrawGeometry(WorkspaceColors.Text, null, shape);
        }
        foreach (var heading in _headingRules)
        {
            var thickness = heading.Unit.HeadingRuleThickness;
            var index = DisplayLine(heading.Start);
            var y = _lineTops[index] + _lineHeights[index] - thickness / 2;
            if (!Visible(y, thickness, viewport)) continue;
            context.DrawLine(new Pen(WorkspaceColors.Divider, thickness), new Point(0, y), new Point(_width, y));
        }
        foreach (var obj in _objects)
        {
            if (!Visible(obj.Top, obj.Height, viewport)) continue;
            var top = obj.Top;
            if (obj.Unit.Rule)
                context.DrawLine(new Pen(WorkspaceColors.Divider, 1), new Point(0, top + obj.Height / 2), new Point(_width, top + obj.Height / 2));
            else if (obj.Unit.Table is not null)
            {
                foreach (var (cell, rect) in obj.Cells)
                {
                    var bounds = rect.Translate(new Vector(0, top));
                    context.DrawRectangle(null, new Pen(WorkspaceColors.Divider), bounds);
                    var origin = CellOrigin(obj, cell, rect);
                    using (context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y)))
                        cell.Draw(context, viewport?.Translate(-origin));
                }
            }
            else if (obj.Image is { } image)
            {
                context.DrawImage(image, new Rect(new Point(ImageLeftPadding, top), obj.ImageSize));
            }
            else
            {
                using var label = new TextLayout(obj.Error ?? "[画像を読み込めません]", Typography.BodyTypeface, Typography.Diagnostic, WorkspaceColors.Diagnostic,
                    textWrapping: TextWrapping.Wrap, maxWidth: Math.Max(1, _width - 16));
                label.Draw(context, new Point(8, top + (obj.Pending || obj.Error is null ? 8 : 0)));
            }
        }
    }

}
