using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using System.Globalization;
using Avalonia.Media;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private readonly TextBox _shapeWidth=new() { Width=56,MaxLength=4 };
    private readonly TextBox _shapeHeight=new() { Width=56,MaxLength=4 };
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
