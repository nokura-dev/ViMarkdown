using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private const int SlideshowZoomStep = 25;
    private const int SlideshowMinZoom = 25;
    private const int SlideshowMaxZoom = 300;
    private int _slideshowZoom = 100;
    private Action<int>? _setSlideshowZoom;
    private Action? _fitSlideshow;
    private bool _isSlideshow;
    private Control? _slideshowWorkspace;
    private WindowState _slideshowWindowState;
    private double _slideshowMinWidth, _slideshowMinHeight;

    private void StartSlideshow()
    {
        if (_isSlideshow || IsPageDetached || _activePageId is null || !_vimInputTail.IsCompleted || _workspaceShortcutRunning ||
            OwnedWindows.Any(w => w.IsVisible)) return;
        _ime.Cancel();
        _commandPrompt = null;
        _promptOpeningText = null;
        SwitchMode(EditorMode.Normal, focusEditor: false);
        CancelPendingCommand();
        // Do not let deferred mode-switch alignment scroll the full-screen view.
        ++_modeSwitchGeneration;
        RememberNormalPlacement();
        _slideshowWindowState = WindowState;
        _slideshowMinWidth = MinWidth;
        _slideshowMinHeight = MinHeight;
        _slideshowWorkspace = (Control)Content!;
        var offset = _preview.Offset;
        _isSlideshow = true;
        _rich.IsPresentation = true;
        _editorArea.Children.Remove(_preview);
        _slideshowZoom = 100;
        Content = CreateSlideshowView();
        MinWidth = MinHeight = 0;
        WindowState = WindowState.FullScreen;
        _rich.InvalidateVisual();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isSlideshow) return;
            UpdateLayout();
            _preview.Offset = offset;
            _rich.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void StopSlideshow()
    {
        if (!_isSlideshow) return;
        var offset = _preview.Offset * (100.0 / _slideshowZoom);
        var slideshow = (Grid)Content!;
        Content = null;
        slideshow.Children.Remove(_preview);
        _setSlideshowZoom = null;
        _fitSlideshow = null;
        _slideshowZoom = 100;
        _rich.PresentationScale = 1;
        _editorArea.Children.Insert(0, _preview);
        _rich.IsPresentation = false;
        Content = _slideshowWorkspace;
        _slideshowWorkspace = null;
        MinWidth = _slideshowMinWidth;
        MinHeight = _slideshowMinHeight;
        WindowState = _slideshowWindowState;
        _isSlideshow = false;
        _rich.InvalidateVisual();
        Dispatcher.UIThread.Post(() =>
        {
            if (_isSlideshow) return;
            UpdateLayout();
            _preview.Offset = offset;
            FocusEditingSurface();
        }, DispatcherPriority.Loaded);
    }

    private Grid CreateSlideshowView()
    {
        var zoomOut = CreateSlideshowZoomButton("−", "表示倍率を下げる");
        var zoomIn = CreateSlideshowZoomButton("＋", "表示倍率を上げる");
        var zoom = new TextBlock
        {
            Text = _slideshowZoom.ToString(CultureInfo.InvariantCulture),
            Width = 32,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = WorkspaceColors.Muted,
            Opacity = 0.55
        };
        _setSlideshowZoom = value => SetZoom(value);
        _fitSlideshow = FitPage;
        zoomOut.Click += (_, _) => SetZoom(_slideshowZoom - SlideshowZoomStep);
        zoomIn.Click += (_, _) => SetZoom(_slideshowZoom + SlideshowZoomStep);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 22, 14),
            Spacing = 4,
            Children = { zoomOut, zoom, zoomIn }
        };
        var view = new Grid { Children = { _preview, controls } };
        view.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if ((e.KeyModifiers & KeyModifiers.Control) == 0 || e.Delta.Y == 0) return;
            e.Handled = true;
            if (e.Delta.Y > 0 || _slideshowZoom > SlideshowMinZoom)
                SetZoom(_slideshowZoom + (e.Delta.Y > 0 ? SlideshowZoomStep : -SlideshowZoomStep));
        }, RoutingStrategies.Tunnel);
        return view;

        void FitPage()
        {
            UpdateLayout();
            var viewport = _preview.Viewport;
            if (viewport.Width <= 0 || viewport.Height <= 0) return;

            var low = 1;
            var high = 100;
            while (low < high)
            {
                var candidate = (low + high + 1) / 2;
                if (_rich.MeasurePresentationHeight(viewport.Width, candidate / 100.0) <= viewport.Height)
                    low = candidate;
                else
                    high = candidate - 1;
            }

            SetZoom(low, fittingPage: true);
            _preview.Offset = default;
        }

        void SetZoom(int requestedZoom, bool fittingPage = false)
        {
            var previousZoom = _slideshowZoom;
            var minimum = fittingPage ? 1 : SlideshowMinZoom;
            var nextZoom = Math.Clamp(requestedZoom, minimum, SlideshowMaxZoom);
            if (nextZoom == previousZoom) return;
            _slideshowZoom = nextZoom;
            var offset = _preview.Offset * ((double)_slideshowZoom / previousZoom);
            _rich.PresentationScale = _slideshowZoom / 100.0;
            zoom.Text = _slideshowZoom.ToString(CultureInfo.InvariantCulture);
            zoomOut.IsEnabled = _slideshowZoom > SlideshowMinZoom;
            zoomIn.IsEnabled = _slideshowZoom < SlideshowMaxZoom;
            UpdateLayout();
            _preview.Offset = offset;
        }
    }

    private static Button CreateSlideshowZoomButton(string symbol, string name)
    {
        var button = new Button
        {
            Content = symbol,
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(1),
            BorderBrush = WorkspaceColors.Accent,
            Foreground = WorkspaceColors.Accent,
            Background = WorkspaceColors.Editor,
            Opacity = 0.5,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false
        };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private bool HandleSlideshowKey(KeyEventArgs e)
    {
        if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
        {
            if (_isSlideshow) StopSlideshow();
            else StartSlideshow();
            e.Handled = true;
            return true;
        }
        if (!_isSlideshow) return false;
        if (EditorWindowLayout.HandleZoomShortcut(e, () => _setSlideshowZoom?.Invoke(100), () => _fitSlideshow?.Invoke()))
            return true;
        e.Handled = true;
        if (e.Key == Key.Escape) StopSlideshow();
        else if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Up or Key.Down)
        {
            var step = Math.Max(1, _rich.BodyLineHeight) * 3 * (_slideshowZoom / 100.0);
            _preview.Offset = new Vector(_preview.Offset.X,
                Math.Clamp(_preview.Offset.Y + (e.Key == Key.Up ? -step : step),
                    0, Math.Max(0, _preview.Extent.Height - _preview.Viewport.Height)));
        }
        return true;
    }
}
