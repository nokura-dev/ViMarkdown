using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private readonly StackPanel _connectorProperties=new(){Spacing=6,IsVisible=false};
    private readonly ComboBox _connectorKind=new(){ItemsSource=new[]{"直線","直角線"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _startArrow=new(){ItemsSource=new[]{"なし","矢印","三角","ひし形","丸"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _endArrow=new(){ItemsSource=new[]{"なし","矢印","三角","ひし形","丸"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private static readonly double[] LineWidthValues = [1.0,DiagramDocument.DefaultStrokeWidth,3.0];
    private readonly ComboBox _lineWidth=new(){ItemsSource=new[]{"細線","標準","太線"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _lineStyle=new(){ItemsSource=new[]{"実線","破線","点線"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _startPort=new(){ItemsSource=new[]{"自動","上","右","下","左","自由端点"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _endPort=new(){ItemsSource=new[]{"自動","上","右","下","左","自由端点"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBlock _waypointStatus=new(){Foreground=WorkspaceColors.Muted};
    private void BuildConnectorProperties(StackPanel parent)
    {
        parent.Children.Add(_connectorProperties);
        void Add(string label,Control control)
        {
            _connectorProperties.Children.Add(new TextBlock{Text=label,Foreground=WorkspaceColors.Muted});_connectorProperties.Children.Add(control);
        }
        Add("接続線の種類",_connectorKind);Add("始点の矢印",_startArrow);Add("終点の矢印",_endArrow);
        Add("線の太さ",_lineWidth);Add("線種",_lineStyle);
        Add("始点の接続位置",_startPort);Add("終点の接続位置",_endPort);
        void Choose(ComboBox box,Action<DiagramConnector,int> edit)
        {
            box.SelectionChanged += (_,_)=>{if(!_updatingProperties && box.SelectedIndex>=0)_canvas.EditConnector(c=>edit(c,box.SelectedIndex));};
        }
        Choose(_connectorKind,(c,i)=>c.Kind=i==0 ? "straight" : "orthogonal");
        var arrows=new[]{"none","arrow","triangle","diamond","circle"};
        Choose(_startArrow,(c,i)=>c.StartArrow=arrows[i]);Choose(_endArrow,(c,i)=>c.EndArrow=arrows[i]);
        Choose(_lineStyle,(c,i)=>c.LineStyle=new[]{"solid","dash","dot"}[i]);
        _lineWidth.SelectionChanged += (_,_)=>{if(!_updatingProperties && _lineWidth.SelectedIndex>=0){var width=LineWidthValues[_lineWidth.SelectedIndex];_canvas.EditConnector(c=>c.Width=width);}};
        void Port(DiagramConnector c,int i,bool start)
        {
            if(i==5)
            {
                var(a,b)=DiagramConnectorGeometry.Endpoints(_document,c);var p=start ? a : b;
                if(start)c.Start=new(){X=p.X,Y=p.Y};else c.End=new(){X=p.X,Y=p.Y};
            }
            else (start ? c.Start : c.End).Port=new[]{"auto","top","right","bottom","left"}[i];
        }
        Choose(_startPort,(c,i)=>Port(c,i,true));Choose(_endPort,(c,i)=>Port(c,i,false));
        var add=new Button{Content="中継点を追加"};add.Click += (_,_)=>_canvas.AddWaypoint();
        var remove=new Button{Content="中継点を削除"};remove.Click += (_,_)=>_canvas.RemoveWaypoint();
        var reset=new Button{Content="経路を自動に戻す"};reset.Click += (_,_)=>_canvas.EditConnector(c=>c.Waypoints.Clear());
        _connectorProperties.Children.Add(_waypointStatus);_connectorProperties.Children.Add(add);_connectorProperties.Children.Add(remove);_connectorProperties.Children.Add(reset);
        _connectorProperties.Children.Add(new TextBlock{Text="丸：端点・中継点、四角：線分の移動\n端点をドラッグして接続先を変更\nAlt＋端点ドラッグで自由端点",TextWrapping=TextWrapping.Wrap,Foreground=WorkspaceColors.Muted});
    }
    private void RefreshConnectorProperties(DiagramConnector? c)
    {
        _connectorProperties.IsVisible=c is not null;
        if(c is null)return;
        _connectorKind.SelectedIndex=c.Kind=="straight" ? 0 : 1;
        var arrows=new[]{"none","arrow","triangle","diamond","circle"};
        _startArrow.SelectedIndex=Array.IndexOf(arrows,c.StartArrow);_endArrow.SelectedIndex=Array.IndexOf(arrows,c.EndArrow);
        _lineWidth.SelectedIndex=Array.FindIndex(LineWidthValues,v=>Math.Abs(v-c.Width)<1e-8);_lineWidth.PlaceholderText="その他";_lineStyle.SelectedIndex=Array.IndexOf(new[]{"solid","dash","dot"},c.LineStyle);
        var ports=new[]{"auto","top","right","bottom","left"};
        _startPort.SelectedIndex=c.Start.ShapeId is null ? 5 : Array.IndexOf(ports,c.Start.Port);
        _endPort.SelectedIndex=c.End.ShapeId is null ? 5 : Array.IndexOf(ports,c.End.Port);
        _waypointStatus.Text=$"中継点：{c.Waypoints.Count} / 128";
    }
}
