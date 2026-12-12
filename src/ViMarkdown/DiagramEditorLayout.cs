using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private Control BuildContent()
    {
        _canvas.GridSpacing = DiagramStructure.Grid;
        var toolbar = Frame(BuildToolbar(), WorkspaceColors.Chrome, new Thickness(0, 0, 0, 1));
        DockPanel.SetDock(toolbar, Dock.Top);
        var footer = Frame(BuildStatusBar(), WorkspaceColors.Chrome, new Thickness(0, 1, 0, 0));
        DockPanel.SetDock(footer, Dock.Bottom);
        return new DockPanel { Children = { toolbar, footer, BuildWorkspace() } };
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
                _name, save, ToolbarDivider(),
                HistoryButton("undo", "元に戻す", () => _canvas.CanUndo, _canvas.Undo),
                HistoryButton("redo", "やり直す", () => _canvas.CanRedo, _canvas.Redo),
                ToolbarDivider(),
                ToolButton("normal", "選択・移動", "選択・移動", connectionMode: false),
                ToolButton("connect", "接続線", OperatingSystem.IsMacOS()
                    ? "接続線（Ctrl+I / ⌘I、Escで選択・移動へ）" : "接続線（Ctrl+I、Escで選択・移動へ）", connectionMode: true),
                autoConnect, addText
            }
        };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 5) };
        toolbar.Children.Add(new ScrollViewer
        {
            Content = tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        var properties = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right
        };
        BuildCommonProperties(properties);
        Grid.SetColumn(properties, 1);
        toolbar.Children.Add(properties);
        return toolbar;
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

    private Control BuildStatusBar()
    {
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 6) };
        _status.VerticalAlignment = VerticalAlignment.Center;
        _coordinates.VerticalAlignment = VerticalAlignment.Center;
        var fit = ToolbarButtons.Create("visual", "全体表示", "全体表示");
        fit.Click += (_, _) => _canvas.FitAll();
        fit.Height = fit.MinHeight = 18;
        fit.Width = fit.MinWidth = 22;
        fit.Padding = new Thickness(1);
        fit.VerticalAlignment = VerticalAlignment.Center;
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _coordinates, BuildZoomSelector(), fit }
        };
        Grid.SetColumn(tools, 1);
        status.Children.Add(_status);
        status.Children.Add(tools);
        return status;
    }

    private ComboBox BuildZoomSelector()
    {
        var zoomValues = new[] { "25%", "50%", "75%", "100%", "125%", "150%", "200%", "400%" };
        var zoom = new ComboBox
        {
            ItemsSource = zoomValues, Width = 62, MinWidth = 62, MinHeight = 0, Height = 18,
            Padding = new Thickness(2, 0), Background = WorkspaceColors.Chrome,
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var upwardChevron = new Style(selector => selector.OfType<ComboBox>().Template().Name("DropDownGlyph"));
        upwardChevron.Setters.Add(new Setter(Visual.RenderTransformProperty, new ScaleTransform(1, -1)));
        upwardChevron.Setters.Add(new Setter(Visual.RenderTransformOriginProperty, RelativePoint.Center));
        zoom.Styles.Add(upwardChevron);
        ToolTip.SetTip(zoom, "表示倍率");
        AutomationProperties.SetName(zoom, "表示倍率");
        var updatingZoom = false;
        zoom.SelectionChanged += (_, _) =>
        {
            if (!updatingZoom && zoom.SelectedItem is string value)
                _canvas.SetZoom(double.Parse(value.TrimEnd('%'), CultureInfo.InvariantCulture) / 100);
        };
        void RefreshZoom()
        {
            updatingZoom = true;
            try
            {
                var label = Math.Round(_canvas.Zoom * 100) + "%";
                zoom.SelectedIndex = Array.IndexOf(zoomValues, label);
                zoom.PlaceholderText = label;
            }
            finally { updatingZoom = false; }
        }
        _canvas.ViewChanged += RefreshZoom;
        RefreshZoom();
        return zoom;
    }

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
        var scroll = new ScrollViewer
        {
            Content = properties, MaxHeight = 560, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        SizeChanged += (_, _) => scroll.MaxHeight = Math.Max(100, Bounds.Height - 120);
        return new Border
        {
            Child = scroll, Width = 250, Margin = new Thickness(12), Background = WorkspaceColors.Pages,
            BorderBrush = WorkspaceColors.Divider, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        };
    }

    private static Border ToolbarDivider() => new()
    {
        Width = 1, Height = 20, Margin = new Thickness(5, 0),
        Background = WorkspaceColors.Divider, VerticalAlignment = VerticalAlignment.Center
    };

    private static Border Frame(Control child, IBrush background, Thickness border) => new()
    {
        Child = child, Background = background, BorderBrush = WorkspaceColors.Divider, BorderThickness = border
    };
}
