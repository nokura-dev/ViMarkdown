using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private const string PlacementSettingKey = "diagram-window-placement";
    private sealed record Placement(int X, int Y, double Width, double Height, bool Maximized);
    private Placement? _normalPlacement;
    private bool _placementOpened;

    private void ConfigureDiagramWindowPlacement()
    {
        Placement? saved = null;
        try
        {
            if (_store.GetSetting(PlacementSettingKey) is { } json)
                saved = JsonSerializer.Deserialize<Placement>(json);
        }
        catch (JsonException) { /* Invalid preferences do not prevent opening a drawing. */ }

        if (saved is { } placement && double.IsFinite(placement.Width) && double.IsFinite(placement.Height)
            && placement.Width > 0 && placement.Height > 0)
        {
            Width = Math.Max(MinWidth, placement.Width);
            Height = Math.Max(MinHeight, placement.Height);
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
        Opened += (_, _) => { _placementOpened = true; RememberDiagramPlacement(); };
        PositionChanged += (_, _) => RememberDiagramPlacement();
        SizeChanged += (_, _) => RememberDiagramPlacement();
        // Persist while the owning workspace's DB is still open, including owner shutdown.
        Closing += (_, _) =>
        {
            if (_normalPlacement is not { } normal) return;
            try
            {
                _store.SetSetting(PlacementSettingKey, JsonSerializer.Serialize(normal with
                {
                    Maximized = WindowState == WindowState.Maximized
                }));
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("図面ウィンドウ位置の保存失敗: " + ex.Message); }
        };
    }

    private void RememberDiagramPlacement()
    {
        // A maximized/minimized window must not overwrite the last normal dimensions.
        if (!_placementOpened || WindowState != WindowState.Normal || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        _normalPlacement = new(Position.X, Position.Y, ClientSize.Width, ClientSize.Height, false);
    }
}
