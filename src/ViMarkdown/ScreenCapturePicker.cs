using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace ViMarkdown;

internal sealed record CaptureWindowTarget(nint Id, Rect Bounds);
internal sealed record ScreenCaptureTarget(PixelRect Area, Screen Display, nint WindowId = 0, bool IsRectangle = false);

internal sealed class ScreenCapturePicker
{
    private const double MagnifierZoom = 3;
    private sealed record MagnifierSnapshot(PixelRect Area, Bitmap Bitmap);
    private readonly bool _mac = OperatingSystem.IsMacOS();
    private readonly List<CaptureWindowTarget> _windows;
    private readonly TaskCompletionSource<ScreenCaptureTarget?> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PickerSurface? _highlighted;
    private PickerSurface? _edgeSurface;
    private Point _edgeAnchor;
    private bool _edgeDragged;

    internal ScreenCapturePicker()
    {
        _windows = _mac ? MacScreenCapture.ListWindows() : WindowsScreenCapture.ListWindows();
    }

    internal async Task<ScreenCaptureTarget?> SelectAsync(IReadOnlyList<Screen> screens, CancellationToken token)
    {
        using var registration = token.Register(() => _result.TrySetCanceled(token));
        using var crosshair = new Cursor(StandardCursorType.Cross);
        var overlays = new List<Window>();
        var snapshots = new Dictionary<Screen, MagnifierSnapshot>();
        var surfaces = new List<PickerSurface>();
        DispatcherTimer? edgeTracker = null;
        try
        {
            // Sample every display before opening any of the selection overlays.
            foreach (var screen in screens)
            {
                token.ThrowIfCancellationRequested();
                var snapshot = await CaptureMagnifierSnapshotAsync(screen, token);
                if (snapshot is not null) snapshots.Add(screen, snapshot);
            }
            foreach (var screen in screens.OrderBy(s => s.IsPrimary))
            {
                token.ThrowIfCancellationRequested();
                var display = _mac ? MacScreenCapture.DisplayBounds(screen) : screen.Bounds;
                var surface = new PickerSurface(this, screen, display, snapshots.GetValueOrDefault(screen)) { Cursor = crosshair };
                surfaces.Add(surface);
                RenderOptions.SetBitmapInterpolationMode(surface, BitmapInterpolationMode.None);
                var overlay = new Window
                {
                    Title = "画面キャプチャ",
                    Position = screen.Bounds.Position,
                    Width = screen.Bounds.Width / screen.Scaling,
                    Height = screen.Bounds.Height / screen.Scaling,
                    SystemDecorations = SystemDecorations.None,
                    CanResize = false,
                    ShowInTaskbar = false,
                    Topmost = true,
                    Background = Brushes.Transparent,
                    TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                    Content = surface
                };
                overlay.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
                overlay.Closed += (_, _) => _result.TrySetResult(null);
                overlays.Add(overlay);
                overlay.Show();
                if (_mac) MacScreenCapture.CoverFullDisplay(overlay, display);
                else WindowsScreenCapture.CoverFullDisplay(overlay, display);
            }

            if (overlays.Count == 0) throw new InvalidOperationException("撮影できる画面がありません。");
            overlays[^1].Activate();
            if (_mac) edgeTracker = TrackMacScreenEdge(surfaces);
            return await _result.Task;
        }
        finally
        {
            edgeTracker?.Stop();
            foreach (var overlay in overlays)
                if (overlay.IsVisible) overlay.Close();
            foreach (var snapshot in snapshots.Values) snapshot.Bitmap.Dispose();
        }
    }

    private DispatcherTimer TrackMacScreenEdge(List<PickerSurface> surfaces)
    {
        // AppKit can omit or reroute pointer events on the outermost line of the menu bar.
        var previous = MacScreenCapture.PointerPosition();
        var wasDown = MacScreenCapture.IsLeftButtonDown();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
        timer.Tick += (_, _) =>
        {
            if (_result.Task.IsCompleted) return;
            var current = MacScreenCapture.PointerPosition();
            var down = MacScreenCapture.IsLeftButtonDown();
            if (_edgeSurface is null && down && !wasDown && !surfaces.Any(surface => surface.HasPressedPointer))
            {
                var surface = surfaces.FirstOrDefault(candidate => candidate.IsUpperEdge(current));
                if (surface is not null) BeginMacEdgeDrag(surface, current);
                else if (surfaces.FirstOrDefault(candidate => candidate.IsUpperEdge(previous)) is { } previousSurface)
                    BeginMacEdgeDrag(previousSurface, previous);
            }
            UpdateMacEdgeGesture(current, down);
            previous = current;
            wasDown = down;
        };
        timer.Start();
        return timer;
    }

    private void BeginMacEdgeDrag(PickerSurface surface, Point desktop)
    {
        _edgeSurface = surface;
        _edgeAnchor = new Point(desktop.X, surface.DisplayBounds.Y);
        _edgeDragged = false;
        surface.UpdateMacEdgeDrag(_edgeAnchor, _edgeAnchor);
    }

    private void UpdateMacEdgeGesture(Point current, bool down)
    {
        if (_edgeSurface is not { } surface) return;
        _edgeDragged |= (current - _edgeAnchor).Magnitude() >= 1;
        var area = surface.UpdateMacEdgeDrag(_edgeAnchor, current);
        if (down) return;

        _edgeSurface = null;
        if (!_edgeDragged) _result.TrySetResult(new ScreenCaptureTarget(surface.DisplayBounds, surface.Display));
        else if (area.Width > 0 && area.Height > 0)
            _result.TrySetResult(new ScreenCaptureTarget(area, surface.Display, IsRectangle: true));
        else SetHighlight(null, default);
    }

    private async Task<MagnifierSnapshot?> CaptureMagnifierSnapshotAsync(Screen screen, CancellationToken token)
    {
        try
        {
            var area = _mac ? MacScreenCapture.DisplayBounds(screen) : screen.Bounds;
            if (area.Width <= 0 || area.Height <= 0) return null;
            var png = _mac
                ? await MacScreenCapture.CaptureAsync(new ScreenCaptureTarget(area, screen), token)
                : await Task.Run(() => WindowsScreenCapture.Capture(area, 0), token);
            using var stream = new MemoryStream(png);
            return new MagnifierSnapshot(area, new Bitmap(stream));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning("画面キャプチャの拡大表示用画像を取得できませんでした。 " + ex.Message);
            return null;
        }
    }

    internal static (Rect Source, Rect Destination)? MagnifierImageRects(
        Point desktopPointer, PixelRect captureArea, PixelSize imageSize, double desktopUnitsPerDip, Rect lens)
    {
        // Center the sample in the captured display's coordinates. Overlay dimensions
        // may differ from the display's extent after window positioning or scaling.
        var scaleX = imageSize.Width / (double)captureArea.Width;
        var scaleY = imageSize.Height / (double)captureArea.Height;
        var centerX = (desktopPointer.X - captureArea.X) * scaleX;
        var centerY = (desktopPointer.Y - captureArea.Y) * scaleY;
        var width = lens.Width * desktopUnitsPerDip * scaleX / MagnifierZoom;
        var height = lens.Height * desktopUnitsPerDip * scaleY / MagnifierZoom;
        var sample = new Rect(centerX - width / 2, centerY - height / 2, width, height);
        var source = sample.Intersect(new Rect(0, 0, imageSize.Width, imageSize.Height));
        if (source.Width <= 0 || source.Height <= 0) return null;

        var x = lens.Width / width;
        var y = lens.Height / height;
        return (source, new Rect(lens.X + (source.X - sample.X) * x, lens.Y + (source.Y - sample.Y) * y,
            source.Width * x, source.Height * y));
    }

    private void SetHighlight(PickerSurface? surface, Rect highlight)
    {
        if (_highlighted is not null && _highlighted != surface)
            _highlighted.SetHighlight(default);
        _highlighted = surface;
        surface?.SetHighlight(highlight);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        _result.TrySetResult(null);
        e.Handled = true;
    }

    private sealed class PickerSurface(ScreenCapturePicker picker, Screen screen, PixelRect displayBounds,
        MagnifierSnapshot? snapshot) : Control
    {
        private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(54, 0, 0, 0));
        private static readonly IBrush HitArea = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        private static readonly Pen Outline = new(new SolidColorBrush(Color.FromRgb(100, 183, 255)), 2);
        private static readonly Pen MagnifierBorder = new(new SolidColorBrush(Color.FromRgb(96, 96, 96)), 2);
        private static readonly Pen CrosshairOutline = new(Brushes.Black, 3);
        private static readonly Pen CrosshairLine = new(Brushes.White, 1);
        private const double DragThreshold = 4;
        private IPointer? _pressedPointer;
        private Point _anchor;
        private Point _desktopAnchor;
        private bool _dragging;
        private Rect _highlight;
        private Point _pointer;
        private Point _desktopPointer;

        internal bool HasPressedPointer => _pressedPointer is not null;
        internal Screen Display => screen;
        internal PixelRect DisplayBounds => displayBounds;

        internal bool IsUpperEdge(Point desktop) => displayBounds.Width > 0 && displayBounds.Height > 0 &&
            desktop.X >= displayBounds.X && desktop.X < displayBounds.Right &&
            desktop.Y >= displayBounds.Y && desktop.Y < displayBounds.Y + 1;

        internal PixelRect UpdateMacEdgeDrag(Point anchor, Point desktop)
        {
            _desktopPointer = desktop;
            var end = new Point(Math.Clamp(desktop.X, displayBounds.X, displayBounds.Right),
                Math.Clamp(desktop.Y, displayBounds.Y, displayBounds.Bottom));
            _pointer = new Point(end.X - displayBounds.X, end.Y - displayBounds.Y);
            var width = Math.Abs(end.X - anchor.X);
            var height = Math.Abs(end.Y - anchor.Y);
            var area = new Rect(Math.Min(anchor.X, end.X), Math.Min(anchor.Y, end.Y), width, height);
            picker.SetHighlight(this, new Rect(area.X - displayBounds.X, area.Y - displayBounds.Y, width, height));
            return width >= 1 && height >= 1 ? ToPixelRect(area) : default;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (_pressedPointer is not null ||
                e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;

            _anchor = e.GetPosition(this);
            _desktopAnchor = DragDesktopPoint(_anchor);
            if (picker._edgeSurface is not null || (picker._mac && IsUpperEdge(_desktopAnchor)))
            {
                if (picker._edgeSurface is null) picker.BeginMacEdgeDrag(this, _desktopAnchor);
                e.Handled = true;
                return;
            }
            _pressedPointer = e.Pointer;
            _dragging = false;
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (picker._edgeSurface == this && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                picker.UpdateMacEdgeGesture(DragDesktopPoint(e.GetPosition(this)), down: true);
                return;
            }
            UpdatePointer(e);
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);
            UpdatePointer(e);
        }

        private void UpdatePointer(PointerEventArgs e)
        {
            if (picker._edgeSurface is not null) return;
            var local = e.GetPosition(this);
            _desktopPointer = _pressedPointer is null ? DesktopPoint(local) : DragDesktopPoint(local);
            _pointer = local;
            if (_pressedPointer is null)
            {
                var desktop = _desktopPointer;
                var window = FindWindow(desktop);
                var highlight = window is null
                    ? new Rect(Bounds.Size)
                    : new Rect(local + (window.Bounds.TopLeft - desktop) / DesktopScale,
                        window.Bounds.Size / DesktopScale);
                picker.SetHighlight(this, highlight);
            }
            else if (e.Pointer == _pressedPointer && UpdateDrag(_pointer))
                picker.SetHighlight(this, DragRectangle(_anchor, _pointer));
            else
                InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            if (_pressedPointer is null && picker._edgeSurface is null && picker._highlighted == this)
                picker.SetHighlight(null, default);
            base.OnPointerExited(e);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            if (e.Pointer == _pressedPointer)
            {
                _pressedPointer = null;
                picker.SetHighlight(null, default);
            }
            base.OnPointerCaptureLost(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (picker._edgeSurface == this && e.InitialPressMouseButton == MouseButton.Left)
            {
                picker.UpdateMacEdgeGesture(DragDesktopPoint(e.GetPosition(this)), down: false);
                e.Handled = true;
                return;
            }
            if (e.Pointer != _pressedPointer || e.InitialPressMouseButton != MouseButton.Left) return;
            var local = e.GetPosition(this);
            var dragged = UpdateDrag(local);
            _pressedPointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;

            if (!dragged)
            {
                if (FindWindow(_desktopAnchor) is { } window)
                {
                    picker._result.TrySetResult(new ScreenCaptureTarget(default, screen, window.Id));
                    return;
                }

                var display = picker._mac ? MacScreenCapture.DisplayAt(_desktopAnchor) : screen.Bounds;
                if (display.Width > 0 && display.Height > 0)
                    picker._result.TrySetResult(new ScreenCaptureTarget(display, screen));
                return;
            }

            var selection = DragRectangle(_anchor, local);
            if (selection.Width < 1 || selection.Height < 1)
            {
                picker.SetHighlight(null, default);
                return;
            }

            var topLeft = _desktopAnchor + (selection.TopLeft - _anchor) * DesktopScale;
            var area = ToPixelRect(new Rect(topLeft, selection.Size * DesktopScale));
            picker._result.TrySetResult(new ScreenCaptureTarget(area, screen, IsRectangle: true));
        }

        private bool UpdateDrag(Point local)
        {
            // Once a drag starts, returning to its origin must not trigger a click capture.
            _dragging |= Math.Abs(local.X - _anchor.X) >= DragThreshold ||
                         Math.Abs(local.Y - _anchor.Y) >= DragThreshold;
            return _dragging;
        }

        private double DesktopScale => picker._mac ? 1 : (TopLevel.GetTopLevel(this)?.RenderScaling ?? screen.Scaling);

        private Point DesktopPoint(Point local)
        {
            if (picker._mac) return MacScreenCapture.PointerPosition();
            var point = this.PointToScreen(local);
            return new Point(point.X, point.Y);
        }

        private CaptureWindowTarget? FindWindow(Point desktop) =>
            picker._windows.FirstOrDefault(window => window.Bounds.Contains(desktop));

        private Point DragDesktopPoint(Point local) =>
            picker._mac && displayBounds.Width > 0 && displayBounds.Height > 0
                ? new Point(displayBounds.X + local.X, displayBounds.Y + local.Y)
                : DesktopPoint(local);

        private Rect DragRectangle(Point anchor, Point current)
        {
            var scale = DesktopScale;
            var limits = displayBounds.Width > 0 && displayBounds.Height > 0
                ? new Rect(anchor + (new Point(displayBounds.X, displayBounds.Y) - _desktopAnchor) / scale,
                    new Size(displayBounds.Width / scale, displayBounds.Height / scale))
                : new Rect(Bounds.Size);
            var end = new Point(Math.Clamp(current.X, limits.Left, limits.Right), Math.Clamp(current.Y, limits.Top, limits.Bottom));
            return new Rect(Math.Min(anchor.X, end.X), Math.Min(anchor.Y, end.Y),
                Math.Abs(anchor.X - end.X), Math.Abs(anchor.Y - end.Y));
        }

        private static PixelRect ToPixelRect(Rect bounds)
        {
            var left = (int)Math.Floor(bounds.Left);
            var top = (int)Math.Floor(bounds.Top);
            return new PixelRect(left, top, (int)Math.Ceiling(bounds.Right) - left,
                (int)Math.Ceiling(bounds.Bottom) - top);
        }

        internal void SetHighlight(Rect highlight)
        {
            _highlight = highlight;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(HitArea, bounds);
            var selected = bounds.Intersect(_highlight);
            if (selected.Width <= 0 || selected.Height <= 0)
            {
                context.FillRectangle(Shade, bounds);
                DrawMagnifier(context, bounds);
                return;
            }
            context.FillRectangle(Shade, new Rect(0, 0, bounds.Width, selected.Top));
            context.FillRectangle(Shade, new Rect(0, selected.Bottom, bounds.Width, bounds.Height - selected.Bottom));
            context.FillRectangle(Shade, new Rect(0, selected.Top, selected.Left, selected.Height));
            context.FillRectangle(Shade, new Rect(selected.Right, selected.Top, bounds.Width - selected.Right, selected.Height));
            context.DrawRectangle(null, Outline, _highlight.Deflate(1));
            DrawMagnifier(context, bounds);
        }

        private void DrawMagnifier(DrawingContext context, Rect bounds)
        {
            if (snapshot is null || picker._highlighted != this || !bounds.Contains(_pointer)) return;
            const double gap = 18;
            var size = Math.Min(132, Math.Min(bounds.Width, bounds.Height) / 2);
            if (size < 24) return;

            var left = _pointer.X + gap + size <= bounds.Right ? _pointer.X + gap : _pointer.X - gap - size;
            var top = _pointer.Y + gap + size <= bounds.Bottom ? _pointer.Y + gap : _pointer.Y - gap - size;
            var lens = new Rect(Math.Clamp(left, 0, bounds.Width - size), Math.Clamp(top, 0, bounds.Height - size), size, size);
            if (MagnifierImageRects(_desktopPointer, snapshot.Area, snapshot.Bitmap.PixelSize, DesktopScale, lens)
                is not { } image) return;

            context.FillRectangle(Brushes.Black, lens);
            context.DrawImage(snapshot.Bitmap, image.Source, image.Destination);
            if (((_pressedPointer is not null && _dragging) || picker._edgeSurface == this) &&
                _highlight.Width > 0 && _highlight.Height > 0)
            {
                var desktopScale = DesktopScale;
                var selectionOrigin = picker._edgeSurface == this
                    ? new Point(displayBounds.X + _highlight.X, displayBounds.Y + _highlight.Y)
                    : _desktopAnchor + (_highlight.TopLeft - _anchor) * desktopScale;
                var lensOrigin = lens.Center + (selectionOrigin - _desktopPointer) * (MagnifierZoom / desktopScale);
                using var clip = context.PushClip(lens.Deflate(1));
                context.DrawRectangle(null, Outline, new Rect(lensOrigin, _highlight.Size * MagnifierZoom));
            }
            context.DrawRectangle(null, MagnifierBorder, lens.Deflate(1));
            var center = lens.Center;
            foreach (var pen in new[] { CrosshairOutline, CrosshairLine })
            {
                context.DrawLine(pen, new Point(center.X - 7, center.Y), new Point(center.X + 7, center.Y));
                context.DrawLine(pen, new Point(center.X, center.Y - 7), new Point(center.X, center.Y + 7));
            }
        }
    }
}
