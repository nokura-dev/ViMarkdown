using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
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

    public static Path CreateIcon(string icon, IBrush? stroke = null) => new()
    {
        Data = Geometry.Parse(Icons[icon]), Stroke = stroke ?? (icon == "copy" ? WorkspaceColors.Text : WorkspaceColors.Muted),
        StrokeThickness = icon == "copy" ? 1.6 : 1.25, Width = 16, Height = 16, Stretch = Stretch.Uniform
    };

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
