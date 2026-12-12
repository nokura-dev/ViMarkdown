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
    private DiagramConnector? _endpointEditBefore;
    private DiagramEndpoint? _draggedEndpoint;
    private int _connectorHandle=-1;
    private int _centralSegment;
    private List<Point> _connectorRoute=[];
    private Point _hoverPoint;
    private void DetachConnectorRoute(DiagramConnector connector)
    {
        var route = DiagramConnectorGeometry.Route(Document, connector);
        connector.Start = new(){X=route[0].X,Y=route[0].Y};
        connector.End = new(){X=route[^1].X,Y=route[^1].Y};
        // Manual routes already use the same bend coordinates with free endpoints.
        if (connector.Kind == "orthogonal" && connector.Waypoints.Count == 0)
            connector.Waypoints = route.Skip(1).SkipLast(1).Select(DiagramConnectorGeometry.Data).ToList();
        connector.BendPosition = null;
    }
    private bool MoveConnectors(double dx,double dy)
    {
        if (_gesture == "move" && _before.Count == 0 && _connectorsBefore.Count > 0)
        {
            var points = _connectorsBefore.SelectMany(c => c.Waypoints
                .Append(new(){X=c.Start.X,Y=c.Start.Y}).Append(new(){X=c.End.X,Y=c.End.Y})).ToList();
            dx = Math.Clamp(dx, -110000 - points.Min(p=>p.X), 110000 - points.Max(p=>p.X));
            dy = Math.Clamp(dy, -110000 - points.Min(p=>p.Y), 110000 - points.Max(p=>p.Y));
        }
        var changed=false;
        foreach(var before in _connectorsBefore)
        {
            var c=Document.Connectors.FirstOrDefault(c=>c.Id==before.Id);if(c is null)continue;
            var old=JsonSerializer.Serialize(c);
            var copy=CloneConnector(before);
            if(copy.Start.ShapeId is null){copy.Start.X=Math.Clamp(copy.Start.X+dx,-110000,110000);copy.Start.Y=Math.Clamp(copy.Start.Y+dy,-110000,110000);}
            if(copy.End.ShapeId is null){copy.End.X=Math.Clamp(copy.End.X+dx,-110000,110000);copy.End.Y=Math.Clamp(copy.End.Y+dy,-110000,110000);}
            foreach(var p in copy.Waypoints){p.X=Math.Clamp(p.X+dx,-110000,110000);p.Y=Math.Clamp(p.Y+dy,-110000,110000);}
            c.Start=copy.Start;c.End=copy.End;c.Waypoints=copy.Waypoints;c.BendPosition=copy.BendPosition;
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
    private DiagramRectangle? HitShape(Point p) => Document.Shapes
        .Where(s => s.Kind != "group" && DiagramStructure.Visible(Document, s))
        .OrderBy(s => DiagramStructure.Ancestors(Document, s).Count())
        .LastOrDefault(shape =>
        {
            var local = DiagramRenderer.ShapeTransform(shape).Invert().Transform(p);
            var bounds = DiagramStructure.DisplayBounds(shape);
            return shape.Kind == DiagramCallout.Kind
                ? DiagramCallout.Outline(bounds, DiagramCallout.Tip(bounds, shape)).FillContains(local)
                : bounds.Contains(local);
        });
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
    public bool AutoConnect { get; set; } = true;

    private DiagramEndpoint EndpointAt(Point p,bool free)
    {
        p=new(Math.Clamp(p.X,-110000,110000),Math.Clamp(p.Y,-110000,110000));
        if(!free)
        {
            foreach(var shape in Document.Shapes.Where(s=>s.Kind!="group" && DiagramStructure.Visible(Document,s)).OrderByDescending(s=>DiagramStructure.Ancestors(Document,s).Count()).Reverse())
            {
                var radius = 9 / Zoom;
                var local = DiagramRenderer.ShapeTransform(shape).Invert().Transform(p);
                if (!DiagramStructure.DisplayBounds(shape).Inflate(radius).Contains(local))
                    continue;
                DiagramEndpoint? closest = null;
                var closestDistance = double.PositiveInfinity;
                foreach (var port in DiagramPorts.ForShape(shape.Kind))
                {
                    var endpoint = new DiagramEndpoint { ShapeId = shape.Id, Port = port.Id, X = p.X, Y = p.Y };
                    var distance = (DiagramConnectorGeometry.Endpoint(Document, endpoint, p) - p).Magnitude();
                    if (distance <= radius && distance < closestDistance)
                    {
                        closest = endpoint;
                        closestDistance = distance;
                    }
                }
                if (closest is not null)
                    return closest;
                if (AutoConnect && HitShape(p) == shape)
                    return new() { ShapeId = shape.Id, Port = "auto", X = p.X, Y = p.Y };
            }
        }
        var snapped=GridSnap && !free ? new Point(Math.Round(p.X/GridSpacing)*GridSpacing,Math.Round(p.Y/GridSpacing)*GridSpacing) : p;
        return new(){X=snapped.X,Y=snapped.Y};
    }
    private bool BeginConnectorPointer(PointerPressedEventArgs e,Point p)
    {
        _draggedEndpoint = null;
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
            var handle = Array.FindIndex(new[] { route[0], route[^1] }, a => (a - p).Magnitude() <= 7 / Zoom);
            var segment = DiagramConnectorGeometry.CentralSegment(route);
            if (handle >= 0 || segment > 0 && route.Count <= 128 &&
                (SegmentCenter(route, segment) - p).Magnitude() <= 6 / Zoom)
            {
                if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    BeginObjectDrag(selected.Id, "duplicate-drag", e);
                    return true;
                }
                _connectorHandle = handle;
                _endpointEditBefore = handle >= 0 ? CloneConnector(selected) : null;
                _centralSegment = segment;
                _connectorRoute = route;
                _gesture = "connector-edit";
                _start = p;
                e.Pointer.Capture(this);
                e.Handled = true;
                return true;
            }
        }
        // Shapes own their filled area; connector handles still take precedence above.
        if((HitShape(p) is null || DiagramStructure.IsContainer(HitShape(p)!)) && HitConnector(p) is {} hit)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                BeginObjectDrag(hit.Id, "duplicate-drag", e);
                return true;
            }
            var add=(e.KeyModifiers & (KeyModifiers.Meta|KeyModifiers.Shift))!=0;
            if(add){if(!_selected.Add(hit.Id))_selected.Remove(hit.Id);}else{_selected.Clear();_selected.Add(hit.Id);}
            NotifySelection();
            if (!add)
                BeginObjectDrag(hit.Id, "move-connector", e);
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
            _draggedEndpoint = EndpointAt(p, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            preview.End = _draggedEndpoint;
            InvalidateVisual();
            return true;
        }
        if (_gesture != "connector-edit" || SelectedConnector is not {} c)
            return false;
        if (_gestureRecorded || (p - _start).Magnitude() > 1 / Zoom)
            UpdateConnectorDrag(c, p, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        return true;
    }

    private void UpdateConnectorDrag(DiagramConnector connector, Point p, bool free)
    {
        if (_connectorHandle >= 0)
        {
            _draggedEndpoint = EndpointAt(p, free);
            connector.Reconnect(_draggedEndpoint, _connectorHandle == 0, _endpointEditBefore);
        }
        else
        {
            var a = _connectorRoute[_centralSegment - 1];
            var b = _connectorRoute[_centralSegment];
            var direction = b - a;
            var normal = new Vector(-direction.Y, direction.X) / direction.Magnitude();
            var delta = p - _start;
            var offset = normal * (delta.X * normal.X + delta.Y * normal.Y);
            if (connector.Kind != "orthogonal" ||
                !DiagramConnectorGeometry.MoveAutomaticBend(Document, connector, _connectorRoute, a + offset))
            {
                // Replace the old corners at the ends of the shifted segment.
                connector.Waypoints = _connectorRoute.Skip(1).Take(Math.Max(0, _centralSegment - 2))
                    .Append(a + offset).Append(b + offset)
                    .Concat(_connectorRoute.Skip(_centralSegment + 1).SkipLast(1))
                    .Select(point => DiagramConnectorGeometry.Data(ClampPoint(point))).ToList();
            }
        }
        Commit();
        NotifySelection();
    }

    private static Point SegmentCenter(IReadOnlyList<Point> route, int segment) =>
        route[segment - 1] + (route[segment] - route[segment - 1]) * .5;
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
        if (_gesture == "connector-edit" && SelectedConnector is {} edited &&
            (_gestureRecorded || (p - _start).Magnitude() > 1 / Zoom))
            UpdateConnectorDrag(edited, p, free);
        _draggedEndpoint = null;
        _endpointEditBefore = null;
        _connectorRoute = [];
    }
    private void DrawConnectorInteraction(DrawingContext context)
    {
        var pen=new Pen(WorkspaceColors.Accent,1/Zoom);
        foreach(var c in Document.Connectors.Where(c=>_selected.Contains(c.Id)))
        {
            var route=DiagramConnectorGeometry.Route(Document,c);
            DiagramConnectorDrawing.DrawSelectedRoute(context, c, route,
                new Pen(WorkspaceColors.Accent, Math.Max(c.Width, 2 / Zoom)));
            if(SelectionCount!=1)continue;
            foreach(var p in new[]{route[0],route[^1]})context.DrawEllipse(Brushes.White,pen,p,4/Zoom,4/Zoom);
            var segment = DiagramConnectorGeometry.CentralSegment(route);
            if (segment > 0 && route.Count <= 128)
            {
                var mid = SegmentCenter(route, segment);
                context.DrawRectangle(Brushes.White,pen,new Rect(mid.X-2.5/Zoom,mid.Y-2.5/Zoom,5/Zoom,5/Zoom));
            }
        }
        if(_previewConnector is {} preview)DiagramConnectorGeometry.Draw(context,Document,preview);
        if (ConnectionMode || (_gesture == "connector-edit" && _connectorHandle >= 0))
        {
            var shapes=new[]{HitShape(_hoverPoint),Document.Shapes.FirstOrDefault(s=>s.Id==_previewConnector?.Start.ShapeId)}.OfType<DiagramRectangle>().Distinct();
            foreach(var shape in shapes)foreach(var port in DiagramPorts.ForShape(shape.Kind))
            {
                var p=DiagramConnectorGeometry.Endpoint(Document,new(){ShapeId=shape.Id,Port=port.Id},_hoverPoint);
                context.DrawEllipse(Brushes.White,pen,p,4/Zoom,4/Zoom);
            }
        }
        if (_gesture is "connector-create" or "connector-edit" &&
            _draggedEndpoint is { ShapeId: not null } endpoint && DiagramPorts.Find(endpoint.Port) is not null)
        {
            var anchor = DiagramConnectorGeometry.Endpoint(Document, endpoint, _hoverPoint);
            var ringScale = 1 + Math.Clamp((Zoom - 2) / 2, 0, 1) * 0.5;
            var ringPen = new Pen(WorkspaceColors.Accent, 1.5 * ringScale / Zoom);
            var outerRadius = 9.75 * ringScale / Zoom;
            var innerRadius = 6 * ringScale / Zoom;
            context.DrawEllipse(null, ringPen, anchor, outerRadius, outerRadius);
            context.DrawEllipse(Brushes.White, ringPen, anchor, innerRadius, innerRadius);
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
