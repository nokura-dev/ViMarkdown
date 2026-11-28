using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace ViMarkdown;

internal sealed partial class DiagramCanvas
{
    public DiagramConnector? SelectedConnector => _selected.Count==1 ? Document.Connectors.FirstOrDefault(c=>_selected.Contains(c.Id)) : null;
    public int SelectionCount => _selected.Count;
    public bool IsSelected(string id)=>_selected.Contains(id);
    private List<DiagramConnector> _connectorsBefore=[];
    public bool ConnectionMode { get; private set; }
    public event Action? ToolChanged;
    private DiagramConnector? _previewConnector;
    private DiagramConnector? _connectorBefore;
    private int _connectorHandle=-1;
    private bool _segmentHandle;
    private List<Point> _connectorRoute=[];
    private Point _hoverPoint;
    private bool MoveConnectors(double dx,double dy)
    {
        var changed=false;
        foreach(var before in _connectorsBefore)
        {
            var c=Document.Connectors.FirstOrDefault(c=>c.Id==before.Id);if(c is null)continue;
            var old=JsonSerializer.Serialize(c);
            var copy=CloneConnector(before);
            if(copy.Start.ShapeId is null){copy.Start.X=Math.Clamp(copy.Start.X+dx,-110000,110000);copy.Start.Y=Math.Clamp(copy.Start.Y+dy,-110000,110000);}
            if(copy.End.ShapeId is null){copy.End.X=Math.Clamp(copy.End.X+dx,-110000,110000);copy.End.Y=Math.Clamp(copy.End.Y+dy,-110000,110000);}
            foreach(var p in copy.Waypoints){p.X=Math.Clamp(p.X+dx,-110000,110000);p.Y=Math.Clamp(p.Y+dy,-110000,110000);}
            c.Start=copy.Start;c.End=copy.End;c.Waypoints=copy.Waypoints;
            changed |= old!=JsonSerializer.Serialize(c);
        }
        return changed;
    }
    private void NudgeSelection(double dx,double dy)
    {
        if(RejectCrossLaneMove())return;
        var structure=OperationShapes.FirstOrDefault(s=>DiagramStructure.IsContainer(s) && Math.Abs(s.Rotation%90)<1e-8);
        if(structure is not null)
        {
            var anchor=DiagramRenderer.VisualBounds(structure).TopLeft;
            dx=DiagramStructure.SnapGrid(anchor.X+dx*DiagramStructure.Grid)-anchor.X;
            dy=DiagramStructure.SnapGrid(anchor.Y+dy*DiagramStructure.Grid)-anchor.Y;
        }
        _connectorsBefore=MovementConnectors();
        MoveConnectors(dx,dy);
        foreach(var s in OperationShapes){s.X=Math.Clamp(s.X+dx,-100000,100000);s.Y=Math.Clamp(s.Y+dy,-100000,100000);}
        Commit();NotifySelection();
    }
    public void SetConnectionMode(bool value)
    {
        ConnectionMode=value;_previewConnector=null;
        if(!value && _gesture=="connector-create")_gesture=null;
        ToolChanged?.Invoke();InvalidateVisual();
    }
    private static DiagramConnector CloneConnector(DiagramConnector c)=>JsonSerializer.Deserialize<DiagramConnector>(JsonSerializer.Serialize(c))!;
    public void EditConnector(Action<DiagramConnector> edit)
    {
        if(SelectedConnector is not {} c)return;
        edit(c);Commit();NotifySelection();
    }
    public void AddWaypoint()
    {
        if(SelectedConnector is not {} c || c.Waypoints.Count>=128)return;
        var points=DiagramConnectorGeometry.Route(Document,c);
        var i=Enumerable.Range(1,points.Count-1).MaxBy(n=>(points[n]-points[n-1]).Magnitude());
        var mid=points[i-1]+(points[i]-points[i-1])*.5;
        var manual=points.Skip(1).Take(i-1).Append(mid).Concat(points.Skip(i).Take(points.Count-i-1)).Select(DiagramConnectorGeometry.Data).ToList();
        if(manual.Count>128)return;
        c.Waypoints=manual;
        Commit();NotifySelection();
    }
    public void RemoveWaypoint()
    {
        if(SelectedConnector is not {} c || c.Waypoints.Count==0)return;
        var index=Math.Clamp(_lastWaypoint,0,c.Waypoints.Count-1);c.Waypoints.RemoveAt(index);
        Commit();NotifySelection();
    }
    private int _lastWaypoint;
    private DiagramRectangle? HitShape(Point p) => Document.Shapes.Where(s=>s.Kind!="group" && DiagramStructure.Visible(Document,s)).OrderBy(s=>DiagramStructure.Ancestors(Document,s).Count()).LastOrDefault(s=>DiagramStructure.DisplayBounds(s).Contains(DiagramRenderer.ShapeTransform(s).Invert().Transform(p)));
    private DiagramConnector? HitConnector(Point p) => Document.Connectors.LastOrDefault(c=>DiagramStructure.Visible(Document,c) && Hit(c,p));
    private bool Hit(DiagramConnector c,Point p)

    {
        var route=DiagramConnectorGeometry.Route(Document,c);
        if(c.Text.Length>0)
        {
            using var label=DiagramConnectorGeometry.Label(c);var center=DiagramConnectorGeometry.LabelPoint(route);
            if(new Rect(center.X-label.Width/2,center.Y-label.Height/2,label.Width,label.Height).Contains(p))return true;
        }
        return Enumerable.Range(1,route.Count-1).Any(i=>DiagramConnectorGeometry.Distance(p,route[i-1],route[i])<=Math.Max(6/Zoom,c.Width/2+2/Zoom));
    }
    private DiagramEndpoint EndpointAt(Point p,bool free)
    {
        p=new(Math.Clamp(p.X,-110000,110000),Math.Clamp(p.Y,-110000,110000));
        if(!free)
        {
            foreach(var shape in Document.Shapes.Where(s=>s.Kind!="group" && DiagramStructure.Visible(Document,s)).OrderByDescending(s=>DiagramStructure.Ancestors(Document,s).Count()).Reverse())
            {
                var ports=new[]{"top","right","bottom","left"};
                foreach(var port in ports)
                {
                    var endpoint=new DiagramEndpoint {ShapeId=shape.Id,Port=port,X=p.X,Y=p.Y};
                    var anchor=DiagramConnectorGeometry.Endpoint(Document,endpoint,p);
                    if((anchor-p).Magnitude()<=9/Zoom)return endpoint;
                }
                if(HitShape(p)==shape)return new(){ShapeId=shape.Id,Port="auto",X=p.X,Y=p.Y};
            }
        }
        var snapped=GridSnap && !free ? new Point(Math.Round(p.X/GridSpacing)*GridSpacing,Math.Round(p.Y/GridSpacing)*GridSpacing) : p;
        return new(){X=snapped.X,Y=snapped.Y};
    }
    private bool BeginConnectorPointer(PointerPressedEventArgs e,Point p)
    {
        if(ConnectionMode)
        {
            if(Document.Connectors.Count>=1000)return true;
            _previewConnector = new()
            {
                Start = EndpointAt(p, e.KeyModifiers.HasFlag(KeyModifiers.Alt)),
                End = EndpointAt(p, true),
                FontSize = DiagramDocument.DefaultFontSize
            };
            _gesture="connector-create";_start=p;e.Pointer.Capture(this);e.Handled=true;return true;
        }
        if(SelectedConnector is {} selected)
        {
            var route=DiagramConnectorGeometry.Route(Document,selected);
            var handles=new[]{route[0],route[^1]}.Concat(selected.Waypoints.Select(DiagramConnectorGeometry.Point)).ToArray();
            var handle=Array.FindIndex(handles,a=>(a-p).Magnitude()<=7/Zoom);
            if(handle>=0)
            {
                _connectorHandle=handle;_segmentHandle=false;_connectorBefore=CloneConnector(selected);
                if(handle>=2)_lastWaypoint=handle-2;
                _gesture="connector-edit";_start=p;e.Pointer.Capture(this);e.Handled=true;return true;
            }
            if(selected.Kind=="orthogonal")
            {
                var segment=Enumerable.Range(1,route.Count-1).FirstOrDefault(i=>((route[i-1]+(route[i]-route[i-1])*.5)-p).Magnitude()<=6/Zoom);
                if(segment>0 && route.Count<=128)
                {
                    _connectorHandle=segment;_segmentHandle=true;_connectorBefore=CloneConnector(selected);_connectorRoute=route;
                    _gesture="connector-edit";_start=p;e.Pointer.Capture(this);e.Handled=true;return true;
                }
            }
        }
        // Shapes own their filled area; connector handles still take precedence above.
        if((HitShape(p) is null || DiagramStructure.IsContainer(HitShape(p)!)) && HitConnector(p) is {} hit)
        {
            var add=(e.KeyModifiers & (KeyModifiers.Control|KeyModifiers.Meta|KeyModifiers.Shift))!=0;
            if(add){if(!_selected.Add(hit.Id))_selected.Remove(hit.Id);}else{_selected.Clear();_selected.Add(hit.Id);}
            NotifySelection();if(e.ClickCount==2)EditTextRequested?.Invoke();
            if(e.ClickCount!=2)
            {
                _gesture="move";_start=p;_before=OperationShapes.Select(Clone).ToList();
                _connectorsBefore=MovementConnectors();
                e.Pointer.Capture(this);
            }
            e.Handled=true;return true;
        }
        return false;
    }
    private bool MoveConnectorPointer(Point p,PointerEventArgs e)
    {
        _hoverPoint=p;
        if(ConnectionMode)InvalidateVisual();
        if(_gesture=="connector-create" && _previewConnector is {} preview)
        {
            preview.End=EndpointAt(p,e.KeyModifiers.HasFlag(KeyModifiers.Alt));InvalidateVisual();return true;
        }
        if(_gesture!="connector-edit" || SelectedConnector is not {} c || _connectorBefore is null)return false;
        if(!_segmentHandle && _connectorHandle<2)
        {
            var endpoint=EndpointAt(p,e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            if(_connectorHandle==0)c.Start=endpoint;else c.End=endpoint;
        }
        else if(!_segmentHandle)
        {
            var point=SnapPoint(p,e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            c.Waypoints[_connectorHandle-2]=DiagramConnectorGeometry.Data(ClampPoint(point));
        }
        else
        {
            var a=_connectorRoute[_connectorHandle-1];var b=_connectorRoute[_connectorHandle];
            var horizontal=Math.Abs(a.Y-b.Y)<.01;var delta=p-_start;
            if(horizontal){a=a.WithY(a.Y+delta.Y);b=b.WithY(b.Y+delta.Y);}else{a=a.WithX(a.X+delta.X);b=b.WithX(b.X+delta.X);}
            // Preserve the original route around a parallel, shifted segment.
            var manual=_connectorRoute.Skip(1).Take(_connectorHandle-1).Concat(new[]{a,b}).Concat(_connectorRoute.Skip(_connectorHandle).Take(_connectorRoute.Count-_connectorHandle-1));
            var points=manual.Select(v=>DiagramConnectorGeometry.Data(ClampPoint(v))).ToList();
            if(points.Count>128)return true;
            c.Waypoints=points;
        }
        Commit();NotifySelection();return true;
    }
    private static Point ClampPoint(Point p)=>new(Math.Clamp(p.X,-110000,110000),Math.Clamp(p.Y,-110000,110000));
    private void FinishConnectorPointer(Point p,bool free)
    {
        if(_previewConnector is {} c)
        {
            _previewConnector=null;
            if((p-_start).Magnitude()>=4/Zoom)
            {
                c.End=EndpointAt(p,free);
                Document.Connectors.Add(c);_selected.Clear();_selected.Add(c.Id);Commit();NotifySelection();
            }
        }
        _connectorBefore=null;
    }
    private void DrawConnectorInteraction(DrawingContext context)
    {
        var pen=new Pen(WorkspaceColors.Accent,1/Zoom);
        foreach(var c in Document.Connectors.Where(c=>_selected.Contains(c.Id)))
        {
            var route=DiagramConnectorGeometry.Route(Document,c);
            for(var i=1;i<route.Count;i++)context.DrawLine(new Pen(WorkspaceColors.Accent,Math.Max(c.Width,2/Zoom)),route[i-1],route[i]);
            if(SelectionCount!=1)continue;
            foreach(var p in new[]{route[0],route[^1]}.Concat(c.Waypoints.Select(DiagramConnectorGeometry.Point)))context.DrawEllipse(Brushes.White,pen,p,4/Zoom,4/Zoom);
            if(c.Kind=="orthogonal")for(var i=1;i<route.Count;i++)
            {
                var mid=route[i-1]+(route[i]-route[i-1])*.5;
                context.DrawRectangle(Brushes.White,pen,new Rect(mid.X-2.5/Zoom,mid.Y-2.5/Zoom,5/Zoom,5/Zoom));
            }
        }
        if(_previewConnector is {} preview)DiagramConnectorGeometry.Draw(context,Document,preview);
        if(ConnectionMode)
        {
            var shapes=new[]{HitShape(_hoverPoint),Document.Shapes.FirstOrDefault(s=>s.Id==_previewConnector?.Start.ShapeId)}.OfType<DiagramRectangle>().Distinct();
            foreach(var shape in shapes)foreach(var port in new[]{"top","right","bottom","left"})
            {
                var p=DiagramConnectorGeometry.Endpoint(Document,new(){ShapeId=shape.Id,Port=port},_hoverPoint);
                context.DrawEllipse(Brushes.White,pen,p,4/Zoom,4/Zoom);
            }
        }
    }
    private void DetachDeletedShapes(ISet<string> ids)
    {
        foreach(var c in Document.Connectors)
        {
            var (a,b)=DiagramConnectorGeometry.Endpoints(Document,c);
            if(c.Start.ShapeId is {} sa && ids.Contains(sa))c.Start=new(){X=a.X,Y=a.Y};
            if(c.End.ShapeId is {} sb && ids.Contains(sb))c.End=new(){X=b.X,Y=b.Y};
        }
    }
}
