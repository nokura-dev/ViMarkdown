using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Avalonia.Styling;
using Avalonia.Controls.Presenters;
using Path = Avalonia.Controls.Shapes.Path;

namespace ViMarkdown;

internal static class ToolbarButtons
{
    // Small, font-independent outline icons on a 16 × 16 grid.
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["table"] = "M2,2 H14 V14 H2 Z M2,6 H14 M2,10 H14 M6,2 V14 M10,2 V14",
        ["list"] = "M2,4 H3 M6,4 H14 M2,8 H3 M6,8 H14 M2,12 H3 M6,12 H14",
        ["code"] = "M5,3 L1,8 L5,13 M11,3 L15,8 L11,13 M9,2 L7,14",
        ["layers"] = "M2,5 L8,2 L14,5 L8,8 Z M2,8 L8,11 L14,8 M2,11 L8,14 L14,11",
        ["copy"] = "M6,12 H2 V2 H5 M9,2 H11 V6 M5,1 H9 V4 H5 Z M6,6 H15 V15 H6 Z",
        ["image"] = "M1,2 L15,2 L15,14 L1,14 Z M1,11 L5,7 L9,11 L12,8 L15,11 M10,5 L11,5",
        ["image-overwrite"] = "M7,2 H15 V14 H2 V10 M2,12 L5,9 L9,13 M9,11 L11,9 L15,13 M10,5 H11 M1,6 H7 M4,3 L7,6 L4,9",
        ["capture-crop"] = "M4,1 V12 H15 M1,4 H12 V15 M4,4 H12 V12",
        ["capture-line"] = "M2,14 L14,2",
        ["capture-arrow"] = "M2,14 L14,2 M8,2 H14 V8",
        ["capture-rectangle"] = "M2,3 H14 V13 H2 Z",
        ["capture-ellipse"] = "M14,8 A6,5 0 1 1 2,8 A6,5 0 1 1 14,8 Z",
        ["capture-freehand"] = "M2,13 L5.4,12.3 L14,3.7 L11.3,1 L2.7,9.6 Z M9.6,2.7 L12.3,5.4 M2,15 C4,13.4 5.6,16 8,14.5",
        ["capture-ruler"] = "M1,10 L10,1 L15,6 L6,15 Z M3.3,7.7 L5,9.4 M5.5,5.5 L7.8,7.8 M7.7,3.3 L9.4,5",
        ["capture-highlight"] = "M4.5,9 L9.5,2 Q10.2,1 11.2,1.7 L14,3.7 Q15,4.4 14.3,5.4 L9.3,12.4 L7.1,12.9 L4.7,11.2 Z M4.5,9 L9.3,12.4 M4.7,11.2 L3,13.5 L5.4,14.2 L7.1,12.9 M1.5,14.7 H5",
        ["capture-fill"] = "M3.4,6.2 C2.6,2.2 6,0.3 8.6,2.8 M5.1,3.9 L10.8,7.8 L7.4,12.8 Q6.8,13.6 6,13 L1.9,10.2 Q1,9.6 1.6,8.8 Z " +
            "M5.1,3.9 C6.3,2.3 11.9,6.2 10.8,7.8 C9.7,9.4 4,5.5 5.1,3.9 Z M13.2,8.7 Q15.2,11.3 15.2,12.4 A2,2 0 0 1 11.2,12.4 Q11.2,11.3 13.2,8.7 Z " +
            "M1.2,16.1 C3.4,15.3 6.2,15.7 8.2,15.6 C10.9,15.3 14.2,15.4 15.1,16.1 C14,16.8 10.4,16.4 8.1,16.6 C5.1,16.7 2.3,16.6 1.2,16.1 Z",
        ["tray-window"] = "M2,3 H14 Q15,3 15,4 V12 Q15,13 14,13 H2 Q1,13 1,12 V4 Q1,3 2,3 Z M1,6.5 H15 M3,4.8 H3.4 M5.2,4.8 H5.6",
        ["tray-diagram"] = "M5.5,1.5 H9.5 V5.5 H5.5 Z M7.5,5.5 V8 H3 V10 M7.5,8 H12 V10 M1,10 H5 V14 H1 Z M10,10 H14 V14 H10 Z M13.2,1 V5 M11.2,3 H15.2",
        ["tray-camera"] = "M2.5,5 H5 L6,3 H10 L11,5 H13.5 Q15,5 15,6.5 V12 Q15,13.5 13.5,13.5 H2.5 Q1,13.5 1,12 V6.5 Q1,5 2.5,5 Z M10.5,9 A2.5,2.5 0 1 1 5.5,9 A2.5,2.5 0 1 1 10.5,9 Z",
        ["tray-exit"] = "M7,4 L2,2 V14 L7,15 V4 Z M4.8,8.7 H5.1 M9,8 H15 M12,5 L15,8 L12,11",
        ["snap"] = "M3,2 L3,9 A5,5 0 0 0 13,9 L13,2 L10,2 L10,9 A2,2 0 0 1 6,9 L6,2 Z M3,5 L6,5 M10,5 L13,5",
        ["flip-horizontal"] = "M8,1 L8,15 M1,4 L5,2 L5,14 L1,12 Z M15,4 L11,2 L11,14 L15,12 Z",
        ["flip-vertical"] = "M1,8 L15,8 M4,1 L2,5 L14,5 L12,1 Z M4,15 L2,11 L14,11 L12,15 Z",
        ["rotate-clockwise"] = "M12,6 A5,5 0 1 0 13,10 M12,2 L12,6 L8,6",
        ["change-shape"] = "M1,2 H6 V7 H1 Z M8,4 H14 M12,2 L14,4 L12,6 M10,8 L14,12 L10,16 L6,12 Z",
        ["diagram"] = "M5,1 L11,1 L11,5 L5,5 Z M8,5 L8,8 M2,8 L14,8 M2,8 L2,11 M14,8 L14,11 M0,11 L5,11 L5,15 L0,15 Z M11,11 L16,11 L16,15 L11,15 Z",
        ["save"] = "M2,2 L12,2 L14,4 L14,14 L2,14 Z M5,2 L5,6 L11,6 L11,2 M5,14 L5,9 L11,9 L11,14",
        ["connect"] = "M2,13 L6,13 L6,4 L14,4 M11,1 L14,4 L11,7",
        ["text"] = "M2,3 L14,3 M8,3 L8,14 M5,14 L11,14",
        ["group"] = "M1,1 L15,1 L15,15 L1,15 Z M4,4 L9,4 L9,9 L4,9 Z M7,7 L12,7 L12,12 L7,12",
        ["align"] = "M2,2 L2,14 M5,4 L14,4 M5,8 L11,8 M5,12 L14,12",
        ["menu"] = "M2,4 L14,4 M2,8 L14,8 M2,12 L14,12",
        ["collapse"] = "M10,3 L5,8 L10,13",
        ["expand"] = "M6,3 L11,8 L6,13",
        ["windows"] = "M5,4 L5,1 L15,1 L15,11 L12,11 M1,5 L11,5 L11,15 L1,15 Z M1,8 L11,8 M5,4 L15,4",
        ["slideshow"] = "M2,2 L14,2 L14,11 L2,11 Z M8,11 L8,14 M5,15 L8,13 L11,15 M6,4 L10,6.5 L6,9 Z",
        ["normal"] = "M3,2 L3,13 L6,10 L8,14 L10,13 L8,9 L12,9 Z",
        ["visual"] = "M2,6 L2,2 L6,2 M10,2 L14,2 L14,6 M14,10 L14,14 L10,14 M6,14 L2,14 L2,10 M5,8 L11,8",
        ["insert"] = "M3,11 L2,14 L5,13 L13,5 L10,2 Z M9,3 L12,6",
        ["undo"] = "M6,3 L2,7 L6,11 M2,7 L10,7 Q14,7 14,11 L14,13",
        ["redo"] = "M10,3 L14,7 L10,11 M14,7 L6,7 Q2,7 2,11 L2,13",
        ["note"] = "M8,2 L8,14 M2,8 L14,8",
        ["page"] = "M7,14 L3,14 L3,2 L9,2 L13,6 L13,8 M9,2 L9,6 L13,6 M11,9 L11,15 M8,12 L14,12",
        ["rename"] = "M3,11 L2,14 L5,13 L13,5 L10,2 Z M9,3 L12,6",
        ["move"] = "M7,3 L2,3 L2,13 L7,13 M6,8 L14,8 M10,4 L14,8 L10,12",
        ["delete"] = "M2,4 L14,4 M6,4 L6,2 L10,2 L10,4 M4,4 L5,14 L11,14 L12,4 M7,6 L7,12 M9,6 L9,12",
        ["export-md"] = "M12,7 L12,5 L9,2 L3,2 L3,14 L13,14 L13,8 M9,2 L9,5 L12,5 M9,7 L9,12 M6,9 L9,12 L12,9",
        ["export-docx"] = "M5,11 L2,11 L2,1 L8,1 M14,7 L14,5 L11,2 L5,2 L5,14 L15,14 L15,8 M11,2 L11,5 L14,5 M11,7 L11,12 M8,9 L11,12 L14,9"
    };

    public static Control CreateIcon(string icon, IBrush? stroke = null)
    {
        var brush = stroke ?? (icon == "copy" ? WorkspaceColors.Text : WorkspaceColors.Muted);
        if (icon == "capture-mosaic")
            return CreateMosaicIcon(brush);
        var capturePaintIcon = icon is "capture-highlight" or "capture-fill";
        var size = capturePaintIcon ? 18 : 16;
        return new Path
        {
            Data = Geometry.Parse(Icons[icon]),
            Stroke = brush,
            StrokeThickness = capturePaintIcon ? 1.1 : icon == "copy" ? 1.6 : 1.25,
            Width = size, Height = size, Stretch = Stretch.Uniform
        };
    }

    private static Control CreateMosaicIcon(IBrush cornerBrush)
    {
        const double cornerSize = 4.5;
        const double cornerThickness = 1.25;
        const double squareSize = 5;
        const double nearCorner = 1;
        const double farCorner = 12.5;
        const double nearSquare = 3.25;
        const double farSquare = 9.75;
        var icon = new Canvas { Width = 18, Height = 18, UseLayoutRounding = false };
        foreach (var (x, y, thickness) in new[]
        {
            (nearCorner, nearCorner, new Thickness(cornerThickness, cornerThickness, 0, 0)),
            (farCorner, nearCorner, new Thickness(0, cornerThickness, cornerThickness, 0)),
            (nearCorner, farCorner, new Thickness(cornerThickness, 0, 0, cornerThickness)),
            (farCorner, farCorner, new Thickness(0, 0, cornerThickness, cornerThickness))
        })
        {
            var corner = new Border
            {
                Width = cornerSize, Height = cornerSize, BorderBrush = cornerBrush, BorderThickness = thickness
            };
            Canvas.SetLeft(corner, x);
            Canvas.SetTop(corner, y);
            icon.Children.Add(corner);
        }

        foreach (var (x, y, color) in new[]
        {
            (nearSquare, nearSquare, "#242424"), (farSquare, nearSquare, "#CCCCCC"),
            (nearSquare, farSquare, "#989898"), (farSquare, farSquare, "#484848")
        })
        {
            var square = new Border
            {
                Width = squareSize, Height = squareSize, Background = new SolidColorBrush(Color.Parse(color))
            };
            Canvas.SetLeft(square, x);
            Canvas.SetTop(square, y);
            icon.Children.Add(square);
        }

        return icon;
    }

    internal static Bitmap CreateMenuIcon(string icon)
    {
        using var path = SKPath.ParseSvgPathData(Icons[icon]);
        using var bitmap = new SKBitmap(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint
        {
            IsAntialias = true, Color = new SKColor(112, 112, 112), Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.25f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round
        })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawPath(path, paint);
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("メニューアイコンを生成できません。");
        using var stream = png.AsStream();
        return new Bitmap(stream);
    }

    public static Button Create(string icon, string name, string tooltip, string? tag = null)
    {
        var button = new Button
        {
            // Action icons must not take focus away from the pane's contents.
            Focusable = false, IsTabStop = false,
            Width = 28, Height = 28, MinWidth = 28, MinHeight = 28,
            Padding = new Thickness(4), Margin = new Thickness(0),
            Background = Brushes.Transparent, Foreground = WorkspaceColors.Muted,
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(3),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Tag = tag ?? name,
            Content = CreateIcon(icon)
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, tooltip);
        var hover = new Style(s => s.OfType<Button>().Class(":pointerover").Template().OfType<ContentPresenter>());
        hover.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, WorkspaceColors.Hover));
        button.Styles.Add(hover);
        var pressed = new Style(s => s.OfType<Button>().Class(":pressed").Template().OfType<ContentPresenter>());
        pressed.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, WorkspaceColors.Pressed));
        button.Styles.Add(pressed);
        return button;
    }
}
