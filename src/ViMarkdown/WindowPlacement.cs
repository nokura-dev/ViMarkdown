using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private const string LastDetachedEditorPlacementKey = "last-editor-window-placement";
    private sealed record Placement(int X, int Y, double Width, double Height, bool Maximized);
    private Placement? _normalPlacement;
    private bool _placementOpened;
    private MainWindow? _lastActiveDetachedEditor;

    private string WindowPlacementSettingKey => IsDetachedEditor
        ? "editor-window-placement:" + _detachedPageId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : "window-placement";

    private void ConfigureWindowPlacement()
    {
        var saved = ReadWindowPlacement(WindowPlacementSettingKey);
        if (_workspaceOwner is { } workspace)
        {
            if (saved is null)
            {
                var lastEditor = workspace._lastActiveDetachedEditor;
                lastEditor?.RememberNormalPlacement();
                var recent = lastEditor?._normalPlacement ?? ReadWindowPlacement(LastDetachedEditorPlacementKey);
                if (recent is not null) saved = recent with { Maximized = false };
            }
            Activated += RememberDetachedEditorActivation;
        }

        if (saved is { } placement)
        {
            Width = Math.Max(MinWidth, placement.Width);
            Height = Math.Max(Math.Max(MinHeight, 200), placement.Height);
            var position = new PixelPoint(placement.X, placement.Y);
            var screen = Screens.ScreenFromPoint(position) ?? Screens.Primary;
            if (screen is not null)
            {
                var area = screen.WorkingArea;
                Width = Math.Max(MinWidth, Math.Min(Width, area.Width / screen.Scaling));
                Height = Math.Max(MinHeight, Math.Min(Height, area.Height / screen.Scaling));
                position = new PixelPoint(
                    Math.Clamp(position.X, area.X, Math.Max(area.X, area.Right - (int)Math.Ceiling(Width * screen.Scaling))),
                    Math.Clamp(position.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(Height * screen.Scaling))));
            }
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = position;
            _normalPlacement = new(position.X, position.Y, Width, Height, false);
            if (placement.Maximized) WindowState = WindowState.Maximized;
        }

        Opened += (sender, e) =>
        {
            _placementOpened = true;
            RememberNormalPlacement();
            if (!IsDetachedEditor) return;
            RememberDetachedEditorActivation(sender, e);
            try { SaveWindowPlacement(); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("別ウィンドウの配置の保存失敗: " + ex.Message); }
        };
        PositionChanged += (_, _) => RememberNormalPlacement();
        SizeChanged += (_, _) => RememberNormalPlacement();
    }

    private Placement? ReadWindowPlacement(string key)
    {
        try
        {
            if (_store.GetSetting(key) is { } json && JsonSerializer.Deserialize<Placement>(json) is { } placement &&
                double.IsFinite(placement.Width) && double.IsFinite(placement.Height) && placement.Width > 0 && placement.Height > 0)
                return placement;
        }
        catch (JsonException) { /* Ignore invalid settings and try the next placement. */ }
        return null;
    }

    private void RememberDetachedEditorActivation(object? sender, EventArgs e)
    {
        if (_workspaceOwner is { _closingWorkspace: false, _switchingWorkspace: false } workspace)
            workspace._lastActiveDetachedEditor = this;
    }

    private void RememberNormalPlacement()
    {
        // Keep the restored size when closing a maximized or minimized window.
        var size = ClientSize;
        if (!_placementOpened || _isSlideshow || WindowState != WindowState.Normal || size.Width <= 0 || size.Height <= 0) return;
        _normalPlacement = new(Position.X, Position.Y, size.Width, size.Height, false);
    }

    private void SaveWindowPlacement()
    {
        if (_normalPlacement is not { } placement) return;
        var json = JsonSerializer.Serialize(placement with
        {
            Maximized = (_isSlideshow ? _slideshowWindowState : WindowState) == WindowState.Maximized
        });
        _store.SetSetting(WindowPlacementSettingKey, json);
        if (ReferenceEquals(_workspaceOwner?._lastActiveDetachedEditor, this))
            _store.SetSetting(LastDetachedEditorPlacementKey, json);
    }
}
