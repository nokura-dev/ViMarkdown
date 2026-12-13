using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace ViMarkdown;

internal sealed partial class ScreenCaptureEditorWindow : Window
{
    private readonly TextBlock _status = new() { Foreground = WorkspaceColors.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> _outputButtons = [];
    private bool _outputRunning;
    private bool _askingToClose;
    private bool _closeApproved;
    private readonly Func<Task<string?>> _primaryOutput;
    private readonly string _primaryOutputLabel;
    private readonly bool _overwriteImage;
    private readonly Func<Task<string?>> _outputToPng;
    private readonly WrapPanel _toolbarTools;
    private readonly WrapPanel _toolbarProperties;
    private readonly Grid _toolbar;
    private readonly Control _statusBar;

    internal ScreenCaptureEditorWindow(Bitmap bitmap, byte[] png, DateTimeOffset capturedAt, int sequence,
        Func<byte[], string> savePrimary, bool overwriteImage = false)
    {
        _overwriteImage = overwriteImage;
        Title = overwriteImage ? "ViMarkdown — 画像の注釈・編集" : $"ViMarkdown — 画面キャプチャ {sequence}";
        _primaryOutputLabel = overwriteImage ? "画像を上書き保存" : "ページへ出力";
        Width = 980;
        Height = 520;
        MinWidth = 560;
        MinHeight = 180;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = WorkspaceColors.Editor;
        Foreground = WorkspaceColors.Text;
        FontFamily = Typography.JapaneseUiFont;
        DiagramDialogs.ApplyControlAppearance(this);

        _toolbarTools = new WrapPanel
        {
            Orientation = Orientation.Horizontal, ItemSpacing = 3, LineSpacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        var tools = _toolbarTools;
        _primaryOutput = () => Task.FromResult<string?>(savePrimary(_renderedPng));
        _outputToPng = () => SavePngAsync(_renderedPng, capturedAt);
        tools.Children.Add(OutputButton(overwriteImage ? "image-overwrite" : "page",
            _primaryOutputLabel, _primaryOutput, closeOnSuccess: true));
        tools.Children.Add(OutputButton("save", "PNG保存", _outputToPng, closeOnSuccess: true));
        ConfigureAnnotations(bitmap, png, tools);
        var propertyPanel = EditorWindowLayout.PropertyPanel(this, BuildAnnotationProperties());
        var workspace = new Grid
        {
            ClipToBounds = true,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition
                {
                    Width = new GridLength(EditorWindowLayout.PropertyPanelWidth + 2 * EditorWindowLayout.PropertyPanelMargin)
                }
            },
            Children = { BuildImageViewport() }
        };
        Grid.SetColumn(propertyPanel, 1);
        workspace.Children.Add(propertyPanel);
        var status = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12,
            Children = { _imageDimensions, _status }
        };
        _toolbarProperties = BuildImageToolbar();
        _toolbar = new Grid
        {
            Margin = new Thickness(8, 5),
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto")
        };
        Grid.SetColumn(_toolbarProperties, 1);
        _toolbar.Children.Add(_toolbarTools);
        _toolbar.Children.Add(_toolbarProperties);
        _statusBar = EditorWindowLayout.StatusBar(status, () => ImageZoom,
            zoom => SetImageZoom(zoom), FitCaptureImage, handler => ImageZoomChanged += handler);
        Content = EditorWindowLayout.Create(_toolbar, workspace, _statusBar);
        void EnsureImageFocus()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsActive && !IsKeyboardFocusWithin) _imageArea.Focus();
            }, DispatcherPriority.Loaded);
        }
        Opened += async (_, _) =>
        {
            EnsureImageFocus();
            if (!_overwriteImage) await CopyWholeImageAsync();
        };
        Activated += (_, _) =>
        {
            MacInputMode.SynchronizeMainWindow(this);
            EnsureImageFocus();
        };

        AddHandler(KeyDownEvent, async (_, e) =>
        {
            RefreshStraightAnnotationAngle(e, shiftHeld: true);
            if (EditorWindowLayout.HandleZoomShortcut(e, () => ResetCaptureView(fit: false), FitCaptureImage)) return;
            if (_crop is not null && e.KeyModifiers == KeyModifiers.None &&
                (e.Key is Key.Enter or Key.Escape))
            {
                e.Handled = true;
                if (e.Key == Key.Enter) ConfirmCrop();
                else CancelCrop();
                return;
            }
            if (e.KeyModifiers != KeyModifiers.Control &&
                (!OperatingSystem.IsMacOS() || e.KeyModifiers != KeyModifiers.Meta)) return;

            switch (e.Key)
            {
                case Key.C:
                    e.Handled = true;
                    await CopyWholeImageAsync();
                    break;
                case Key.S:
                    e.Handled = true;
                    await RunOutputAsync(_primaryOutputLabel, _primaryOutput, closeOnSuccess: true);
                    break;
                case Key.R:
                    e.Handled = true;
                    ToggleRuler();
                    break;
                case Key.Z:
                    e.Handled = true;
                    StepHistory(_undo, _redo);
                    break;
                case Key.Y:
                    e.Handled = true;
                    StepHistory(_redo, _undo);
                    break;
            }
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => RefreshStraightAnnotationAngle(e, e.KeyModifiers.HasFlag(KeyModifiers.Shift)),
            RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (!_imageArea.IsKeyboardFocusWithin) return;
            if (e.Key is Key.Delete or Key.Back)
            {
                DeleteAnnotation();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                var pointer = _gesture;
                ClearAnnotationGesture();
                pointer?.Capture(null);
                SelectAnnotation(-1);
                e.Handled = true;
            }
        };
        Closing += (_, e) =>
        {
            if (_closeApproved) return;
            e.Cancel = true;
            _ = RequestCloseAsync();
        };
        Closed += (_, _) =>
        {
            _annotationUpdateTimer.Stop();
            _rulerAngleTimer.Stop();
            CancelCrop();
            ClearAnnotationGesture();
            _editedBitmap?.Dispose();
            bitmap.Dispose();
        };
    }

    internal async Task<bool> RequestCloseAsync()
    {
        if (!IsVisible) return true;
        if (_askingToClose || _outputRunning) return false;
        _askingToClose = true;
        try
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            var choice = await DiagramDialogs.ShowChoiceAsync(this, _overwriteImage ? "画像の編集を閉じる" : "キャプチャを閉じる",
                new TextBlock { Text = _overwriteImage ? "この画像の編集を保存しますか？" : "このキャプチャを保存しますか？",
                    TextWrapping = TextWrapping.Wrap },
                [("キャンセル", 0), ("保存せず閉じる", 1), ("PNG保存", 2), (_primaryOutputLabel, 3)], width: 500);
            switch (choice)
            {
                case 1: CloseAfterConfirmation(); break;
                case 2: await RunOutputAsync("PNG保存", _outputToPng, closeOnSuccess: true); break;
                case 3: await RunOutputAsync(_primaryOutputLabel, _primaryOutput, closeOnSuccess: true); break;
            }
            return !IsVisible;
        }
        catch (Exception ex)
        {
            _status.Text = "終了できませんでした。 " + ex.Message;
            return false;
        }
        finally { _askingToClose = false; }
    }

    private void CloseAfterConfirmation()
    {
        if (!IsVisible) return;
        _closeApproved = true;
        try { Close(); }
        finally { _closeApproved = false; }
    }

    internal double MeasureCaptureChrome(double availableWidth)
    {
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        _toolbarTools.Measure(unbounded);
        _toolbarProperties.Measure(unbounded);
        // Round each group independently so layout rounding cannot wrap its last button.
        var left = Math.Ceiling(_toolbarTools.DesiredSize.Width);
        var right = Math.Ceiling(_toolbarProperties.DesiredSize.Width);
        var margins = _toolbar.Margin.Left + _toolbar.Margin.Right;
        var oneRowWidth = Math.Ceiling(left + right + margins) + 2;
        var split = oneRowWidth > availableWidth;

        _toolbar.ColumnDefinitions[0].Width = split ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetColumnSpan(_toolbarTools, split ? 2 : 1);
        Grid.SetRow(_toolbarProperties, split ? 1 : 0);
        Grid.SetColumn(_toolbarProperties, split ? 0 : 1);
        Grid.SetColumnSpan(_toolbarProperties, split ? 2 : 1);

        var requiredWidth = split ? Math.Ceiling(Math.Max(left, right) + margins) + 2 : oneRowWidth;
        MinWidth = Math.Min(availableWidth, Math.Max(560, requiredWidth));
        var layoutSize = new Size(MinWidth, double.PositiveInfinity);
        _toolbar.Measure(layoutSize);
        _statusBar.Measure(layoutSize);
        // Include the one-unit divider above and below the editing area.
        var chromeHeight = _toolbar.DesiredSize.Height + _statusBar.DesiredSize.Height + 2;
        MinHeight = Math.Max(180, Math.Ceiling(chromeHeight) + 64);
        return chromeHeight;
    }

    private Task CopyWholeImageAsync() => RunOutputAsync("クリップボードへコピー", async () =>
    {
        SelectAnnotation(-1);
        _wholeImageSelected = true;
        _imageArea.RefreshSelection();
        var clipboard = Clipboard ?? throw new InvalidOperationException("クリップボードを利用できません。");
        await ClipboardImageData.SetPngAsync(clipboard, _renderedPng);
        return "画像をクリップボードへコピーしました。";
    });

    private Button OutputButton(string icon, string label, Func<Task<string?>> output, bool closeOnSuccess = false)
    {
        var button = ToolbarButtons.Create(icon, label, label);
        _outputButtons.Add(button);
        button.Click += async (_, _) => await RunOutputAsync(label, output, closeOnSuccess);
        return button;
    }

    private async Task RunOutputAsync(string label, Func<Task<string?>> output, bool closeOnSuccess = false)
    {
        if (_outputRunning) return;
        _outputRunning = true;
        foreach (var control in _outputButtons) control.IsEnabled = false;
        var previous = _status.Text;
        _status.Text = label + "中…";
        string? result = null;
        try
        {
            ApplyPendingAnnotationProperties();
            result = await output();
            _status.Text = result ?? previous;
        }
        catch (Exception ex) { _status.Text = label + "に失敗しました。 " + ex.Message; }
        finally
        {
            foreach (var control in _outputButtons) control.IsEnabled = true;
            _outputRunning = false;
        }
        if (closeOnSuccess && result is not null) CloseAfterConfirmation();
    }

    private async Task<string?> SavePngAsync(byte[] png, DateTimeOffset capturedAt)
    {
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "PNG画像を保存",
            SuggestedFileName = "画面キャプチャ-" + capturedAt.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture) + ".png",
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("PNG画像") { Patterns = ["*.png"], MimeTypes = ["image/png"] }]
        });
        if (file is null || !IsVisible) return null;
        var path = file.TryGetLocalPath() ?? throw new InvalidOperationException("ローカルの保存先を選択してください。");
        await Task.Run(() => AtomicFile.Write(path, png));
        return "PNG画像を保存しました。";
    }

}
