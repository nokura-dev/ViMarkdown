using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private static readonly DataFormat<string> ShapeDragFormat = DataFormat.CreateStringApplicationFormat("ViMarkdown.DiagramShape");
    private readonly string _dragToken = Guid.NewGuid().ToString("N");
    private string? _dragKind;
    private bool IsPaletteDragActive => _dragKind is not null;

    private Control BuildPalette()
    {
        ConfigurePaletteDrop();
        var categories = PaletteCategories();
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4) };
        foreach (var category in categories)
        {
            var list = new StackPanel { Spacing = 1 };
            foreach (var definition in category)
                list.Children.Add(BuildPaletteButton(definition));
            panel.Children.Add(BuildPaletteGroup(category.Key, list));
        }
        var scroll = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        return EditorWindowLayout.Frame(scroll, Brushes.White, new Thickness(0, 0, 1, 0));
    }

    private static IEnumerable<IGrouping<string, DiagramShapeDefinition>> PaletteCategories() =>
        DiagramShapeLibrary.Palette.GroupBy(shape => shape.Category switch
        {
            "基本" => "基本図形",
            "フロー" => "フローチャート",
            "システム" => "システム構成",
            _ => "コンテナ/スイムレーン"
        });

    private Button BuildPaletteButton(DiagramShapeDefinition definition)
    {
        var button = new Button
        {
            Content = definition.Name, Tag = definition.Kind, Padding = new Thickness(4, 2),
            Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            ContentTemplate = new FuncDataTemplate<string>((text, _) => new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    new DiagramShapeThumbnail(definition) { Width = 40, Height = 29 },
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }
                }
            })
        };
        var hover = new Style(selector => selector.OfType<Button>().Class(":pointerover").Template().OfType<ContentPresenter>());
        hover.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, WorkspaceColors.Hover));
        button.Styles.Add(hover);
        ToolTip.SetTip(button, "クリックまたはドラッグして" + definition.Name + "を配置");
        ConfigureShapeDrag(button, definition.Kind);
        return button;
    }

    private static Expander BuildPaletteGroup(string label, Control content)
    {
        var group = new Expander
        {
            Header = label, Content = content, IsExpanded = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.White, Padding = new Thickness(0)
        };
        var headerPadding = Application.Current is { } app &&
            app.TryFindResource("ExpanderHeaderPadding", out var resource) && resource is Thickness padding
            ? padding : new Thickness(16);
        group.Resources["ExpanderContentPadding"] = new Thickness(0);
        group.Resources["ExpanderHeaderPadding"] = new Thickness(
            headerPadding.Left / 2, headerPadding.Top / 2, headerPadding.Right / 2, headerPadding.Bottom / 2);
        group.Resources["ExpanderChevronMargin"] = new Thickness(20, 0, 0, 0);
        group.Resources["ExpanderMinHeight"] = 0d;
        group.Resources["ExpanderHeaderHorizontalContentAlignment"] = HorizontalAlignment.Left;
        group.Resources["ExpanderHeaderVerticalContentAlignment"] = VerticalAlignment.Center;
        var whiteBackground = new Style(selector => selector.OfType<Expander>().Template().OfType<Border>());
        whiteBackground.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White));
        group.Styles.Add(whiteBackground);
        return group;
    }

    private void ConfigureShapeDrag(Button button, string kind)
    {
        Point? start = null;
        var dragged = false;
        button.Click += (_, _) =>
        {
            if (!dragged) _canvas.AddShape(kind);
            dragged = false;
        };
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            start = e.GetPosition(button);
            dragged = false;
        }, RoutingStrategies.Tunnel);
        button.PointerReleased += (_, _) => start = null;
        button.PointerMoved += async (_, e) =>
        {
            if (IsPaletteDragActive || start is not { } origin || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            var delta = e.GetPosition(button) - origin;
            if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < 6) return;
            dragged = true;
            start = null;
            _dragKind = kind;
            try
            {
                using var data = new DataTransfer();
                data.Add(DataTransferItem.Create(ShapeDragFormat, ShapeDragValue(kind)));
                await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
            }
            catch (Exception ex) { _status.Text = "図形を配置できません: " + ex.Message; }
            finally { _dragKind = null; }
        };
    }

    private void ConfigurePaletteDrop()
    {
        DragDrop.SetAllowDrop(_canvas, true);
        DragDrop.AddDragOverHandler(_canvas, (_, e) =>
        {
            e.DragEffects = GetPaletteDragKind(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(_canvas, (_, e) =>
        {
            if (GetPaletteDragKind(e) is not { } kind) return;
            _canvas.AddShape(kind, _canvas.ToWorld(e.GetPosition(_canvas)));
            e.Handled = true;
        });
    }

    private string ShapeDragValue(string kind) => _dragToken + ":" + kind;

    private string? GetPaletteDragKind(DragEventArgs e) =>
        _dragKind is { } kind && e.DataTransfer.TryGetValue(ShapeDragFormat) == ShapeDragValue(kind) ? kind : null;
}
