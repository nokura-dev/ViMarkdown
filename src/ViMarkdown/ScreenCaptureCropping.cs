using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ViMarkdown;

internal sealed partial class ScreenCaptureEditorWindow
{
    private static readonly IBrush CropShade = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
    private const double CropHandleHitRadius = 6;
    private Button _cropButton = null!;
    private Rect? _crop;
    private Rect _cropBeforeDrag;
    private Point _cropPointerStart;
    private IPointer? _cropPointer;
    private int _cropHandle;

    private void AddCropButton(Panel tools)
    {
        _cropButton = ToolbarButtons.Create("capture-crop", "クロップ", "クロップ（Enterで確定、Escでキャンセル）");
        _cropButton.Click += (_, _) =>
        {
            if (_crop is not null) { _imageArea.Focus(); return; }
            ApplyPendingAnnotationProperties();
            SelectAnnotation(-1);
            _crop = new Rect(0, 0, _edit.Size.Width, _edit.Size.Height);
            _cropButton.Background = WorkspaceColors.Selected;
            _status.Text = "クロップ範囲を調整し、Enterで確定、Escでキャンセル";
            _imageArea.Focus();
            _imageArea.RefreshSelection();
        };
        tools.Children.Add(_cropButton);
    }

    private Point CropPoint(Point position)
    {
        var image = ImageBounds;
        // Preserve the pointer offset when the drag starts outside the image.
        return new Point((position.X - image.X) / ImageDisplayScale, (position.Y - image.Y) / ImageDisplayScale);
    }

    private Rect CropDisplayBounds(Rect crop) =>
        new(ToImageDisplay(new Point(crop.Left / _edit.Size.Width, crop.Top / _edit.Size.Height)),
            ToImageDisplay(new Point(crop.Right / _edit.Size.Width, crop.Bottom / _edit.Size.Height)));

    private void BeginCropDrag(PointerPressedEventArgs e, Rect crop)
    {
        if (_cropPointer is not null || !e.GetCurrentPoint(_imageArea).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(_imageArea);
        var bounds = CropDisplayBounds(crop);
        var handle = ShapeResizeHandles.Hit(bounds, position, CropHandleHitRadius);
        if (handle < 0 && !bounds.Contains(position)) return;

        _cropBeforeDrag = crop;
        _cropPointerStart = CropPoint(position);
        _cropHandle = handle;
        _cropPointer = e.Pointer;
        _imageArea.Focus();
        e.Pointer.Capture(_imageArea);
        e.Handled = true;
    }

    private void UpdateCropDrag(Point position)
    {
        var delta = CropPoint(position) - _cropPointerStart;
        var before = _cropBeforeDrag;
        if (_cropHandle < 0)
        {
            _crop = new Rect(
                Math.Clamp(Math.Round(before.X + delta.X), 0, _edit.Size.Width - before.Width),
                Math.Clamp(Math.Round(before.Y + delta.Y), 0, _edit.Size.Height - before.Height),
                before.Width, before.Height);
        }
        else
        {
            var handle = ShapeResizeHandles.Positions(before)[_cropHandle];
            var point = new Point(Math.Round(handle.X + delta.X), Math.Round(handle.Y + delta.Y));
            var resized = ShapeResizeHandles.Resize(before, _cropHandle, point, preserveRatio: false,
                1 / before.Width, 1 / before.Height, _edit.Size.Width / before.Width, _edit.Size.Height / before.Height);
            _crop = resized.Intersect(new Rect(0, 0, _edit.Size.Width, _edit.Size.Height));
        }

        _imageArea.RefreshSelection();
    }

    private void CancelCrop()
    {
        if (_crop is null) return;
        var pointer = _cropPointer;
        _cropPointer = null;
        _crop = null;
        pointer?.Capture(null);
        _cropButton.Background = Brushes.Transparent;
        _status.Text = "";
        _imageArea.RefreshSelection();
    }

    private void ConfirmCrop()
    {
        if (_crop is not { } crop) return;
        var x = (int)Math.Round(crop.Left);
        var y = (int)Math.Round(crop.Top);
        var width = (int)Math.Round(crop.Right) - x;
        var height = (int)Math.Round(crop.Bottom) - y;
        if (width == _edit.Size.Width && height == _edit.Size.Height)
        {
            CancelCrop();
            return;
        }

        if (width > 0 && height > 0 && Commit(_edit.Crop(new PixelRect(x, y, width, height)), -1))
        {
            CancelCrop();
            SyncImageSize();
        }
    }

    private void DrawCrop(DrawingContext context, Rect crop, Rect image)
    {
        var frame = CropDisplayBounds(crop);
        context.FillRectangle(CropShade, new Rect(image.Left, image.Top, image.Width, Math.Max(0, frame.Top - image.Top)));
        context.FillRectangle(CropShade, new Rect(image.Left, frame.Bottom, image.Width, Math.Max(0, image.Bottom - frame.Bottom)));
        context.FillRectangle(CropShade, new Rect(image.Left, frame.Top, Math.Max(0, frame.Left - image.Left), frame.Height));
        context.FillRectangle(CropShade, new Rect(frame.Right, frame.Top, Math.Max(0, image.Right - frame.Right), frame.Height));
        context.DrawRectangle(null, SelectionPen, frame);
        foreach (var handle in ShapeResizeHandles.Positions(frame))
            ShapeResizeHandles.Draw(context, handle, SelectionPen, 4);
    }
}
