using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public sealed partial class RichTextLayout
{
    // Measure an atomic object and reserve its display lines. Diagnostics and
    // images retain their exact height; other objects occupy whole body lines.
    private (ObjectLayout Layout, int Lines) CreateObjectLayout(DisplayUnit unit, int offset, double objectLineHeight,
        Func<string, byte[]?>? imageResolver, double lineHeight, Func<string, D2Result?>? d2Resolver)
    {
        var cells = new List<(RichTextLayout Layout, Rect Rect)>();
        Bitmap? bitmap = null;
        var imageSize = default(Size);
        var tableSize = default(Size);
        double minimumTableWidth = 0;
        double height = 84;
        string? error = null;
        var pending = false;
        if (unit.Table is { Count: > 0 } rows)
        {
            var columns = Math.Max(1, rows.Max(r => r.Count));
            var minimumCellWidth = CellPaddingX * 2 + Typography.Body;
            minimumTableWidth = columns * minimumCellWidth;
            var columnWidths = Enumerable.Repeat(minimumCellWidth, columns).ToArray();
            var measureWidth = Math.Max(1, _width - CellPaddingX * 2);
            foreach (var row in rows)
                for (var i = 0; i < row.Count; i++)
                {
                    using var cell = new RichTextLayout(row[i], measureWidth, imageResolver, lineHeight, d2Resolver,
                        wrapping: TextWrapping.NoWrap);
                    var contentWidth = cell.Layout.WidthIncludingTrailingWhitespace;
                    foreach (var obj in cell._objects)
                        contentWidth = Math.Max(contentWidth, obj.Image is not null ? ImageLeftPadding + obj.ImageSize.Width
                            : obj.Error is not null ? measureWidth : obj.TableSize.Width);
                    columnWidths[i] = Math.Max(columnWidths[i], Math.Ceiling(contentWidth) + CellPaddingX * 2);
                }

            var preferredWidth = columnWidths.Sum();
            var tableWidth = Math.Min(preferredWidth, _width);
            if (_tableWidths?.TryGetValue(unit.Start, out var temporaryWidth) == true)
                tableWidth = Math.Clamp(temporaryWidth, Math.Min(minimumTableWidth, _width), _width);
            if (tableWidth < preferredWidth)
            {
                // Keep columns that already fit and share the remaining width
                // among the longer columns so that their contents wrap first.
                var remainingWidth = tableWidth;
                var remainingColumns = columns;
                foreach (var i in Enumerable.Range(0, columns).OrderBy(i => columnWidths[i]))
                {
                    columnWidths[i] = Math.Min(columnWidths[i], remainingWidth / remainingColumns);
                    remainingWidth -= columnWidths[i];
                    remainingColumns--;
                }
            }
            else if (tableWidth > preferredWidth)
            {
                var extraPerColumn = (tableWidth - preferredWidth) / columns;
                for (var i = 0; i < columns; i++)
                    columnWidths[i] += extraPerColumn;
            }
            height = 0;
            foreach (var row in rows)
            {
                var layouts = row.Select((c, i) => new RichTextLayout(c, Math.Max(1, columnWidths[i] - CellPaddingX * 2),
                    imageResolver, lineHeight, d2Resolver, unit.Alignments?.ElementAtOrDefault(i) ?? TextAlignment.Left)).ToArray();
                var rowHeight = layouts.Select(l => l.Height).DefaultIfEmpty(objectLineHeight).Max() + CellPaddingY * 2;
                double left = 0;
                for (var i = 0; i < layouts.Length; i++)
                {
                    cells.Add((layouts[i], new Rect(left, height, columnWidths[i], rowHeight)));
                    left += columnWidths[i];
                }
                height += rowHeight;
            }
            tableSize = new Size(tableWidth, height);
        }
        else if (unit.Rule) height = objectLineHeight;
        else
        {
            try
            {
                var result = unit.D2Code is null ? null : d2Resolver?.Invoke(unit.D2Code);
                pending = unit.D2Code is not null && result is null;
                error = unit.D2Code is null ? null : result?.Error ?? (result?.Png is null ? "D2を描画中…" : null);
                var data = unit.D2Code is null ? imageResolver?.Invoke(unit.ImageUrl!) : result?.Png;
                if (data is not null) bitmap = new Bitmap(new MemoryStream(data));
                if (bitmap is not null)
                {
                    var maximumHeight = unit.D2Code is not null || DiagramRenderer.IdFromUrl(unit.ImageUrl) is not null
                        ? 336.0 : double.PositiveInfinity;
                    imageSize = ImageContent.DisplaySize(bitmap, data!, Math.Max(1, _width - ImageLeftPadding), maximumHeight);
                    if (_imageWidths?.TryGetValue(unit.Start, out var temporaryWidth) == true)
                    {
                        var width = Math.Clamp(temporaryWidth, 1, Math.Max(1, _width - ImageLeftPadding));
                        imageSize = new Size(width, width * bitmap.PixelSize.Height / bitmap.PixelSize.Width);
                    }
                    height = imageSize.Height;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
        }
        if (error is not null && !pending)
        {
            using var label = new TextLayout(error, Typography.BodyTypeface, Typography.Diagnostic, WorkspaceColors.Diagnostic,
                textWrapping: TextWrapping.Wrap, maxWidth: Math.Max(1, _width - 16));
            height = label.Height + objectLineHeight;
        }
        var objectLines = (int)Math.Ceiling(height / objectLineHeight);
        if (error is null && bitmap is null)
            height = objectLines * objectLineHeight;
        return (new(unit, offset, height, bitmap, imageSize, cells, error, pending, tableSize, minimumTableWidth), objectLines);
    }

    public DisplayUnit? ImageAt(Point point)
    {
        foreach (var obj in _objects)
        {
            if (obj.Unit.Table is not null)
            {
                foreach (var (cell, bounds) in obj.Cells)
                {
                    var image = cell.ImageAt(point - CellOrigin(obj, cell, bounds));
                    if (image is not null) return image;
                }
            }
            else if (obj.Image is not null &&
                new Rect(new Point(ImageLeftPadding, obj.Top), obj.ImageSize).Contains(point))
                return obj.Unit;
        }
        return null;
    }

    internal readonly record struct ResizeTarget(int Offset, Rect Bounds, bool IsTable, double MinimumWidth);

    internal IEnumerable<ResizeTarget> ResizableObjects()
    {
        foreach (var obj in _objects)
        {
            if (obj.TableSize.Width > 0)
                yield return new ResizeTarget(obj.Unit.Start, new Rect(new Point(0, obj.Top), obj.TableSize),
                    IsTable: true, MinimumWidth: obj.MinimumTableWidth);
            else if (obj.Image is not null && obj.Error is null &&
                (obj.Unit.ImageUrl is not null || obj.Unit.D2Code is not null))
                yield return new ResizeTarget(obj.Unit.Start, new Rect(new Point(ImageLeftPadding, obj.Top), obj.ImageSize),
                    IsTable: false, MinimumWidth: 32);
        }
    }
}
