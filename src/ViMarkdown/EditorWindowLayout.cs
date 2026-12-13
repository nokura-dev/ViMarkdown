using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;

namespace ViMarkdown;

internal static class EditorWindowLayout
{
    internal const double PropertyPanelWidth = 250;
    internal const double PropertyPanelMargin = 12;

    internal static Control Create(Control toolbar, Control workspace, Control? status = null)
    {
        var header = Frame(toolbar, WorkspaceColors.Chrome, new Thickness(0, 0, 0, 1));
        DockPanel.SetDock(header, Dock.Top);
        var layout = new DockPanel { Children = { header } };
        if (status is not null)
        {
            var footer = Frame(status, WorkspaceColors.Chrome, new Thickness(0, 1, 0, 0));
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
        }
        layout.Children.Add(workspace);
        return layout;
    }

    internal static Border ToolbarDivider() => new()
    {
        Width = 1, Height = 20, Margin = new Thickness(5, 0),
        Background = WorkspaceColors.Divider, VerticalAlignment = VerticalAlignment.Center
    };

    internal static Control Toolbar(Control tools, Control? properties = null)
    {
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 5) };
        toolbar.Children.Add(new ScrollViewer
        {
            Content = tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        if (properties is not null)
        {
            Grid.SetColumn(properties, 1);
            toolbar.Children.Add(properties);
        }
        return toolbar;
    }

    internal static Control StatusBar(Control left, Func<double> currentZoom, Action<double> setZoom,
        Action fitAll, Action<Action> subscribeToZoom, Control? rightDetails = null)
    {
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 6) };
        left.VerticalAlignment = VerticalAlignment.Center;
        var fit = ToolbarButtons.Create("visual", "全体表示", "全体表示");
        fit.Click += (_, _) => fitAll();
        fit.Height = fit.MinHeight = 18;
        fit.Width = fit.MinWidth = 22;
        fit.Padding = new Thickness(1);
        fit.VerticalAlignment = VerticalAlignment.Center;
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right
        };
        if (rightDetails is not null)
        {
            rightDetails.VerticalAlignment = VerticalAlignment.Center;
            tools.Children.Add(rightDetails);
        }
        tools.Children.Add(ZoomSelector(currentZoom, setZoom, subscribeToZoom));
        tools.Children.Add(fit);
        Grid.SetColumn(tools, 1);
        status.Children.Add(left);
        status.Children.Add(tools);
        return status;
    }

    private static ComboBox ZoomSelector(Func<double> currentZoom, Action<double> setZoom,
        Action<Action> subscribeToZoom)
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
                setZoom(double.Parse(value.TrimEnd('%'), CultureInfo.InvariantCulture) / 100);
        };
        void RefreshZoom()
        {
            updatingZoom = true;
            try
            {
                var label = Math.Round(currentZoom() * 100) + "%";
                zoom.SelectedIndex = Array.IndexOf(zoomValues, label);
                zoom.PlaceholderText = label;
            }
            finally { updatingZoom = false; }
        }
        subscribeToZoom(RefreshZoom);
        RefreshZoom();
        return zoom;
    }

    internal static bool HandleZoomShortcut(KeyEventArgs e, Action actualSize, Action fitAll)
    {
        if (e.KeyModifiers != KeyModifiers.Control &&
            (!OperatingSystem.IsMacOS() || e.KeyModifiers != KeyModifiers.Meta)) return false;

        switch (e.Key)
        {
            case Key.D0:
            case Key.NumPad0:
                actualSize();
                break;
            case Key.D1:
            case Key.NumPad1:
                fitAll();
                break;
            default:
                return false;
        }
        e.Handled = true;
        return true;
    }

    internal static bool TryWheelZoom(PointerWheelEventArgs e, double current, out double zoom)
    {
        zoom = current;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            zoom += Math.Sign(e.Delta.Y) * 0.25;
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            zoom *= Math.Pow(1.15, e.Delta.Y);
        else return false;
        return true;
    }

    internal static Control PropertyPanel(Window owner, Control content)
    {
        var scroll = new ScrollViewer
        {
            Content = content, MaxHeight = 560, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        owner.SizeChanged += (_, _) => scroll.MaxHeight = Math.Max(100, owner.Bounds.Height - 120);
        return new Border
        {
            Child = scroll, Width = PropertyPanelWidth, Margin = new Thickness(PropertyPanelMargin),
            Background = WorkspaceColors.Pages, BorderBrush = WorkspaceColors.Divider,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        };
    }

    internal static Border Frame(Control child, IBrush background, Thickness border) => new()
    {
        Child = child, Background = background, BorderBrush = WorkspaceColors.Divider, BorderThickness = border
    };
}
