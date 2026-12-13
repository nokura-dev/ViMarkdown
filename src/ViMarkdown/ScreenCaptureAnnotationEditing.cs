using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;

namespace ViMarkdown;

internal sealed partial class ScreenCaptureEditorWindow
{
    private const double MinimumSelectionSize = 12;
    private const double AnnotationClickSlop = 4;
    private const int DefaultAnnotationThickness = 20;
    private const int MinimumFontSize = 8;
    private const int MaximumFontSize = 256;
    private const int MinimumBlockSize = 2;
    private const int MaximumBlockSize = 16;
    private static readonly Pen SelectionPen = new(WorkspaceColors.Accent, 1);
    private static readonly Pen MosaicPreviewPen = new(new SolidColorBrush(Color.Parse("#B8B8B8")), 1, DashStyle.Dash);
    private static readonly IBrush[] MosaicPreviewTones =
    [
        new SolidColorBrush(Color.FromArgb(26, 184, 184, 184)),
        new SolidColorBrush(Color.FromArgb(34, 166, 166, 166)),
        new SolidColorBrush(Color.FromArgb(44, 148, 148, 148)),
        new SolidColorBrush(Color.FromArgb(52, 130, 130, 130))
    ];
    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly DispatcherTimer _annotationUpdateTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Stack<CaptureEdit> _undo = new();
    private readonly Stack<CaptureEdit> _redo = new();
    private readonly Dictionary<CaptureTool, Button> _toolButtons = new();
    private readonly ComboBox _colors = new() { Width = 96 };
    private readonly TextBox _width = SizeInput("画像の幅（px）");
    private readonly TextBox _height = SizeInput("画像の高さ（px）");
    private readonly NumericUpDown _line = Number("線の太さ（px）", 1, 48);
    private readonly TextBox _block = SliderInput(maxLength: 2);
    private readonly Slider _blockSlider = SizeSlider(MinimumBlockSize, MaximumBlockSize, step: 1);
    private readonly CheckBox _keepRatio = new() { Content = "縦横比を保持", IsChecked = true };
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, MaxLength = 2000
    };
    private readonly TextBlock _imageDimensions = new() { Foreground = WorkspaceColors.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _fontSize = SliderInput(maxLength: 3);
    private readonly Slider _fontSizeSlider = SizeSlider(MinimumFontSize, MaximumFontSize, step: 8);
    private readonly StackPanel _textProperties = new() { Spacing = 3 };
    private readonly StackPanel _mosaicProperties = new() { Spacing = 6 };
    private readonly TextBlock _emptyProperties = new() { Text = "表示するプロパティなし", Foreground = WorkspaceColors.Muted };
    private readonly Button _undoButton = ToolbarButtons.Create("undo", "元に戻す", "元に戻す");
    private readonly Button _redoButton = ToolbarButtons.Create("redo", "やり直す", "やり直す");
    private readonly List<Point> _stroke = [];
    private CaptureEdit _edit = null!;
    private PixelSize _originalSize;
    private byte[] _originalPng = [];
    private byte[] _renderedPng = [];
    private Bitmap? _editedBitmap;
    private Bitmap? _originalBitmap;
    private WriteableBitmap? _gesturePreview;
    private SKBitmap? _gesturePreviewSource;
    private bool _gesturePreviewQueued;
    private bool _gesturePreviewFailed;
    private CaptureCanvas _imageArea = null!;
    private ScrollViewer _imageViewport = null!;
    private event Action? ImageZoomChanged;
    private CaptureTool _tool;
    private int _selected = -1;
    private int _newAnnotationThickness = DefaultAnnotationThickness;
    private int _resizeHandle = -1;
    private bool _resizeWithRatio;
    private bool _wholeImageSelected;
    private bool _updatingControls;
    private double? _fixedImageZoom;
    private double _initialImageZoom = 1;
    private IPointer? _gesture;
    private IPointer? _rightPanPointer;
    private Point _rightPanStart;
    private Vector _rightPanOrigin;
    private Vector _canvasPan;
    private bool _rightPanDragged;
    private int? _clickAnnotation;
    private bool _moveSelectedAnnotation;
    private Point _pressPosition;
    private Point _gesturePointerPosition;
    private Point _start;
    private Point _end;

    private bool IsSelectionGesture => _tool == CaptureTool.Select || _resizeHandle >= 0 || _moveSelectedAnnotation;
    private bool IsDrawingStraightAnnotation => !IsSelectionGesture && _tool is (CaptureTool.Arrow or CaptureTool.Line);

    private void ConfigureAnnotations(Bitmap bitmap, byte[] png, Panel tools)
    {
        _originalSize = bitmap.PixelSize;
        _originalPng = _renderedPng = png;
        _edit = new CaptureEdit(_originalSize, []);
        _image.Source = _originalBitmap = bitmap;
        _imageArea = new CaptureCanvas(this) { Focusable = true, Margin = new Thickness(12) };
        _imageArea.SizeChanged += (_, _) => _imageArea.UpdateImageLayout();
        _imageArea.PointerPressed += BeginAnnotationGesture;
        _imageArea.PointerMoved += MoveAnnotationGesture;
        _imageArea.PointerReleased += EndAnnotationGesture;
        _imageArea.PointerCaptureLost += (_, e) =>
        {
            if (_rightPanPointer == e.Pointer)
            {
                _rightPanPointer = null;
                return;
            }
            if (_rulerPointer == e.Pointer)
            {
                EndRulerDrag();
                return;
            }
            if (_cropPointer == e.Pointer)
            {
                _cropPointer = null;
                _crop = _cropBeforeDrag;
                _imageArea.RefreshSelection();
            }
            else if (_gesture == e.Pointer)
                ClearAnnotationGesture();
        };

        tools.Children.Add(EditorWindowLayout.ToolbarDivider());
        ToolTip.SetShowOnDisabled(_redoButton, true);
        _undoButton.Click += (_, _) => StepHistory(_undo, _redo);
        _redoButton.Click += (_, _) => StepHistory(_redo, _undo);
        tools.Children.Add(_undoButton);
        tools.Children.Add(_redoButton);
        tools.Children.Add(EditorWindowLayout.ToolbarDivider());

        foreach (var (tool, icon, label, tooltip) in new[]
        {
            (CaptureTool.Select, "normal", "選択・移動", "選択"),
            (CaptureTool.Freehand, "capture-freehand", "フリーハンド", "フリーハンド"),
            (CaptureTool.Rectangle, "capture-rectangle", "四角枠", "四角"),
            (CaptureTool.Ellipse, "capture-ellipse", "楕円", "楕円"),
            (CaptureTool.Arrow, "capture-arrow", "矢印", "矢印"),
            (CaptureTool.Line, "capture-line", "直線", "直線"),
            (CaptureTool.Text, "text", "テキスト", "テキスト"),
            (CaptureTool.Highlight, "capture-highlight", "蛍光ペン", "蛍光ペン"),
            (CaptureTool.Fill, "capture-fill", "塗りつぶし", "塗りつぶし"),
            (CaptureTool.Mosaic, "capture-mosaic", "モザイク", "モザイク")
        })
        {
            if (tool == CaptureTool.Highlight) tools.Children.Add(EditorWindowLayout.ToolbarDivider());
            var button = ToolbarButtons.Create(icon, label, tooltip);
            button.Click += (_, _) => { ApplyPendingAnnotationProperties(); CancelCrop(); _tool = tool; SelectAnnotation(-1); };
            _toolButtons.Add(tool, button);
            tools.Children.Add(button);
            if (tool == CaptureTool.Select) AddRulerButton(tools);
        }

        tools.Children.Add(EditorWindowLayout.ToolbarDivider());
        AddCropButton(tools);

        _colors.ItemsSource = DiagramColors.Palette.Select(color => new ComboBoxItem
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5,
                Children =
                {
                    new Border { Width = 12, Height = 12, Background = new SolidColorBrush(Color.Parse(color.Hex)),
                        BorderBrush = WorkspaceColors.Divider, BorderThickness = new Thickness(1) },
                    new TextBlock { Text = color.Name }
                }
            }
        }).ToArray();
        AutomationProperties.SetName(_colors, "注釈の色");
        _colors.SelectedIndex = 3;
        _line.Value = DefaultAnnotationThickness;
        SyncImageSize();
        _width.LostFocus += (_, _) => ApplyImageSize(editingWidth: true);
        _height.LostFocus += (_, _) => ApplyImageSize(editingWidth: false);
        _colors.SelectionChanged += (_, _) => UpdateSelectedStyle();
        _line.ValueChanged += (_, _) => UpdateSelectedStyle();
        SelectAnnotation(-1);
    }

    private WrapPanel BuildImageToolbar()
    {
        static Control Field(string label, Control input) => new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, input }
        };

        return new WrapPanel
        {
            Orientation = Orientation.Horizontal, ItemSpacing = 4, LineSpacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Children = { _keepRatio, Field("幅", _width), Field("高さ", _height),
                Field("太さ", _line), Field("色", _colors) }
        };
    }

    private Control BuildAnnotationProperties()
    {
        _annotationUpdateTimer.Tick += (_, _) => ApplyPendingAnnotationProperties();
        _text.TextChanged += (_, _) =>
        {
            if (_updatingControls || SelectedAnnotation is not { } mark ||
                mark.Text == (_text.Text ?? "")) return;
            _annotationUpdateTimer.Stop();
            _annotationUpdateTimer.Start();
        };
        _text.LostFocus += (_, _) => ApplyPendingAnnotationProperties();
        MacInputMode.SynchronizeOnTextFocus(this, _text);
        _textProperties.Children.Add(new TextBlock { Text = "テキスト" });
        _textProperties.Children.Add(_text);
        _textProperties.Children.Add(new TextBlock { Text = "文字サイズ（px）", Margin = new Thickness(0) });
        _textProperties.Children.Add(BuildLinkedSizeControl(_fontSizeSlider, _fontSize, "文字サイズ（px）"));
        _mosaicProperties.Children.Add(new TextBlock { Text = "モザイクの粗さ" });
        _mosaicProperties.Children.Add(BuildLinkedSizeControl(_blockSlider, _block, "モザイクの粗さ"));
        return new StackPanel { Margin = new Thickness(12), Spacing = 10,
            Children = { _emptyProperties, _textProperties, _mosaicProperties } };
    }

    private static TextBox SliderInput(int maxLength) => new()
    {
        Width = 54, Height = 26, MinHeight = 0, MaxLength = maxLength,
        Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(5, 0),
        VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Background = Brushes.White, BorderBrush = WorkspaceColors.Divider,
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3)
    };

    private static Slider SizeSlider(int minimum, int maximum, int step) => new()
    {
        Minimum = minimum, Maximum = maximum, TickFrequency = step, SmallChange = step, LargeChange = step,
        IsSnapToTickEnabled = true, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(0), Margin = new Thickness(0)
    };

    private Control BuildLinkedSizeControl(Slider slider, TextBox input, string label)
    {
        var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        // Keep the Fluent thumb centered in the compact control row.
        slider.Resources["SliderPreContentMargin"] = new GridLength(4);
        slider.Resources["SliderPostContentMargin"] = new GridLength(4);
        slider.Resources["SliderHorizontalHeight"] = 28d;
        controls.Children.Add(slider);
        Grid.SetColumn(input, 1);
        controls.Children.Add(input);
        AutomationProperties.SetName(slider, label + " スライダー");
        AutomationProperties.SetName(input, label);

        void ChangeSize(int size)
        {
            if (_updatingControls || SelectedAnnotation is null) return;
            DisplaySliderSize(slider, input, size);
            _annotationUpdateTimer.Stop();
            _annotationUpdateTimer.Start();
        }

        input.TextChanged += (_, _) =>
        {
            if (int.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) &&
                size >= slider.Minimum && size <= slider.Maximum)
                ChangeSize(size);
        };
        slider.ValueChanged += (_, _) => ChangeSize((int)Math.Round(slider.Value));
        input.LostFocus += (_, _) =>
        {
            DisplaySliderSize(slider, input, (int)slider.Value);
            ApplyPendingAnnotationProperties();
        };
        slider.LostFocus += (_, _) => ApplyPendingAnnotationProperties();
        return controls;
    }

    private static NumericUpDown Number(string label, int minimum, int maximum)
    {
        var control = new NumericUpDown
        {
            Minimum = minimum, Maximum = maximum, Increment = 1, FormatString = "0",
            Width = 64, ShowButtonSpinner = false
        };
        AutomationProperties.SetName(control, label);
        ToolTip.SetTip(control, label);
        return control;
    }

    private static TextBox SizeInput(string label)
    {
        var input = new TextBox { Width = 64, MaxLength = 5 };
        AutomationProperties.SetName(input, label);
        ToolTip.SetTip(input, label);
        return input;
    }

    private void SyncImageSize()
    {
        var width = _edit.Size.Width.ToString(CultureInfo.InvariantCulture);
        var height = _edit.Size.Height.ToString(CultureInfo.InvariantCulture);
        if (_width.Text != width) _width.Text = width;
        if (_height.Text != height) _height.Text = height;
        _imageDimensions.Text = $"画像サイズ　{width} × {height} px";
    }

    private void ApplyImageSize(bool editingWidth)
    {
        ApplyPendingAnnotationProperties();
        var input = editingWidth ? _width : _height;
        var current = _edit.Size;
        if (!int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ||
            value < 1 || value > 32768)
        {
            SyncImageSize();
            _status.Text = "画像サイズには 1〜32768 の整数を入力してください。";
            return;
        }

        var width = editingWidth ? value : current.Width;
        var height = editingWidth ? current.Height : value;
        if (_keepRatio.IsChecked == true)
        {
            if (editingWidth) height = Math.Max(1, (int)Math.Round(current.Height * (double)width / current.Width));
            else width = Math.Max(1, (int)Math.Round(current.Width * (double)height / current.Height));
        }

        var size = new PixelSize(width, height);
        if (width > 32768 || height > 32768 ||
            (long)width * height > Math.Max(40_000_000L, (long)_originalSize.Width * _originalSize.Height))
        {
            _status.Text = "指定した画像サイズが大きすぎます。";
        }
        else if (size != current)
        {
            CancelCrop();
            Commit(_edit with { Size = size }, _selected);
        }

        SyncImageSize();
    }

    private CaptureAnnotation? SelectedAnnotation =>
        _selected >= 0 && _selected < _edit.Annotations.Length ? _edit.Annotations[_selected] : null;

    private string SelectedColor => DiagramColors.Palette[Math.Max(0, _colors.SelectedIndex)].Hex;
    private int SelectedLineWidth => (int)(_line.Value ?? DefaultAnnotationThickness);

    private void UpdateSelectedStyle()
    {
        if (_updatingControls) return;
        if (SelectedAnnotation is not { } mark)
        {
            _newAnnotationThickness = SelectedLineWidth;
            return;
        }
        _annotationUpdateTimer.Stop();
        mark = ReadAnnotationProperties(mark);
        ReplaceAnnotation(mark with { Color = SelectedColor, Width = SelectedLineWidth });
    }

    private void ApplyPendingAnnotationProperties()
    {
        _annotationUpdateTimer.Stop();
        if (_updatingControls || SelectedAnnotation is not { } mark) return;
        ReplaceAnnotation(ReadAnnotationProperties(mark));
    }

    private CaptureAnnotation ReadAnnotationProperties(CaptureAnnotation mark) => mark with
    {
        Text = _text.Text ?? "",
        FontSize = (int)_fontSizeSlider.Value,
        BlockSize = mark.Tool == CaptureTool.Mosaic ? (int)_blockSlider.Value : mark.BlockSize
    };

    private void ReplaceAnnotation(CaptureAnnotation mark)
    {
        if (mark == SelectedAnnotation) return;
        var annotations = (CaptureAnnotation[])_edit.Annotations.Clone();
        annotations[_selected] = mark;
        Commit(_edit with { Annotations = annotations }, _selected);
    }

    private void SelectAnnotation(int index)
    {
        _wholeImageSelected = false;
        _selected = index;
        _updatingControls = true;
        try
        {
            var mark = SelectedAnnotation;
            _emptyProperties.IsVisible = mark is null;
            _textProperties.IsVisible = mark is not null;
            if (mark is not null) DisplayFontSize(mark.FontSize);
            _mosaicProperties.IsVisible = mark?.Tool == CaptureTool.Mosaic;
            var text = mark?.Text ?? "";
            if (_text.Text != text) _text.Text = text;
            if (mark is { Tool: CaptureTool.Mosaic }) DisplaySliderSize(_blockSlider, _block, mark.BlockSize);
            _line.Value = mark?.Width ?? _newAnnotationThickness;
            if (mark is not null)
            {
                _colors.SelectedIndex = Math.Max(0, Array.FindIndex(DiagramColors.Palette.ToArray(), c => c.Hex == mark.Color));
            }
            foreach (var (tool, button) in _toolButtons)
                button.Background = tool == _tool ? WorkspaceColors.Selected : Brushes.Transparent;
            _undoButton.IsEnabled = _undo.Count != 0;
            _redoButton.IsEnabled = _redo.Count != 0;
        }
        finally { _updatingControls = false; }
        _imageArea.RefreshSelection();
    }

    private bool RenderEdit(CaptureEdit edit)
    {
        try
        {
            var bytes = edit.Render(_originalPng, _originalSize);
            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            var previous = _editedBitmap;
            _editedBitmap = bitmap;
            _image.Source = bitmap;
            previous?.Dispose();
            _renderedPng = bytes;
            if (edit.Size != _edit.Size && _fixedImageZoom is null && FitImageZoom > 0)
                _fixedImageZoom = FitImageZoom;
            _edit = edit;
            UpdateImageViewport();
            _status.Text = "";
            return true;
        }
        catch (Exception ex)
        {
            _status.Text = "画像の更新に失敗しました。 " + ex.Message;
            return false;
        }
    }

    private bool Commit(CaptureEdit edit, int selected)
    {
        var previous = _edit;
        if (!RenderEdit(edit)) return false;
        _undo.Push(previous);
        _redo.Clear();
        SelectAnnotation(selected);
        return true;
    }

    private void StepHistory(Stack<CaptureEdit> from, Stack<CaptureEdit> to)
    {
        CancelCrop();
        ApplyPendingAnnotationProperties();
        if (!from.TryPeek(out var edit)) return;
        var previous = _edit;
        if (!RenderEdit(edit)) return;
        from.Pop();
        to.Push(previous);
        SyncImageSize();
        SelectAnnotation(-1);
    }

    private void DeleteAnnotation()
    {
        if (SelectedAnnotation is null) return;
        Commit(_edit with { Annotations = _edit.Annotations.Where((_, index) => index != _selected).ToArray() }, -1);
    }

    private ScrollViewer BuildImageViewport()
    {
        _imageArea.Margin = new Thickness(0);
        _imageViewport = new ScrollViewer
        {
            Margin = new Thickness(12 - CropHandleHitRadius),
            Content = _imageArea,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _imageViewport.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ViewportProperty) UpdateImageViewport();
            if (e.Property == ScrollViewer.OffsetProperty && _rulerVisible) _imageArea.RefreshSelection();
        };
        _imageViewport.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!EditorWindowLayout.TryWheelZoom(e, ImageZoom, out var zoom)) return;
            if (zoom != ImageZoom) SetImageZoom(zoom, e.GetPosition(_imageViewport));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ScalingChanged += (_, _) => UpdateImageViewport();
        return _imageViewport;
    }

    private double FitImageZoom
    {
        get
        {
            var viewport = _imageViewport?.Viewport ?? default;
            if (viewport.Width <= 0 || viewport.Height <= 0) return 0;
            var gutter = 2 * CropHandleHitRadius;
            return RenderScaling * Math.Max(0, Math.Min(
                (viewport.Width - gutter) / _edit.Size.Width, (viewport.Height - gutter) / _edit.Size.Height));
        }
    }

    private double ImageZoom => _fixedImageZoom ??
        (FitImageZoom > 0 ? Math.Min(_initialImageZoom, FitImageZoom) : _initialImageZoom);
    private double ImageDisplayScale => ImageZoom / RenderScaling;

    internal void SetInitialImageZoom(double zoom) => _initialImageZoom = zoom;

    internal void FinalizeInitialImageZoom()
    {
        if (_fixedImageZoom is not null) return;
        UpdateLayout();
        if (FitImageZoom <= 0) return;
        _fixedImageZoom = ImageZoom;
        UpdateImageViewport();
    }

    private void UpdateImageViewport()
    {
        var viewport = _imageViewport.Viewport;
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        // Reserve pointer space around the image even when it fills the viewport.
        var gutter = 2 * CropHandleHitRadius;
        _imageArea.Width = Math.Max(viewport.Width, _edit.Size.Width * ImageDisplayScale + gutter);
        _imageArea.Height = Math.Max(viewport.Height, _edit.Size.Height * ImageDisplayScale + gutter);
        _imageArea.UpdateImageLayout();
        ImageZoomChanged?.Invoke();
    }

    private void SetImageZoom(double zoom, Point? anchor = null)
    {
        var viewport = _imageViewport.Viewport;
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        var position = anchor ?? new Point(viewport.Width / 2, viewport.Height / 2);
        var before = ImagePoint(position + _imageViewport.Offset);
        _fixedImageZoom = Math.Clamp(zoom, .1, 4);
        UpdateImageViewport();
        UpdateLayout();
        var bounds = ImageBounds;
        _imageViewport.Offset = new Vector(bounds.X + before.X * bounds.Width - position.X,
            bounds.Y + before.Y * bounds.Height - position.Y);
    }

    private void FitCaptureImage() => ResetCaptureView(fit: true);

    private void ResetCaptureView(bool fit)
    {
        _initialImageZoom = 1;
        _fixedImageZoom = fit ? null : 1;
        UpdateImageViewport();
        UpdateLayout();
        if (fit && FitImageZoom > 0)
        {
            _fixedImageZoom = Math.Min(1, FitImageZoom);
            UpdateImageViewport();
            UpdateLayout();
        }

        // Center after zoom and scrollbar layout have settled.
        var pointer = _rightPanPointer;
        _rightPanPointer = null;
        pointer?.Capture(null);
        _canvasPan = default;
        _imageArea.UpdateImageLayout();
        var extent = _imageViewport.Extent;
        var viewport = _imageViewport.Viewport;
        _imageViewport.Offset = new Vector(Math.Max(0, extent.Width - viewport.Width) / 2,
            Math.Max(0, extent.Height - viewport.Height) / 2);
    }

    private Rect ImageBounds
    {
        get
        {
            var area = _imageArea.Bounds.Size;
            var scale = ImageDisplayScale;
            var width = _edit.Size.Width * scale;
            var height = _edit.Size.Height * scale;
            return new Rect((area.Width - width) / 2 + _canvasPan.X, (area.Height - height) / 2 + _canvasPan.Y,
                width, height);
        }
    }

    private Point ImagePoint(Point position)
    {
        var rect = ImageBounds;
        return new Point(Math.Clamp((position.X - rect.X) / rect.Width, 0, 1),
            Math.Clamp((position.Y - rect.Y) / rect.Height, 0, 1));
    }

    private Rect AnnotationBounds(CaptureAnnotation mark)
    {
        return mark.Tool == CaptureTool.Text ? _edit.AnnotationTextSelectionBounds(mark) ?? mark.Bounds : mark.Bounds;
    }

    private Rect SelectionBounds(CaptureAnnotation mark)
    {
        var bounds = AnnotationBounds(mark);
        var image = ImageBounds;
        var width = bounds.Width * image.Width;
        var height = bounds.Height * image.Height;
        return new Rect(image.X + bounds.X * image.Width - Math.Max(0, MinimumSelectionSize - width) / 2,
            image.Y + bounds.Y * image.Height - Math.Max(0, MinimumSelectionSize - height) / 2,
            Math.Max(MinimumSelectionSize, width), Math.Max(MinimumSelectionSize, height));
    }

    private Point ToImageDisplay(Point point)
    {
        var bounds = ImageBounds;
        return new Point(bounds.X + point.X * bounds.Width, bounds.Y + point.Y * bounds.Height);
    }

    private bool HitAnnotation(CaptureAnnotation mark, Point position)
    {
        if (mark.HasEndpoints)
        {
            var start = ToImageDisplay(mark.Points[0]);
            var end = ToImageDisplay(mark.Points[^1]);
            var direction = end - start;
            var lengthSquared = direction.X * direction.X + direction.Y * direction.Y;
            var relative = position - start;
            var weight = lengthSquared > 0
                ? Math.Clamp((relative.X * direction.X + relative.Y * direction.Y) / lengthSquared, 0, 1)
                : 0;
            var tolerance = Math.Max(6, mark.Width * ImageDisplayScale / 2);
            if ((position - (start + direction * weight)).Magnitude() <= tolerance) return true;
        }
        else if (SelectionBounds(mark).Inflate(6).Contains(position))
            return true;

        return mark.Tool != CaptureTool.Text && _edit.AnnotationTextSelectionBounds(mark) is { } label &&
            new Rect(ToImageDisplay(label.TopLeft), ToImageDisplay(label.BottomRight)).Inflate(6).Contains(position);
    }

    private CaptureAnnotation TransformAnnotation(CaptureAnnotation mark)
    {
        var delta = _end - _start;
        if (delta.X == 0 && delta.Y == 0) return mark;
        if (_resizeHandle < 0)
            return mark with { Points = mark.Points.Select(point => point + delta).ToArray() };

        if (mark.HasEndpoints)
        {
            var points = (Point[])mark.Points.Clone();
            var point = points[_resizeHandle] + delta;
            points[_resizeHandle] = new Point(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1));
            return mark with { Points = points };
        }

        var image = ImageBounds;
        var before = SelectionBounds(mark);
        var handle = ShapeResizeHandles.Positions(before)[_resizeHandle];
        var pointer = handle + new Vector(delta.X * image.Width, delta.Y * image.Height);
        if (mark.Tool == CaptureTool.Text)
            return ResizeStandaloneText(mark, before, pointer);

        var after = ShapeResizeHandles.Resize(before, _resizeHandle, pointer, _resizeWithRatio,
            MinimumSelectionSize / before.Width, MinimumSelectionSize / before.Height, Math.Max(1, image.Width * 2 / before.Width),
            Math.Max(1, image.Height * 2 / before.Height));
        var scaleX = after.Width / before.Width;
        var scaleY = after.Height / before.Height;
        var originX = (before.X - image.X) / image.Width;
        var originY = (before.Y - image.Y) / image.Height;
        var targetX = (after.X - image.X) / image.Width;
        var targetY = (after.Y - image.Y) / image.Height;
        return mark with
        {
            Points = mark.Points.Select(point => new Point(
                targetX + (point.X - originX) * scaleX,
                targetY + (point.Y - originY) * scaleY)).ToArray()
        };
    }

    private CaptureAnnotation ResizeStandaloneText(CaptureAnnotation mark, Rect before, Point pointer)
    {
        var minimum = MinimumFontSize / (double)mark.FontSize;
        var maximum = MaximumFontSize / (double)mark.FontSize;
        var resized = ShapeResizeHandles.Resize(before, _resizeHandle, pointer, preserveRatio: true,
            minimum, minimum, maximum, maximum);
        var size = Math.Clamp((int)Math.Round(mark.FontSize * resized.Width / before.Width),
            MinimumFontSize, MaximumFontSize);
        if (size == mark.FontSize) return mark;

        var updated = mark with { FontSize = size };
        var opposite = (_resizeHandle + 4) % 8;
        var previousCorner = ShapeResizeHandles.Positions(before)[opposite];
        var resizedCorner = ShapeResizeHandles.Positions(SelectionBounds(updated))[opposite];
        var shift = previousCorner - resizedCorner;
        return updated with
        {
            Points = [mark.Points[0] + new Vector(shift.X / ImageBounds.Width, shift.Y / ImageBounds.Height)]
        };
    }

    private void DisplayFontSize(int size) => DisplaySliderSize(_fontSizeSlider, _fontSize, size);

    private void DisplaySliderSize(Slider slider, TextBox input, int size)
    {
        var wasUpdating = _updatingControls;
        _updatingControls = true;
        try
        {
            var text = size.ToString(CultureInfo.InvariantCulture);
            if (input.Text != text) input.Text = text;
            if (slider.Value != size) slider.Value = size;
        }
        finally { _updatingControls = wasUpdating; }
    }

    private void BeginAnnotationGesture(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(_imageArea).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            if (_gesture is not null || _cropPointer is not null || _rulerPointer is not null ||
                _rightPanPointer is not null) return;
            _rightPanPointer = e.Pointer;
            _rightPanStart = e.GetPosition(_imageViewport);
            _rightPanOrigin = _canvasPan;
            _rightPanDragged = false;
            _imageArea.Focus();
            e.Pointer.Capture(_imageArea);
            e.Handled = true;
            return;
        }
        if (_rightPanPointer is not null) return;
        if (_rulerPointer is not null) return;
        if (_crop is { } crop)
        {
            BeginCropDrag(e, crop);
            return;
        }
        var position = e.GetPosition(_imageArea);
        if (_gesture is not null || !e.GetCurrentPoint(_imageArea).Properties.IsLeftButtonPressed ||
            ImageBounds.Width <= 0 || ImageBounds.Height <= 0) return;
        if (BeginRulerDrag(e, position)) return;
        if (!ImageBounds.Contains(position)) return;

        ApplyPendingAnnotationProperties();
        _imageArea.Focus();
        _wholeImageSelected = false;
        _imageArea.RefreshSelection();
        _resizeHandle = -1;
        _resizeWithRatio = false;
        _clickAnnotation = null;
        _moveSelectedAnnotation = false;
        if (SelectedAnnotation is { } mark)
            _resizeHandle = mark.HasEndpoints
                ? ShapeResizeHandles.HitEndpoint(ToImageDisplay(mark.Points[0]), ToImageDisplay(mark.Points[^1]), position, 7)
                : ShapeResizeHandles.Hit(SelectionBounds(mark), position, 5,
                    index => mark.Tool != CaptureTool.Text || index % 2 == 0);

        var hitsSelection = SelectedAnnotation is { } current && HitAnnotation(current, position);
        var hit = _resizeHandle >= 0 || hitsSelection ? _selected :
            Array.FindLastIndex(_edit.Annotations, annotation => HitAnnotation(annotation, position));
        if (hit >= 0 && e.ClickCount == 2)
        {
            _resizeHandle = -1;
            SelectAnnotation(hit);
            _text.Focus();
            _text.SelectAll();
            e.Handled = true;
            return;
        }
        if (_tool == CaptureTool.Select && _resizeHandle < 0)
        {
            SelectAnnotation(hit);
            if (hit < 0) return;
        }
        _moveSelectedAnnotation = hitsSelection && _resizeHandle < 0;
        if (!IsSelectionGesture && (hit >= 0 || _selected >= 0))
            _clickAnnotation = hit;
        _pressPosition = position;
        _gesturePointerPosition = position;
        _strokeGuide = IsSelectionGesture ? null : FindRulerGuide(position);
        _start = _end = AnnotationGesturePoint(position);

        _stroke.Clear();
        _stroke.Add(_start);
        _gesture = e.Pointer;
        e.Pointer.Capture(_imageArea);
        e.Handled = true;
    }

    private void MoveAnnotationGesture(object? sender, PointerEventArgs e)
    {
        if (_rightPanPointer == e.Pointer)
        {
            UpdateRightPan(e.GetPosition(_imageViewport));
            e.Handled = true;
            return;
        }
        if (UpdateRulerDrag(e)) return;
        if (_cropPointer == e.Pointer)
        {
            UpdateCropDrag(e.GetPosition(_imageArea));
            e.Handled = true;
            return;
        }
        if (_gesture != e.Pointer) return;
        var position = e.GetPosition(_imageArea);
        if (_clickAnnotation is not null)
        {
            if ((position - _pressPosition).Magnitude() <= AnnotationClickSlop) return;
            _clickAnnotation = null;
            if (_selected >= 0) SelectAnnotation(-1);
        }
        _resizeWithRatio = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _gesturePointerPosition = position;
        _end = AnnotationGestureEndPoint(position, _resizeWithRatio);
        if (_resizeHandle >= 0 && SelectedAnnotation is { Tool: CaptureTool.Text } text)
            DisplayFontSize(TransformAnnotation(text).FontSize);
        if (!IsSelectionGesture && _strokeGuide is null && _tool is (CaptureTool.Highlight or CaptureTool.Freehand) &&
            _stroke[^1] != _end) _stroke.Add(_end);
        if (IsSelectionGesture || _tool != CaptureTool.Mosaic) QueueGesturePreview();
        _imageArea.RefreshSelection();
    }

    private void UpdateRightPan(Point position)
    {
        var delta = position - _rightPanStart;
        if (!_rightPanDragged && delta.Magnitude() <= 3) return;
        _rightPanDragged = true;

        var image = ImageBounds;
        var viewport = _imageViewport.Viewport;
        var offset = _imageViewport.Offset;
        // Keep enough of the image visible to grab again, including at fit-to-window zoom.
        var visibleWidth = Math.Min(24, Math.Min(image.Width, viewport.Width) / 2);
        var visibleHeight = Math.Min(24, Math.Min(image.Height, viewport.Height) / 2);
        var pan = _rightPanOrigin + new Vector(delta.X, delta.Y);
        _canvasPan = new Vector(
            Math.Clamp(pan.X, offset.X + visibleWidth - image.Right + _canvasPan.X,
                offset.X + viewport.Width - visibleWidth - image.Left + _canvasPan.X),
            Math.Clamp(pan.Y, offset.Y + visibleHeight - image.Bottom + _canvasPan.Y,
                offset.Y + viewport.Height - visibleHeight - image.Top + _canvasPan.Y));
        _imageArea.UpdateImageLayout();
    }

    private Point AnnotationGestureEndPoint(Point position, bool constrainAngle)
    {
        if (!constrainAngle || !IsDrawingStraightAnnotation) return AnnotationGesturePoint(position);

        var start = ToImageDisplay(_start);
        var delta = position - start;
        const double angleStep = Math.PI / 4;
        var angle = Math.Round(Math.Atan2(delta.Y, delta.X) / angleStep) * angleStep;
        var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
        var minimum = 0.0;
        var maximum = Math.Max(0, Dot(delta, direction));
        var image = ImageBounds;
        if (!LimitAxis(start.X, direction.X, image.Left, image.Right, ref minimum, ref maximum) ||
            !LimitAxis(start.Y, direction.Y, image.Top, image.Bottom, ref minimum, ref maximum)) return _start;
        return ImagePoint(start + direction * maximum);
    }

    private void RefreshStraightAnnotationAngle(KeyEventArgs e, bool shiftHeld)
    {
        if (e.Key is not (Key.LeftShift or Key.RightShift) || _gesture is null ||
            _clickAnnotation is not null || !IsDrawingStraightAnnotation) return;
        _end = AnnotationGestureEndPoint(_gesturePointerPosition, shiftHeld);
        QueueGesturePreview();
    }

    private void DrawMosaicPreview(DrawingContext context)
    {
        var start = ToImageDisplay(_start);
        var end = ToImageDisplay(_end);
        var bounds = new Rect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));
        if (bounds.Width < 1 || bounds.Height < 1) return;

        var cell = Math.Max(6, Math.Ceiling(Math.Max(bounds.Width, bounds.Height) / 64));
        var columns = (int)Math.Ceiling(bounds.Width / cell);
        var rows = (int)Math.Ceiling(bounds.Height / cell);
        for (var row = 0; row < rows; row++)
        {
            var y = row * cell;
            for (var column = 0; column < columns; column++)
            {
                var x = column * cell;
                var tone = (column * 13 + row * 7 + (column ^ row) / 3) % MosaicPreviewTones.Length;
                context.FillRectangle(MosaicPreviewTones[tone], new Rect(bounds.X + x, bounds.Y + y,
                    Math.Min(cell, bounds.Width - x), Math.Min(cell, bounds.Height - y)));
            }
        }
        context.DrawRectangle(null, MosaicPreviewPen, bounds);
    }

    private void QueueGesturePreview()
    {
        if (_gesturePreviewQueued || _gesturePreviewFailed) return;
        _gesturePreviewQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _gesturePreviewQueued = false;
            if (_gesture is null) return;
            var annotations = GestureAnnotations();
            if (annotations is null)
            {
                _image.Source = _editedBitmap ?? _originalBitmap;
                return;
            }
            try { DrawGesturePreview(annotations); }
            catch (Exception ex)
            {
                ReleaseGesturePreview();
                _gesturePreviewFailed = true;
                _status.Text = "操作中のプレビューを表示できません。 " + ex.Message;
            }
        }, DispatcherPriority.Render);
    }

    private CaptureAnnotation[]? GestureAnnotations()
    {
        if (!IsSelectionGesture)
            return DraftAnnotation() is { } draft ? [.. _edit.Annotations, draft] : null;
        if (SelectedAnnotation is not { } selected) return null;
        var annotations = (CaptureAnnotation[])_edit.Annotations.Clone();
        annotations[_selected] = TransformAnnotation(selected);
        return annotations;
    }

    private CaptureAnnotation? DraftAnnotation()
    {
        var delta = _end - _start;
        if ((_tool is CaptureTool.Rectangle or CaptureTool.Ellipse or CaptureTool.Fill or CaptureTool.Mosaic) &&
            (Math.Abs(delta.X) * _edit.Size.Width < 1 || Math.Abs(delta.Y) * _edit.Size.Height < 1)) return null;
        if ((_tool is CaptureTool.Arrow or CaptureTool.Line) && _start == _end) return null;

        Point[] points = _tool switch
        {
            CaptureTool.Text => [_start],
            CaptureTool.Highlight or CaptureTool.Freehand => [.. _stroke, _end],
            _ => [_start, _end]
        };
        return new CaptureAnnotation(_tool, points, SelectedColor, SelectedLineWidth,
            _tool == CaptureTool.Text ? "テキスト" : "");
    }

    private void DrawGesturePreview(CaptureAnnotation[] annotations)
    {
        var display = ImageBounds.Size;
        var density = TopLevel.GetTopLevel(_imageArea)?.RenderScaling ?? 1;
        var scale = Math.Min(1, display.Width * density / _edit.Size.Width);
        if (scale <= 0 || !double.IsFinite(scale)) return;
        var size = new PixelSize(Math.Max(1, (int)Math.Round(_edit.Size.Width * scale)),
            Math.Max(1, (int)Math.Round(_edit.Size.Height * scale)));
        if (_gesturePreview is null || _gesturePreview.PixelSize != size)
        {
            using var original = SKBitmap.Decode(_originalPng)
                ?? throw new InvalidOperationException("撮影画像を読み込めません。");
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var resized = new SKBitmap(info);
            var previous = _gesturePreview;
            try
            {
                if (resized.GetPixels() == IntPtr.Zero)
                    throw new InvalidOperationException("プレビュー用の画像を生成できません。");
                using (var canvas = new SKCanvas(resized))
                using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High })
                {
                    canvas.Clear(SKColors.Transparent);
                    (_edit with { Size = size }).DrawBase(canvas, original, paint);
                }
                _gesturePreview = new WriteableBitmap(size, new Vector(96, 96),
                    Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
            }
            catch
            {
                resized.Dispose();
                throw;
            }
            _gesturePreviewSource?.Dispose();
            _gesturePreviewSource = resized;
            _image.Source = _gesturePreview;
            previous?.Dispose();
        }

        using (var buffer = _gesturePreview.Lock())
        using (var pixels = new SKBitmap())
        {
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            if (!pixels.InstallPixels(info, buffer.Address, buffer.RowBytes))
                throw new InvalidOperationException("プレビュー用の画像を確保できません。");
            (_edit with { Size = size, Annotations = annotations }).Draw(_gesturePreviewSource!, pixels, scale, preview: true);
        }
        _image.Source = _gesturePreview;
        _image.InvalidateVisual();
    }

    private void ReleaseGesturePreview()
    {
        if (_gesturePreview is not null)
        {
            _image.Source = _editedBitmap ?? _originalBitmap;
            _gesturePreview.Dispose();
            _gesturePreview = null;
        }
        _gesturePreviewSource?.Dispose();
        _gesturePreviewSource = null;
    }

    private void EndAnnotationGesture(object? sender, PointerReleasedEventArgs e)
    {
        if (_rightPanPointer == e.Pointer)
        {
            if (e.InitialPressMouseButton != MouseButton.Right &&
                e.GetCurrentPoint(_imageArea).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonReleased) return;
            UpdateRightPan(e.GetPosition(_imageViewport));
            _rightPanPointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_rulerPointer == e.Pointer && e.InitialPressMouseButton == MouseButton.Left)
        {
            UpdateRulerDrag(e);
            EndRulerDrag();
            e.Pointer.Capture(null);
            return;
        }
        if (_cropPointer == e.Pointer && e.InitialPressMouseButton == MouseButton.Left)
        {
            UpdateCropDrag(e.GetPosition(_imageArea));
            _cropPointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_gesture != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        var position = e.GetPosition(_imageArea);
        if (_clickAnnotation is { } index && (position - _pressPosition).Magnitude() <= AnnotationClickSlop)
        {
            ClearAnnotationGesture();
            e.Pointer.Capture(null);
            SelectAnnotation(index);
            e.Handled = true;
            return;
        }
        if (_clickAnnotation is not null && _selected >= 0) SelectAnnotation(-1);
        _resizeWithRatio = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _end = AnnotationGestureEndPoint(position, _resizeWithRatio);
        var isSelection = IsSelectionGesture;
        var transformed = isSelection && SelectedAnnotation is { } selected
            ? TransformAnnotation(selected) : null;
        var draft = isSelection ? null : DraftAnnotation();
        ClearAnnotationGesture();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (isSelection)
        {
            if (transformed is not null) ReplaceAnnotation(transformed);
            return;
        }
        if (draft is not { } mark) return;
        Commit(_edit with { Annotations = [.. _edit.Annotations, mark] }, -1);
    }

    private void ClearAnnotationGesture()
    {
        _gesture = null;
        _clickAnnotation = null;
        _moveSelectedAnnotation = false;
        _strokeGuide = null;
        if (_resizeHandle >= 0 && SelectedAnnotation is { Tool: CaptureTool.Text } text)
            DisplayFontSize(text.FontSize);
        _resizeHandle = -1;
        _gesturePreviewFailed = false;
        ReleaseGesturePreview();
        _stroke.Clear();
        _imageArea.RefreshSelection();
    }

    private sealed class CaptureCanvas : Panel
    {
        private readonly SelectionLayer _selection;
        private readonly ScreenCaptureEditorWindow _owner;

        internal CaptureCanvas(ScreenCaptureEditorWindow owner)
        {
            // Receive pointer input even where the image is transparent.
            _owner = owner;
            Background = Brushes.Transparent;
            ClipToBounds = true;
            _selection = new SelectionLayer(owner) { IsHitTestVisible = false };
            Children.Add(new Canvas { IsHitTestVisible = false, Children = { owner._image } });
            Children.Add(_selection);
        }

        internal void RefreshSelection() => _selection.InvalidateVisual();

        internal void UpdateImageLayout()
        {
            var bounds = _owner.ImageBounds;
            var image = _owner._image;
            image.Width = bounds.Width;
            image.Height = bounds.Height;
            Canvas.SetLeft(image, bounds.X);
            Canvas.SetTop(image, bounds.Y);
            RefreshSelection();
        }
    }

    private sealed class SelectionLayer(ScreenCaptureEditorWindow owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            var image = owner.ImageBounds;
            if (image.Width <= 0 || image.Height <= 0) return;
            if (owner._crop is { } crop)
            {
                owner.DrawCrop(context, crop, image);
                return;
            }
            if (owner._rulerVisible) owner.DrawRuler(context);
            using var clip = context.PushClip(image);
            if (owner._gesture is not null && !owner.IsSelectionGesture && owner._clickAnnotation is null)
            {
                if (owner._tool == CaptureTool.Mosaic) owner.DrawMosaicPreview(context);
                return;
            }
            if (owner._wholeImageSelected)
                context.DrawRectangle(null, SelectionPen, image.Deflate(0.5));
            else if (owner.SelectedAnnotation is { } mark)
            {
                if (owner._gesture is not null && owner.IsSelectionGesture)
                    mark = owner.TransformAnnotation(mark);
                if (mark.HasEndpoints)
                {
                    var start = owner.ToImageDisplay(mark.Points[0]);
                    var end = owner.ToImageDisplay(mark.Points[^1]);
                    context.DrawLine(SelectionPen, start, end);
                    ShapeResizeHandles.DrawEndpoint(context, start, SelectionPen, 4);
                    ShapeResizeHandles.DrawEndpoint(context, end, SelectionPen, 4);
                }
                else
                {
                    var bounds = owner.SelectionBounds(mark);
                    context.DrawRectangle(null, SelectionPen, bounds);
                    var handles = ShapeResizeHandles.Positions(bounds);
                    for (var index = 0; index < handles.Length; index++)
                        if (mark.Tool != CaptureTool.Text || index % 2 == 0)
                            ShapeResizeHandles.Draw(context, handles[index], SelectionPen, 3);
                }
            }
        }
    }
}
