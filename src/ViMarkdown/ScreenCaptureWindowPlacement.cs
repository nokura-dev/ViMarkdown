using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private const string ScreenCapturePlacementKey = "screen-capture-window-placement";
    private const int ScreenCaptureWindowOffset = 24;
    private sealed record CapturePlacement(int X, int Y, int? ScreenX = null, int? ScreenY = null, string? DisplayName = null);

    private readonly List<ScreenCaptureEditorWindow> _captureWindows = [];

    private async Task<bool> CloseCaptureWindowsAsync()
    {
        foreach (var window in _captureWindows.ToArray())
            if (!await window.RequestCloseAsync()) return false;
        return true;
    }

    private void ConfigureScreenCapturePlacement(ScreenCaptureEditorWindow window, PixelSize image, Screen? target)
    {
        var store = _store;
        CapturePlacement? saved = null;
        try
        {
            if (store.GetSetting(ScreenCapturePlacementKey) is { } json)
                saved = JsonSerializer.Deserialize<CapturePlacement>(json);
        }
        catch (JsonException) { /* Use the default placement for invalid saved settings. */ }

        var screen = target ?? Screens.Primary;
        void PlaceOnScreen(Screen display, double imageScaling)
        {
            var area = display.WorkingArea;
            var scaling = display.Scaling;
            // Window dimensions describe the client area. Leave space for native chrome.
            const double sideChrome = 16;
            const double verticalChrome = 42;
            const double imageMargin = 24;
            var horizontalUi = EditorWindowLayout.PropertyPanelWidth + 2 * EditorWindowLayout.PropertyPanelMargin + imageMargin;
            var maxWidth = Math.Max(1, Math.Floor(area.Width / scaling - sideChrome));
            var maxHeight = Math.Max(1, Math.Floor(area.Height / scaling - verticalChrome));
            var verticalUi = window.MeasureCaptureChrome(maxWidth) + imageMargin;
            var zoom = Math.Min(1, Math.Min(Math.Max(1, maxWidth - horizontalUi) * imageScaling / image.Width,
                Math.Max(1, maxHeight - verticalUi) * imageScaling / image.Height));
            window.MinHeight = Math.Min(window.MinHeight, maxHeight);
            window.Width = Math.Clamp(Math.Ceiling(image.Width * zoom / imageScaling + horizontalUi), window.MinWidth, maxWidth);
            window.Height = Math.Clamp(Math.Ceiling(image.Height * zoom / imageScaling + verticalUi), window.MinHeight, maxHeight);
            window.SetInitialImageZoom(zoom);

            var right = Math.Max(area.X, area.Right - (int)Math.Ceiling((window.Width + sideChrome) * scaling));
            var bottom = Math.Max(area.Y, area.Bottom - (int)Math.Ceiling((window.Height + verticalChrome) * scaling));
            var latest = _captureWindows.LastOrDefault(w => w != window && w.IsVisible && w.WindowState == WindowState.Normal &&
                Screens.ScreenFromWindow(w)?.Bounds == display.Bounds);
            PixelPoint? anchor = latest?.Position;
            if (anchor is null && saved is { } previous)
            {
                var point = new PixelPoint(previous.X, previous.Y);
                var sameScreen = previous.ScreenX.HasValue && previous.ScreenY.HasValue
                    ? previous.ScreenX == display.Bounds.X && previous.ScreenY == display.Bounds.Y &&
                      (previous.DisplayName is null || previous.DisplayName == display.DisplayName)
                    : Screens.ScreenFromPoint(point)?.Bounds == display.Bounds;
                if (sameScreen) anchor = point;
            }

            var x = anchor.HasValue ? Math.Clamp(anchor.Value.X, area.X, right) : area.X + (right - area.X) / 2;
            var y = anchor.HasValue ? Math.Clamp(anchor.Value.Y, area.Y, bottom) : area.Y + (bottom - area.Y) / 2;
            if (latest is not null)
            {
                var offset = (int)Math.Ceiling(ScreenCaptureWindowOffset * scaling);
                x = x + offset <= right ? x + offset : area.X;
                y = y + offset <= bottom ? y + offset : area.Y;
            }

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(x, y);
        }

        if (screen is not null)
            PlaceOnScreen(screen, screen.Scaling);

        CapturePlacement? lastNormal = null;
        var opened = false;
        void RememberPlacement()
        {
            if (!opened || window.WindowState != WindowState.Normal) return;
            var position = window.Position;
            var monitor = Screens.ScreenFromWindow(window) ?? Screens.ScreenFromPoint(position);
            lastNormal = new(position.X, position.Y, monitor?.Bounds.X, monitor?.Bounds.Y, monitor?.DisplayName);
        }

        window.Opened += (_, _) =>
        {
            opened = true;
            _captureWindows.Add(window);
            RememberPlacement();
            Dispatcher.UIThread.Post(() =>
            {
                if (!window.IsVisible) return;
                if (screen is not null)
                    PlaceOnScreen(screen, window.RenderScaling);
                window.FinalizeInitialImageZoom();
                RememberPlacement();
            }, DispatcherPriority.Loaded);
        };
        window.PositionChanged += (_, _) => RememberPlacement();
        window.Closing += (_, _) => RememberPlacement();
        window.Closed += (_, _) =>
        {
            _captureWindows.Remove(window);
            if (lastNormal is not { } placement) return;
            try { store.SetSetting(ScreenCapturePlacementKey, JsonSerializer.Serialize(placement)); }
            catch (Exception ex) { Trace.TraceWarning("キャプチャウィンドウ位置の保存失敗: " + ex.Message); }
        };
    }
}
