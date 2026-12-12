using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using System.Globalization;
using Avalonia.Media;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private readonly TextBox _shapeWidth=new() { Width=56,MaxLength=4 };
    private readonly TextBox _shapeHeight=new() { Width=56,MaxLength=4 };
    private readonly ComboBox _shapeColor = new() { Width = 88 };
    private readonly ComboBox _textColor = new() { Width = 88 };
    private static readonly int[] TextSizeValues = [10, DiagramDocument.DefaultFontSize, 14, 18];
    private readonly ComboBox _shapeFont=new() { ItemsSource=new[]{"小","標準","大","極大"},Width=80 };
    private readonly ComboBox _textHorizontal=new() { ItemsSource=new[]{"左","中央","右"},HorizontalAlignment=HorizontalAlignment.Stretch };
    private readonly ComboBox _textVertical=new() { ItemsSource=new[]{"上","中央","下"},HorizontalAlignment=HorizontalAlignment.Stretch };
    private readonly CheckBox _textWrap=new() { Content="文字を折り返す" };
    private bool _updatingProperties;

    private void BuildCommonProperties(StackPanel panel)
    {
        void Dimension(string label,TextBox input,Func<DiagramRectangle,double> current,Action<DiagramRectangle,double> change)
        {
            ToolTip.SetTip(input,label+"（16〜8192、コンテナ/スイムレーンは20単位、Enterで確定）");
            Avalonia.Automation.AutomationProperties.SetName(input,label);
            var field=new StackPanel { Orientation=Orientation.Horizontal,Spacing=3,VerticalAlignment=VerticalAlignment.Center };
            field.Children.Add(new TextBlock { Text=label,Foreground=WorkspaceColors.Muted,VerticalAlignment=VerticalAlignment.Center });
            field.Children.Add(input);panel.Children.Add(field);
            void Commit()
            {
                if(_updatingProperties)return;
                if(_canvas.SelectionCount==1 && _canvas.Selected is {} selected &&
                    input.Text!=current(selected).ToString("0",CultureInfo.CurrentCulture) &&
                    int.TryParse(input.Text,NumberStyles.None,CultureInfo.CurrentCulture,out var value) &&
                    value>=16 && value<=8192)
                    _canvas.EditSelected(shape=>change(shape,value));
                RefreshShapeProperties();
            }
            input.LostFocus += (_,_)=>Commit();
            input.KeyDown += (_,e)=>
            {
                if(e.Key==Key.Enter) { Commit();e.Handled=true; }
                else if(e.Key==Key.Escape) { RefreshShapeProperties();e.Handled=true; }
            };
        }
        Dimension("幅",_shapeWidth,s=>s.Width,(s,v)=>s.Width=v);
        Dimension("高さ",_shapeHeight,s=>s.Height,(s,v)=>s.Height=v);
        AddColorSelector(panel, "図形色", _shapeColor, (shape, color) =>
        {
            if (HasShapeOutline(shape)) shape.StrokeColor = color;
        }, (connector, color) => connector.Color = color);
        AddColorSelector(panel, "文字色", _textColor, (shape, color) =>
        {
            if (HasShapeText(shape)) shape.TextColor = color;
        }, (connector, color) => connector.LabelColor = color);
        ToolTip.SetTip(_shapeFont,"文字サイズ");
        Avalonia.Automation.AutomationProperties.SetName(_shapeFont,"文字サイズ");
        var fontField=new StackPanel { Orientation=Orientation.Horizontal,Spacing=3,VerticalAlignment=VerticalAlignment.Center };
        fontField.Children.Add(new TextBlock { Text="文字サイズ",Foreground=WorkspaceColors.Muted,VerticalAlignment=VerticalAlignment.Center });
        fontField.Children.Add(_shapeFont);panel.Children.Add(fontField);
        _shapeFont.SelectionChanged += (_,_)=>
        {
            if(_updatingProperties || _shapeFont.SelectedIndex<0)return;
            var value=TextSizeValues[_shapeFont.SelectedIndex];
            _canvas.EditSelectedTextStyle(s=>s.FontSize=value,c=>c.FontSize=value);
        };
        panel.Children.Add(_textHorizontal);panel.Children.Add(_textVertical);
        _textHorizontal.SelectionChanged += (_,_) =>
        {
            if(_updatingProperties || _textHorizontal.SelectedIndex<0)return;
            var alignment=new[]{"left","center","right"}[_textHorizontal.SelectedIndex];
            _canvas.EditSelectedTextStyle(s=>s.HorizontalAlignment=alignment);
        };
        _textVertical.SelectionChanged += (_,_) =>
        {
            if(_updatingProperties || _textVertical.SelectedIndex<0)return;
            var alignment=new[]{"top","center","bottom"}[_textVertical.SelectedIndex];
            _canvas.EditSelectedTextStyle(s=>s.VerticalAlignment=alignment);
        };
        _textWrap.IsCheckedChanged += (_,_)=>
        {
            if(_updatingProperties || _textWrap.IsChecked is not bool wrap)return;
            _canvas.EditSelectedTextStyle(s=>s.Wrap=wrap);
        };
    }

    private static bool HasShapeText(DiagramRectangle shape) => shape.Kind is not ("image" or "group");
    private static bool HasShapeOutline(DiagramRectangle shape) => HasShapeText(shape) && shape.Kind != "text";

    private void AddColorSelector(StackPanel panel, string label, ComboBox selector,
        Action<DiagramRectangle, string> applyToShape, Action<DiagramConnector, string> applyToConnector)
    {
        selector.ItemsSource = DiagramColors.Palette;
        selector.ItemTemplate = new FuncDataTemplate<DiagramColor>((color, _) => color is null ? null : new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children =
            {
                new Border
                {
                    Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.Parse(color.Hex)),
                    BorderBrush = WorkspaceColors.Muted, BorderThickness = new Thickness(1)
                },
                new TextBlock { Text = color.Name, VerticalAlignment = VerticalAlignment.Center }
            }
        });
        Avalonia.Automation.AutomationProperties.SetName(selector, label);
        ToolTip.SetTip(selector, label);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = label, Foreground = WorkspaceColors.Muted, VerticalAlignment = VerticalAlignment.Center },
                selector
            }
        });
        selector.SelectionChanged += (_, _) =>
        {
            if (!_updatingProperties && selector.SelectedItem is DiagramColor color)
                _canvas.EditSelectedTextStyle(
                    shape => applyToShape(shape, color.Hex), connector => applyToConnector(connector, color.Hex));
        };
    }

    private static void RefreshColorSelector(ComboBox selector, IEnumerable<string?> colors)
    {
        var values = colors.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        selector.IsEnabled = values.Length > 0;
        selector.SelectedItem = values.Length == 1
            ? DiagramColors.Palette.FirstOrDefault(color => string.Equals(color.Hex, values[0], StringComparison.OrdinalIgnoreCase))
            : null;
        selector.PlaceholderText = values.Length > 1 ? "混在" : values is [not null] ? "その他" : "既定";
    }

    private void BuildShapeProperties(StackPanel panel)
    {
        BuildStructureProperties(panel);
        BuildConnectorProperties(panel);
        RefreshShapeProperties();
    }
    private void RefreshShapeProperties()
    {
        _updatingProperties=true;
        var wasLoading=_loading;_loading=true;
        try
        {
            var count=_canvas.SelectionCount;
            var connector=_canvas.SelectedConnector;
            var shape=count==1 ? _canvas.Selected : null;
            foreach(var control in new Control[]{_shapeWidth,_shapeHeight,_shapeFont,_textHorizontal,_textVertical,_textWrap,_shapeText}) control.IsEnabled=shape is not null;
            var textShapes=_canvas.SelectedShapes.Where(s=>s.Kind!="image").ToArray();
            var textConnectors=_document.Connectors.Where(c=>_canvas.IsSelected(c.Id)).ToArray();
            RefreshColorSelector(_shapeColor,
                textShapes.Where(HasShapeOutline).Select(s => s.StrokeColor).Concat(textConnectors.Select(c => c.Color)));
            RefreshColorSelector(_textColor,
                textShapes.Where(HasShapeText).Select(s => s.TextColor).Concat(textConnectors.Select(c => c.LabelColor)));
            _shapeText.IsEnabled=shape is {Kind:not "image"} || connector is not null;
            _shapeFont.IsEnabled=textShapes.Length>0 || textConnectors.Length>0;
            _textHorizontal.IsEnabled=_textVertical.IsEnabled=_textWrap.IsEnabled=textShapes.Length>0;
            _shapeText.Text=connector?.Text ?? shape?.Text ?? "";
            _shapeWidth.Text=shape?.Width.ToString("0",CultureInfo.CurrentCulture) ?? "";
            _shapeHeight.Text=shape?.Height.ToString("0",CultureInfo.CurrentCulture) ?? "";
            var fontSizes=textShapes.Select(s=>s.FontSize).Concat(textConnectors.Select(c=>c.FontSize)).Distinct().ToArray();
            double? fontSize=fontSizes.Length==1 ? fontSizes[0] : null;
            _shapeFont.SelectedIndex=fontSize is {} size ? Array.FindIndex(TextSizeValues,v=>v==size) : -1;
            _shapeFont.PlaceholderText=fontSizes.Length>1 ? "混在" : fontSize is not null ? "その他" : "標準";
            RefreshConnectorProperties(connector);
            RefreshStructureProperties(shape);
            var horizontal=textShapes.Select(s=>s.HorizontalAlignment).Distinct().ToArray();
            var vertical=textShapes.Select(s=>s.VerticalAlignment).Distinct().ToArray();
            var wraps=textShapes.Select(s=>s.Wrap).Distinct().ToArray();
            _textHorizontal.SelectedIndex=horizontal.Length==1 ? Array.IndexOf(new[]{"left","center","right"},horizontal[0]) : -1;
            _textVertical.SelectedIndex=vertical.Length==1 ? Array.IndexOf(new[]{"top","center","bottom"},vertical[0]) : -1;
            _textHorizontal.PlaceholderText=horizontal.Length>1 ? "混在" : "左右揃え";
            _textVertical.PlaceholderText=vertical.Length>1 ? "混在" : "上下揃え";
            _textWrap.IsChecked=wraps.Length>1 ? null : wraps.Length==1 && wraps[0];
        }
        finally {_loading=wasLoading;_updatingProperties=false;}
    }
}
