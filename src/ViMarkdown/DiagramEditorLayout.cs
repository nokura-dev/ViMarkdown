using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private Control BuildContent()
    {
        _canvas.GridSpacing = DiagramStructure.Grid;
        var toolbar = BuildToolbar();
        var status = BuildStatusBar();
        return EditorWindowLayout.Create(toolbar, BuildWorkspace(), status);
    }

    private Control BuildToolbar()
    {
        var save = ToolbarButtons.Create("save", "保存", OperatingSystem.IsMacOS() ? "保存（⌘S / Ctrl+S）" : "保存（Ctrl+S）");
        save.Click += (_, _) => SaveFromCommand();
        var addText = ToolbarButtons.Create("text", "テキスト追加", "テキスト追加");
        addText.Click += (_, _) => _canvas.AddShape("text");
        var autoConnect = new CheckBox
        {
            Content = "自動接続",
            IsChecked = _canvas.AutoConnect,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(autoConnect, "固定接続点から離れた図形内でも、接続線の端点を図形につなぐ");
        autoConnect.IsCheckedChanged += (_, _) => _canvas.AutoConnect = autoConnect.IsChecked == true;
        ToolTip.SetTip(_name, "図面名");
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 3,
            Children =
            {
                BuildDiagramMenuButton(),
                new TextBlock
                {
                    Text = "図面名", Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                },
                _name, save, EditorWindowLayout.ToolbarDivider(),
                HistoryButton("undo", "元に戻す", () => _canvas.CanUndo, _canvas.Undo),
                HistoryButton("redo", "やり直す", () => _canvas.CanRedo, _canvas.Redo),
                EditorWindowLayout.ToolbarDivider(),
                ToolButton("normal", "選択・移動", "選択・移動", connectionMode: false),
                ToolButton("connect", "接続線", OperatingSystem.IsMacOS()
                    ? "接続線（Ctrl+I / ⌘I、Escで選択・移動へ）" : "接続線（Ctrl+I、Escで選択・移動へ）", connectionMode: true),
                autoConnect, addText
            }
        };
        var properties = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right
        };
        BuildCommonProperties(properties);
        return EditorWindowLayout.Toolbar(tools, properties);
    }

    private Button BuildDiagramMenuButton()
    {
        var button = ToolbarButtons.Create("menu", "図面メニュー", "図面メニュー");
        button.VerticalAlignment = VerticalAlignment.Center;
        if (button.Content is Avalonia.Controls.Shapes.Path menuIcon)
        {
            // Keep the three lines centered in their original 16-unit drawing area.
            menuIcon.Stretch = Stretch.None;
        }
        var closeItem = new MenuItem { Header = "閉じる" };
        closeItem.Click += (_, _) => Close();
        var menu = new MenuFlyout
        {
            ItemsSource = BuildFileMenus().Append(closeItem).ToArray(),
            OverlayInputPassThroughElement = button,
            Placement = PlacementMode.BottomEdgeAlignedLeft
        };
        button.Click += (_, _) =>
        {
            if (menu.IsOpen) menu.Hide();
            else menu.ShowAt(button);
        };
        return button;
    }

    private Button HistoryButton(string icon, string label, Func<bool> canExecute, Action execute)
    {
        var button = ToolbarButtons.Create(icon, label, label);
        void Refresh() => button.IsEnabled = canExecute();
        _canvas.HistoryChanged += Refresh;
        Refresh();
        button.Click += (_, _) => execute();
        return button;
    }

    private Button ToolButton(string icon, string label, string tooltip, bool connectionMode)
    {
        var button = ToolbarButtons.Create(icon, label, tooltip);
        void Refresh() => button.Background = _canvas.ConnectionMode == connectionMode ? WorkspaceColors.Selected : Brushes.Transparent;
        _canvas.ToolChanged += Refresh;
        Refresh();
        button.Click += (_, _) => _canvas.SetConnectionMode(connectionMode);
        return button;
    }

    private Control BuildStatusBar() => EditorWindowLayout.StatusBar(
        _status, () => _canvas.Zoom, value => _canvas.SetZoom(value), _canvas.FitAll,
        handler => _canvas.ViewChanged += handler, _coordinates);

    private Control BuildWorkspace()
    {
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*") };
        body.Children.Add(BuildPalette());
        _canvas.PointerMoved += (_, e) =>
        {
            var point = _canvas.ToWorld(e.GetPosition(_canvas));
            _coordinates.Text = $"X: {point.X:0}  Y: {point.Y:0}";
        };
        var surface = new Grid { ClipToBounds = true, Children = { _canvas, BuildPropertyPanel() } };
        Grid.SetColumn(surface, 1);
        body.Children.Add(surface);
        return body;
    }

    private Control BuildPropertyPanel()
    {
        var properties = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(12),
            Children =
            {
                new TextBlock { Text = "テキスト", Foreground = WorkspaceColors.Muted },
                _shapeText, _textWrap
            }
        };
        BuildShapeProperties(properties);
        return EditorWindowLayout.PropertyPanel(this, properties);
    }
}
