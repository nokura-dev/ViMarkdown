using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace ViMarkdown;

internal sealed partial class ScreenCaptureEditorWindow
{
    private const double RulerSnapStep = Math.PI / 16;
    private const double RulerSnapTolerance = Math.PI / 90;
    private const double MinimumRulerWidth = 300;
    private const double RulerHandleHitRadius = 9;
    private static readonly IBrush RulerBody = new SolidColorBrush(Color.FromArgb(122, 242, 242, 242));
    private static readonly Pen RulerOutline = new(new SolidColorBrush(Color.FromArgb(205, 85, 85, 85)), 1);
    private static readonly Pen RulerEdge = new(WorkspaceColors.Muted, 1);

    private readonly DispatcherTimer _rulerAngleTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private Button _rulerButton = null!;
    private bool _rulerVisible;
    private bool _showRulerAngle;
    private Point _rulerCenter = new(.5, .55);
    private double _rulerAngle;
    private IPointer? _rulerPointer;
    private RulerDrag _rulerDrag;
    private Vector _rulerMoveOffset;
    private double _rulerRotationOffset;
    private double? _rulerWidth;
    private double _rulerResizeStartWidth;
    private double _rulerResizeStartPosition;
    private int _rulerResizeDirection;
    private RulerGuide? _strokeGuide;

    private void AddRulerButton(Panel tools)
    {
        var shortcut = OperatingSystem.IsMacOS() ? "Cmd+R" : "Ctrl+R";
        _rulerAngleTimer.Tick += (_, _) =>
        {
            _rulerAngleTimer.Stop();
            _showRulerAngle = false;
            _imageArea.RefreshSelection();
        };
        _rulerButton = ToolbarButtons.Create("capture-ruler", "物差し", $"物差しの表示・非表示（{shortcut}）");
        _rulerButton.Click += (_, _) => ToggleRuler();
        tools.Children.Add(_rulerButton);
    }

    private void ToggleRuler()
    {
        if (_gesture is not null || _cropPointer is not null || _rulerPointer is not null) return;
        CancelCrop();
        _rulerVisible = !_rulerVisible;
        _showRulerAngle = false;
        _rulerAngleTimer.Stop();
        _rulerButton.Background = _rulerVisible ? WorkspaceColors.Hover : Brushes.Transparent;
        _imageArea.Focus();
        _imageArea.RefreshSelection();
    }

    private (Point Center, Vector Along, Vector Across, double HalfLength, double HalfHeight) RulerGeometry()
    {
        var image = ImageBounds;
        var along = new Vector(Math.Cos(_rulerAngle), Math.Sin(_rulerAngle));
        return (ToImageDisplay(_rulerCenter), along, new Vector(-along.Y, along.X),
            (_rulerWidth ?? Math.Max(MinimumRulerWidth, image.Width * .72)) / 2, 25);
    }

    private static double Dot(Vector first, Vector second) => first.X * second.X + first.Y * second.Y;

    private (double? Rotate, double? Resize) VisibleRulerHandles(Point center, Vector along, double halfLength)
    {
        var offset = _imageViewport.Offset;
        var viewport = _imageViewport.Viewport;
        var limit = halfLength - 12;
        var minimum = -limit;
        var maximum = limit;
        var left = offset.X + RulerHandleHitRadius;
        var top = offset.Y + RulerHandleHitRadius;
        var right = offset.X + viewport.Width - RulerHandleHitRadius;
        var bottom = offset.Y + viewport.Height - RulerHandleHitRadius;
        if (right <= left || bottom <= top ||
            !LimitAxis(center.X, along.X, left, right, ref minimum, ref maximum) ||
            !LimitAxis(center.Y, along.Y, top, bottom, ref minimum, ref maximum)) return (null, null);

        var rotateOnRight = maximum >= 24 || maximum >= Math.Abs(minimum);
        var rotate = rotateOnRight ? maximum : minimum;
        double? resize = maximum - minimum > 2 * RulerHandleHitRadius
            ? (rotateOnRight ? minimum : maximum)
            : null;
        return (rotate, resize);
    }

    private bool BeginRulerDrag(PointerPressedEventArgs e, Point position)
    {
        if (!_rulerVisible || _rulerPointer is not null) return false;
        var (center, along, across, halfLength, halfHeight) = RulerGeometry();
        var offset = position - center;
        var (rotate, resize) = VisibleRulerHandles(center, along, halfLength);
        var alongPosition = Dot(offset, along);
        var acrossPosition = Math.Abs(Dot(offset, across));
        if (rotate is { } rotationHandle && (offset - along * rotationHandle).Magnitude() <= RulerHandleHitRadius)
        {
            _rulerDrag = RulerDrag.Rotate;
            _rulerRotationOffset = _rulerAngle - Math.Atan2(offset.Y, offset.X);
            _rulerAngleTimer.Stop();
            _showRulerAngle = true;
            _imageArea.RefreshSelection();
        }
        else if (resize is { } resizeHandle && Math.Abs(alongPosition - resizeHandle) <= RulerHandleHitRadius &&
            acrossPosition <= 16)
        {
            _rulerDrag = RulerDrag.Resize;
            _rulerResizeStartWidth = halfLength * 2;
            _rulerResizeStartPosition = alongPosition;
            _rulerResizeDirection = resizeHandle < rotate.GetValueOrDefault() ? -1 : 1;
        }
        else
        {
            if (_tool != CaptureTool.Select || Math.Abs(alongPosition) > halfLength || acrossPosition > halfHeight)
                return false;
            _rulerDrag = RulerDrag.Move;
            _rulerMoveOffset = offset;
        }
        _rulerPointer = e.Pointer;
        _imageArea.Focus();
        e.Pointer.Capture(_imageArea);
        e.Handled = true;
        return true;
    }

    private void EndRulerDrag()
    {
        _rulerPointer = null;
        if (_rulerDrag == RulerDrag.Rotate && IsVisible) _rulerAngleTimer.Start();
    }

    private bool UpdateRulerDrag(PointerEventArgs e)
    {
        if (_rulerPointer != e.Pointer) return false;
        var position = e.GetPosition(_imageArea);
        if (_rulerDrag == RulerDrag.Rotate)
        {
            var offset = position - ToImageDisplay(_rulerCenter);
            if (offset.Magnitude() > 1)
            {
                var angle = Math.Atan2(offset.Y, offset.X) + _rulerRotationOffset;
                var nearest = Math.Round(angle / RulerSnapStep) * RulerSnapStep;
                _rulerAngle = Math.Abs(angle - nearest) <= RulerSnapTolerance ? nearest : angle;
            }
        }
        else if (_rulerDrag == RulerDrag.Resize)
        {
            var (center, along, _, _, _) = RulerGeometry();
            var delta = Dot(position - center, along) - _rulerResizeStartPosition;
            if (delta != 0)
                _rulerWidth = Math.Max(MinimumRulerWidth, _rulerResizeStartWidth + 2 * delta * _rulerResizeDirection);
            else if (_rulerWidth is not null)
                _rulerWidth = _rulerResizeStartWidth;
        }
        else
            _rulerCenter = ImagePoint(position - _rulerMoveOffset);

        _imageArea.RefreshSelection();
        e.Handled = true;
        return true;
    }

    private RulerGuide? FindRulerGuide(Point position)
    {
        if (!_rulerVisible || _tool is not (CaptureTool.Freehand or CaptureTool.Line or CaptureTool.Highlight)) return null;
        var (center, along, across, halfLength, halfHeight) = RulerGeometry();
        var edge = center - across * halfHeight;
        var offset = position - edge;
        if (Math.Abs(Dot(offset, along)) > halfLength || Math.Abs(Dot(offset, across)) > 10) return null;

        var image = ImageBounds;
        var minimum = double.NegativeInfinity;
        var maximum = double.PositiveInfinity;
        if (!LimitAxis(edge.X, along.X, image.Left, image.Right, ref minimum, ref maximum) ||
            !LimitAxis(edge.Y, along.Y, image.Top, image.Bottom, ref minimum, ref maximum)) return null;
        return new RulerGuide(edge, along, minimum, maximum);
    }

    private static bool LimitAxis(double origin, double direction, double lower, double upper,
        ref double minimum, ref double maximum)
    {
        if (Math.Abs(direction) < 1e-9) return origin >= lower && origin <= upper;
        var first = (lower - origin) / direction;
        var last = (upper - origin) / direction;
        minimum = Math.Max(minimum, Math.Min(first, last));
        maximum = Math.Min(maximum, Math.Max(first, last));
        return minimum <= maximum;
    }

    private Point AnnotationGesturePoint(Point position)
    {
        if (_strokeGuide is { } guide)
            position = guide.Edge + guide.Along * Math.Clamp(Dot(position - guide.Edge, guide.Along),
                guide.Minimum, guide.Maximum);
        return ImagePoint(position);
    }

    private void DrawRuler(DrawingContext context)
    {
        var (center, along, _, halfLength, halfHeight) = RulerGeometry();
        var (handle, resize) = VisibleRulerHandles(center, along, halfLength);
        using (context.PushTransform(Matrix.CreateRotation(_rulerAngle) * Matrix.CreateTranslation(center.X, center.Y)))
        {
            context.DrawRectangle(RulerBody, RulerOutline, new Rect(-halfLength, -halfHeight, halfLength * 2, halfHeight * 2));
            context.DrawLine(RulerEdge, new Point(-halfLength, -halfHeight), new Point(halfLength, -halfHeight));
            var tickCount = (int)(halfLength / 8);
            for (var tick = -tickCount; tick <= tickCount; tick++)
            {
                var x = tick * 8;
                var length = Math.Min(halfHeight, tick % 5 == 0 ? 12 : 6);
                context.DrawLine(RulerOutline, new Point(x, -halfHeight), new Point(x, -halfHeight + length));
            }
            if (handle is { } xHandle)
            {
                const double radius = 6;
                var side = xHandle < 0 ? -1 : 1;
                context.DrawEllipse(Brushes.White, RulerEdge, new Point(xHandle, 0), radius, radius);
                context.DrawLine(RulerEdge, new Point(xHandle + side * radius, 0), new Point(side * halfLength, 0));
            }
            if (resize is { } xResize)
            {
                context.DrawRectangle(Brushes.White, RulerEdge, new Rect(xResize - 3, -14, 6, 28), 2, 2);
                context.DrawLine(RulerOutline, new Point(xResize, -8), new Point(xResize, 8));
            }
        }

        if (_showRulerAngle && handle is { } visibleHandle)
            DrawRulerAngle(context, center + along * visibleHandle, visibleHandle < 0);
    }

    private void DrawRulerAngle(DrawingContext context, Point handle, bool oppositeEnd)
    {
        var degrees = _rulerAngle * 180 / Math.PI + (oppositeEnd ? 270 : 90);
        degrees = Math.Round((degrees % 360 + 360) % 360, 2) % 360;
        var text = new FormattedText(degrees.ToString("0.##", CultureInfo.CurrentCulture) + "°",
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typography.EditorTypeface, 12, WorkspaceColors.Text);
        const double padding = 4;
        var width = text.Width + 2 * padding;
        var height = text.Height + 2 * padding;
        var offset = _imageViewport.Offset;
        var viewport = _imageViewport.Viewport;
        var x = Math.Clamp(handle.X - width / 2, offset.X, offset.X + Math.Max(0, viewport.Width - width));
        var y = handle.Y - height - 10;
        if (y < offset.Y) y = handle.Y + 10;
        y = Math.Min(y, offset.Y + Math.Max(0, viewport.Height - height));
        context.DrawRectangle(WorkspaceColors.Chrome, RulerOutline, new Rect(x, y, width, height), 3, 3);
        context.DrawText(text, new Point(x + padding, y + padding));
    }

    private enum RulerDrag { Move, Rotate, Resize }

    private readonly record struct RulerGuide(Point Edge, Vector Along, double Minimum, double Maximum);
}
