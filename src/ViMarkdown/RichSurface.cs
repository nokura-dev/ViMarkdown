using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ViMarkdown;

public sealed class RichSurface : Control
{
    private double _bodyLineHeight = double.NaN;
    public double BodyLineHeight
    {
        get => _bodyLineHeight;
        set
        {
            if (_bodyLineHeight.Equals(value)) return;
            _bodyLineHeight = value;
            ResetLayout();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }
    private Thickness _contentPadding = new(24);
    public Thickness ContentPadding
    {
        get => _contentPadding;
        set
        {
            if (_contentPadding == value) return;
            _contentPadding = value;
            ResetLayout();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }
    // All drawing, hit testing, selection and scrolling share this origin.
    public Point ContentOrigin
    {
        get
        {
            var layout = _layout ?? EnsureLayout(Bounds.Width > 0 ? Bounds.Width : 900);
            var inset = layout.FirstLineInkInset;
            return new Point(ContentPadding.Left - inset.X, ContentPadding.Top - inset.Y);
        }
    }
    private static readonly IBrush BackgroundBrush = WorkspaceColors.Editor;
    private static readonly IBrush SelectionBrush = WorkspaceColors.Selection;
    private IReadOnlyList<DisplayUnit> _units = [];
    private RichTextLayout? _layout;
    private string? _source;
    private DisplayNavigation _navigation = new("", []);
    private double _layoutWidth;
    private Rect? _viewport;
    private readonly Dictionary<string, D2Result> _diagrams = [];
    private int _generation;
    private readonly Dictionary<int, double> _imageWidths = [];
    private readonly Dictionary<int, double> _tableWidths = [];
    private (RichTextLayout.ResizeTarget Target, Point PointerStart)? _resize;
    private IPointer? _resizePointer;
    private static readonly Cursor ResizeCursor = new(StandardCursorType.BottomRightCorner);
    private static readonly Cursor LinkCursor = new(StandardCursorType.Hand);
    public Func<string, byte[]?>? ImageResolver { get; set; }
    public bool IsPresentation { get; set; }
    private double _presentationScale = 1;
    internal double PresentationScale
    {
        get => _presentationScale;
        set
        {
            if (_presentationScale == value) return;
            _presentationScale = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }
    public int Caret { get; set; }
    public int? Anchor { get; set; }
    public IReadOnlyList<(int Start, int End)> SearchRanges { get; set; } = [];
    public IReadOnlyList<(int Start, int End)>? SelectionRanges { get; set; }
    public event Action<int>? PositionPicked;
    public event Action<int>? TaskToggled;
    public event Action<byte[]>? ImageCopyRequested;
    public event Action<string>? ImageEditRequested;
    public event Action<string>? DiagramEditRequested;
    public event Action<int>? DiagramCreateRequested;
    public event Action<int>? DiagramChooseRequested;
    public RichSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        var copyImage = new MenuItem { Header = "クリップボードへコピー", Icon = ToolbarButtons.CreateIcon("copy") };
        var editImage = new MenuItem { Header = "画像を注釈・編集", Icon = ToolbarButtons.CreateIcon("insert"), IsVisible = false };
        var editDiagram = new MenuItem { Header = "ダイアグラムを編集", Icon = ToolbarButtons.CreateIcon("diagram"), IsVisible = false };
        var chooseDiagram = new MenuItem { Header = "ダイアグラム", Icon = ToolbarButtons.CreateIcon("diagram") };
        var contextOffset=0;
        chooseDiagram.ItemsSource = DiagramPicker.CreateMenuItems(
            () => DiagramCreateRequested?.Invoke(contextOffset),
            () => DiagramChooseRequested?.Invoke(contextOffset));
        string? contextDiagram = null;
        var diagramSeparator = new Separator();
        var imageMenu = new EditorContextMenu { ItemsSource = new Control[] { copyImage, editImage, diagramSeparator, editDiagram, chooseDiagram } };
        editDiagram.Click += (_, _) => { if (contextDiagram is { } id) DiagramEditRequested?.Invoke(id); };
        byte[]? contextImage = null;
        string? contextImageUrl = null;
        editImage.Click += (_, _) =>
        {
            if (contextImageUrl is { } url) ImageEditRequested?.Invoke(url);
        };
        copyImage.Click += (_, _) =>
        {
            if (contextImage is { } data) ImageCopyRequested?.Invoke(data);
        };
        imageMenu.Closed += (_, _) => { contextImage = null; contextImageUrl = null; contextDiagram = null; };
        ContextRequested += (_, e) =>
        {
            if (IsPresentation) { e.Handled = true; return; }
            if (!e.TryGetPosition(this, out var position)) position=CaretBounds.Center;
            var point = new Point(position.X - ContentOrigin.X, position.Y - ContentOrigin.Y);
            var layout=EnsureLayout(Bounds.Width);
            contextOffset=layout.HitTest(point);
            var image = layout.ImageAt(point);
            contextImageUrl = EditableImageUrl(image);
            contextImage = image?.D2Code is { } code ? _diagrams.GetValueOrDefault(code)?.Png
                : image?.ImageUrl is { } url ? ImageResolver?.Invoke(url) : null;
            contextDiagram = DiagramRenderer.IdFromUrl(image?.ImageUrl);
            editDiagram.IsVisible = contextDiagram is not null;
            chooseDiagram.IsVisible = contextDiagram is null && image?.D2Code is null;
            copyImage.IsVisible = image is not null;
            diagramSeparator.IsVisible = image is { D2Code: null } && contextImageUrl is null && contextDiagram is null;
            editImage.IsVisible = contextImageUrl is not null;
            editImage.IsEnabled = contextImage is not null;
            copyImage.IsEnabled = contextImage is not null;
            imageMenu.Open(this);
            e.Handled = true;
        };
        EffectiveViewportChanged += (_, e) =>
        {
            if (_viewport == e.EffectiveViewport) return;
            _viewport = e.EffectiveViewport;
            InvalidateVisual();
        };
    }

    internal static string? EditableImageUrl(DisplayUnit? image) =>
        image is { D2Code: null } && WorkspaceStore.IsImageAssetUrl(image.ImageUrl) ? image.ImageUrl : null;

    // Release the previous page even when the preview is hidden in Insert mode.
    public void ClearPage()
    {
        ResetObjectSizes();
        ResetLayout();
        _source = null;
        _units = [];
        _navigation = new DisplayNavigation("", []);
        _diagrams.Clear();
        _generation++;
        SearchRanges = [];
        SelectionRanges = null;
        Anchor = null;
        Caret = 0;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void InvalidateImages()
    {
        ResetLayout();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetSource(string source)
    {
        if (_source != source)
        {
            ResetObjectSizes();
            _source = source;
            _units = Projection.Build(source);
            _navigation = new DisplayNavigation(source, _units);
            _diagrams.Clear();
            var generation = ++_generation;
            foreach (var code in _units.Where(u => u.D2Code is not null).Select(u => u.D2Code!).Distinct())
                _ = LoadDiagram(code, generation);
            ResetLayout();
            InvalidateMeasure();
        }
        InvalidateVisual();
    }

    private async Task LoadDiagram(string code, int generation)
    {
        var result = await D2Renderer.Shared.RenderAsync(code).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (generation != _generation) return;
            _diagrams[code] = result;
            ResetLayout();
            InvalidateMeasure();
            InvalidateVisual();
        });
    }

    private void ResetLayout()
    {
        _layout?.Dispose();
        _layout = null;
    }

    private RichTextLayout EnsureLayout(double width)
    {
        var textWidth = Math.Max(1, width - ContentPadding.Left - ContentPadding.Right);
        if (_layout is null || _layoutWidth != textWidth)
        {
            ResetLayout();
            _layoutWidth = textWidth;
            _layout = new RichTextLayout(_units, textWidth, ImageResolver,
                // Larger runs retain automatic height so headings and checkboxes fit.
                lineHeight: _units.All(unit => unit.Size <= Typography.Body) ? BodyLineHeight : double.NaN,
                d2Resolver: code => _diagrams.GetValueOrDefault(code), imageWidths: _imageWidths, tableWidths: _tableWidths);
        }
        return _layout;
    }

    internal double MeasurePresentationHeight(double viewportWidth, double scale)
    {
        var width = double.IsFinite(viewportWidth) ? viewportWidth / scale : 900;
        var layout = EnsureLayout(width);
        return (layout.Height + ContentOrigin.Y + ContentPadding.Bottom) * scale;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 900 * PresentationScale;
        return new Size(width, MeasurePresentationHeight(availableSize.Width, PresentationScale));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var scale = PresentationScale;
        var layout = EnsureLayout(Bounds.Width / scale);
        var origin = ContentOrigin;
        // The scroll viewport is scaled, while line and table positions are in layout coordinates.
        var visible = _viewport ?? new Rect(Bounds.Size);
        var viewport = new Rect(visible.X / scale - origin.X, visible.Y / scale - origin.Y,
            visible.Width / scale, visible.Height / scale);
        context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));
        using (context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y) * Matrix.CreateScale(scale, scale)))
        {
            layout.DrawBackground(context, viewport);
            foreach (var range in IsPresentation ? Array.Empty<(int Start, int End)>() : SearchRanges)
                foreach (var rect in layout.SelectionBounds(range.Start, range.End))
                    context.FillRectangle(WorkspaceColors.SearchMatch, rect);
            foreach (var range in SelectionRanges ?? (Anchor.HasValue ? new[] { (Anchor.Value, Caret) } : Array.Empty<(int, int)>()))
                foreach (var rect in layout.SelectionBounds(range.Item1, range.Item2))
                    context.FillRectangle(SelectionBrush, rect);
            layout.Draw(context, viewport);
            foreach (var target in layout.ResizableObjects())
                if (target.Bounds.Intersects(viewport))
                    context.DrawRectangle(WorkspaceColors.Editor, new Pen(WorkspaceColors.Accent), ResizeHandle(target.Bounds));
            if (!IsPresentation)
                context.FillRectangle(WorkspaceColors.Accent, layout.CaretBounds(Caret));
        }
    }

    public Rect CaretBounds => EnsureLayout(Bounds.Width).CaretBounds(Caret)
        .Translate(new Vector(ContentOrigin.X, ContentOrigin.Y));

    public void BringCaretIntoView()
    {
        var layout = EnsureLayout(Bounds.Width);
        var caret = layout.CaretBounds(Caret);
        var target = caret.Translate(new Vector(ContentOrigin.X, ContentOrigin.Y)).Inflate(4);
        // Include the document margins at the first/last displayed line so the
        // scrollbar reaches its endpoint rather than leaving trailing space.
        var firstLine = layout.Layout.GetLineIndexFromCharacterIndex(layout.ToDisplayOffset(Caret), false) == 0;
        if (firstLine)
            target = new Rect(target.X, 0, target.Width, target.Bottom);
        if (layout.IsOnLastContentLine(Caret))
            target = new Rect(target.X, target.Y, target.Width,
                Math.Max(target.Height, layout.Height + ContentOrigin.Y + ContentPadding.Bottom - target.Y));
        this.BringIntoView(target);
        // Fractional font metrics can leave a subpixel offset after the routed
        // request. The first line includes the top margin, so restore its exact
        // scroll endpoint rather than accumulating that rounding remainder.
        if (firstLine && this.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is { } scroll &&
            target.Height <= scroll.Viewport.Height)
            scroll.Offset = new Vector(scroll.Offset.X, 0);
    }

    public int NormalizePosition(int offset) => _navigation.Normalize(offset);

    public int PreviousDisplayedCharacter(int offset) => _navigation.PreviousInLine(offset);

    public int MoveCaretHorizontal(int offset, int direction) =>
        TryMoveInTable(offset, direction, false, out var target) ? target : _navigation.CaretHorizontal(offset, direction);

    public double NavigationX(int offset) => EnsureLayout(Bounds.Width).CaretBounds(offset).X;

    public int MoveDisplayed(int offset, string motion, int count, double? desiredX = null)
    {
        offset = _navigation.Normalize(offset);
        if (motion is "h" or "l")
        {
            for (var n = 0; n < count; n++)
                offset = TryMoveInTable(offset, motion == "h" ? -1 : 1, false, out var moved)
                    ? moved : _navigation.Horizontal(offset, motion == "h" ? -1 : 1, 1);
            return offset;
        }
        if (motion is "j" or "k")
        {
            for (var n = 0; n < count; n++)
            {
                var raw = offset;
                // Spacers and fences may map to the same visible position.
                var seen = new HashSet<int> { raw };
                while (true)
                {
                    raw = EnsureLayout(Bounds.Width).MoveVertical(raw, motion == "j" ? 1 : -1, desiredX);
                    if (!seen.Add(raw)) break;
                    var target = _navigation.Normalize(raw);
                    var layout = EnsureLayout(Bounds.Width);
                    var deltaY = layout.CaretBounds(target).Center.Y - layout.CaretBounds(offset).Center.Y;
                    if (target == offset || (motion == "j" ? deltaY <= .1 : deltaY >= -.1)) continue;
                    offset = target;
                    break;
                }
            }
            return offset;
        }
        if (motion is "0" or "^" or "$")
            return _navigation.Boundary(offset, motion == "$");
        return _navigation.Word(offset, motion[0], count);
    }

    public bool TryMoveInTable(int offset, int direction, bool vertical, out int target)
    {
        var moved = EnsureLayout(Bounds.Width).TryMoveInTable(offset, direction, vertical, out target);
        if (moved && !vertical && direction > 0)
            target = _navigation.AtOrAfter(target);
        return moved;
    }

    public int MoveVertical(int offset, int direction)
        => EnsureLayout(Bounds.Width).MoveVertical(offset, direction);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        Focus();
        var p = e.GetPosition(this);
        var layout = EnsureLayout(Bounds.Width / PresentationScale);
        var point = new Point(p.X / PresentationScale - ContentOrigin.X, p.Y / PresentationScale - ContentOrigin.Y);
        if (!IsPresentation && e.ClickCount == 2 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var image = layout.ImageAt(point);
            if (DiagramRenderer.IdFromUrl(image?.ImageUrl) is { } diagramId)
            {
                e.Handled = true;
                DiagramEditRequested?.Invoke(diagramId);
                return;
            }
            if (EditableImageUrl(image) is { } url)
            {
                e.Handled = true;
                ImageEditRequested?.Invoke(url);
                return;
            }
        }
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            foreach (var target in layout.ResizableObjects())
            {
                if (!ResizeHandle(target.Bounds).Contains(point)) continue;
                _resize = (target, p);
                _resizePointer = e.Pointer;
                e.Pointer.Capture(this);
                Cursor = ResizeCursor;
                e.Handled = true;
                return;
            }
        }
        if (IsPresentation) { e.Handled = true; return; }
        var interactive = layout.InteractiveAt(point);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && interactive?.TaskOffset is int offset)
            TaskToggled?.Invoke(offset);
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && interactive?.LinkUrl is string url &&
            MarkdownLinkLauncher.TryResolve(url, out var uri) && TopLevel.GetTopLevel(this) is { } topLevel)
        {
            _ = MarkdownLinkLauncher.OpenAsync(topLevel, uri);
        }
        else PositionPicked?.Invoke(layout.HitTest(point));
        e.Handled = true;
    }

    private static Rect ResizeHandle(Rect bounds)
        => new(bounds.Right - Math.Min(10, bounds.Width), bounds.Bottom - Math.Min(10, bounds.Height),
            Math.Min(10, bounds.Width), Math.Min(10, bounds.Height));

    public void ResetObjectSizes()
    {
        EndResize();
        _imageWidths.Clear();
        _tableWidths.Clear();
        ResetLayout();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void EndResize()
    {
        _resize = null;
        var pointer = _resizePointer;
        _resizePointer = null;
        pointer?.Capture(null);
        Cursor = null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_resize is { } drag)
        {
            var target = drag.Target;
            var delta = e.GetPosition(this) - drag.PointerStart;
            var widthDelta = delta.X;
            if (!target.IsTable)
            {
                // Project the drag onto the image diagonal to preserve its aspect ratio.
                var ratio = target.Bounds.Height / target.Bounds.Width;
                widthDelta = (delta.X + ratio * delta.Y) / (1 + ratio * ratio);
            }
            var width = target.Bounds.Width + widthDelta / PresentationScale;
            var maximum = Math.Max(1, Bounds.Width / PresentationScale - ContentPadding.Left - ContentPadding.Right - target.Bounds.Left);
            var widths = target.IsTable ? _tableWidths : _imageWidths;
            width = Math.Clamp(width, Math.Min(target.MinimumWidth, maximum), maximum);
            e.Handled = true;
            if (widths.TryGetValue(target.Offset, out var previousWidth) && previousWidth == width) return;
            widths[target.Offset] = width;
            ResetLayout();
            InvalidateMeasure();
            InvalidateVisual();
            return;
        }
        var p = e.GetPosition(this);
        var layout = EnsureLayout(Bounds.Width / PresentationScale);
        var point = new Point(p.X / PresentationScale - ContentOrigin.X, p.Y / PresentationScale - ContentOrigin.Y);
        if (layout.ResizableObjects().Any(target => ResizeHandle(target.Bounds).Contains(point)))
        {
            Cursor = ResizeCursor;
            return;
        }

        var overLink = !IsPresentation && layout.InteractiveAt(point)?.LinkUrl is string url &&
            MarkdownLinkLauncher.TryResolve(url, out _);
        Cursor = overLink ? LinkCursor : null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_resize is null) Cursor = null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_resize is null) return;
        EndResize();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndResize();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ResetObjectSizes();
        base.OnDetachedFromVisualTree(e);
    }
}
