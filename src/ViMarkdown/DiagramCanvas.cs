using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ViMarkdown;

internal sealed partial class DiagramCanvas : Control
{
    private static readonly IBrush GridDots=new SolidColorBrush(Color.Parse("#A0A0A0"));
    public DiagramDocument Document { get; private set; } = new();
    private readonly HashSet<string> _selected = [];
    public IReadOnlyList<DiagramRectangle> SelectedShapes => Document.Shapes.Where(s => _selected.Contains(s.Id)).ToArray();
    public DiagramRectangle? Selected => SelectedShapes.LastOrDefault();
    public event Action? Changed;
    public event Action<DiagramRectangle?>? SelectionChanged;
    public event Action? EditTextRequested;
    public event Action? ViewChanged;
    private const double InitialZoom = 2;
    public double Zoom { get; private set; } = InitialZoom;
    public Vector Pan { get; private set; }
    public bool ShowGrid { get; set; } = true;
    public double GridSpacing { get; set; } = DiagramStructure.Grid;
    private string? _gesture;
    private Point _start;
    private Vector _panStart;
    private IPointer? _rightPanPointer;
    private bool _rightPanDragged;
    private Rect? _range;
    private HashSet<string> _selectionStart = [];
    private List<DiagramRectangle> _before = [];
    private Rect _resizeBounds;
    private Matrix _resizeTransform;
    private int _handle = -1;
    private bool _space;
    private string? _dragTarget;
    private bool _editOnClick;
    private bool _fitOnArrange;
    private double? _zoomOnArrange;

    public DiagramRectangle? ContextShape { get; private set; }

    public DiagramCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        ResetHistory();
        AddHandler(ContextRequestedEvent, (sender, e) =>
        {
            if (e.TryGetPosition(this, out var position))
            {
                ContextShape = HitShape(ToWorld(position));
                if (_rightPanDragged) e.Handled = true;
            }
            else
                ContextShape = SelectionCount == 1 ? Selected : null;
        }, RoutingStrategies.Tunnel);
    }
    public Point ToWorld(Point point) => new((point.X-Pan.X)/Zoom,(point.Y-Pan.Y)/Zoom);

    public void SetDocument(DiagramDocument document)
    {
        Document = document; _selected.Clear(); ResetHistory(); NotifySelection();
        Zoom = InitialZoom;
        Pan = default;
        RequestContentFit(InitialZoom);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }
    public void AddRectangle(Point? point = null) => AddShape("rectangle",point);
    public void AddShape(string kind, Point? point = null)
    {
        if (Document.Shapes.Count >= 1000 || DiagramShapeLibrary.Find(kind) is not { } definition) return;
        var origin = SnapPoint(point ?? ToWorld(new Point(64+Document.Shapes.Count%8*24,64+Document.Shapes.Count%8*24)),false,kind is "container" or "horizontal-lanes" or "vertical-lanes");
        var shape = new DiagramRectangle
        {
            Kind=kind, X=Math.Clamp(origin.X,-100000,100000), Y=Math.Clamp(origin.Y,-100000,100000),
            Width=definition.InitialSize.Width, Height=definition.InitialSize.Height,
            FontSize=DiagramDocument.DefaultFontSize,
            Text=definition.Category=="システム" ? "" : definition.Name
        };
        _guideX=_guideY=null;
        Document.Shapes.Add(shape); _selected.Clear(); _selected.Add(shape.Id); Commit(); NotifySelection();
    }
    public void ChangeText(string text)
    {
        if(SelectedConnector is {} connector) { if(connector.Text!=text) {connector.Text=text;Commit();} return; }
        if (_selected.Count != 1 || Selected is not { } shape || shape.Text==text) return;
        shape.Text=text; Commit();
    }
    public void EditSelected(Action<DiagramRectangle> edit)
    {
        var roots=SelectedShapes.Where(s=>!DiagramStructure.Ancestors(Document,s).Any(_selected.Contains)).ToArray();
        foreach(var shape in roots)
        {
            var before=Clone(shape);var descendants=DiagramStructure.Closure(Document,new[]{shape.Id}).Select(Clone).ToArray();
            edit(shape);
            var laneResize=before.Kind is "horizontal-lanes" or "vertical-lanes" && (before.Width!=shape.Width || before.Height!=shape.Height) && before.Rotation==shape.Rotation && before.FlipHorizontal==shape.FlipHorizontal && before.FlipVertical==shape.FlipVertical;
            if(laneResize)ConstrainLaneResize(before,shape,descendants);
            if(DiagramStructure.IsContainer(shape) && (before.Width!=shape.Width || before.Height!=shape.Height))NormalizeStructureGrid(shape);
            TransformChildren(before,shape,descendants,Document,laneResize);
        }
        Commit();NotifySelection();
    }
    public void EditSelectedTextStyle(Action<DiagramRectangle> edit, Action<DiagramConnector>? editConnector = null)
    {
        foreach(var shape in SelectedShapes.Where(s=>s.Kind!="image")) edit(shape);
        if(editConnector is not null)
            foreach(var connector in Document.Connectors.Where(c=>_selected.Contains(c.Id))) editConnector(connector);
        Commit();NotifySelection();
    }
    public void DuplicateSelected()
    {
        if(CopySelection() is not {} json)return;
        var copy=DiagramDocument.FromJson(json);
        if(json.Length>80_000_000 || Document.Shapes.Count+copy.Shapes.Count>1000 || Document.Connectors.Count+copy.Connectors.Count>1000)return;
        _lastPaste=null;PasteContents(json);
    }
    public void DeleteSelected() => DeleteIds(_selected.ToArray());
    private static DiagramRectangle Clone(DiagramRectangle shape) => JsonSerializer.Deserialize<DiagramRectangle>(JsonSerializer.Serialize(shape))!;
    private void Commit() { NormalizeStructures(); if(Document.ToJson()==_checkpoint) return; RecordEdit(); Changed?.Invoke(); InvalidateVisual(); }
    private void NotifySelection() { if(Document.ToJson()==_checkpoint) _checkpointSelection=_selected.ToArray(); SelectionChanged?.Invoke(Selected); InvalidateVisual(); }
    private static Rect Union(IEnumerable<DiagramRectangle> shapes) => shapes.Select(DiagramRenderer.VisualBounds).Aggregate((a,b)=>a.Union(b));
    private static Point[] Handles(Rect r) => [r.TopLeft,new(r.Center.X,r.Top),r.TopRight,new(r.Right,r.Center.Y),r.BottomRight,new(r.Center.X,r.Bottom),r.BottomLeft,new(r.Left,r.Center.Y)];

    public void SetZoom(double value, Point? anchor = null)
    {
        var screen=anchor ?? new Point(Bounds.Width/2,Bounds.Height/2);
        var world=ToWorld(screen); Zoom=Math.Clamp(value,.1,4);
        Pan=new Vector(screen.X-world.X*Zoom,screen.Y-world.Y*Zoom); ViewChanged?.Invoke(); InvalidateVisual();
    }
    private void RequestContentFit(double? zoom = null)
    {
        _zoomOnArrange = zoom;
        _fitOnArrange=Document.Shapes.Count>0 || Document.Connectors.Count>0;
        if(_fitOnArrange)InvalidateArrange();
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var result=base.ArrangeOverride(finalSize);
        if(_fitOnArrange && finalSize.Width>0 && finalSize.Height>0)
        {
            _fitOnArrange=false;
            FitContent(finalSize, _zoomOnArrange);
        }
        return result;
    }
    public void FitAll() => FitContent(Bounds.Size);
    private void FitContent(Size viewport, double? zoom = null)
    {
        if (Document.Shapes.Count==0 && Document.Connectors.Count==0) { Zoom=1; Pan=default; }
        else
        {
            var bounds=DiagramRenderer.ContentBounds(Document).Inflate(24);
            var width=Math.Max(100,viewport.Width-270);
            Zoom=zoom ?? Math.Clamp(Math.Min(width/bounds.Width,Math.Max(100,viewport.Height)/bounds.Height),.1,4);
            Pan=new Vector(width/2-bounds.Center.X*Zoom,viewport.Height/2-bounds.Center.Y*Zoom);
        }
        ViewChanged?.Invoke(); InvalidateVisual();
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var properties=e.GetCurrentPoint(this).Properties;
        if (properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            if (_gesture is not null || _rightPanPointer is not null) return;
            Focus();
            _rightPanPointer = e.Pointer;
            _rightPanDragged = false;
            _start = e.GetPosition(this);
            _panStart = Pan;
            e.Pointer.Capture(this);
            return;
        }
        if (_rightPanPointer is not null) return;
        _gestureRecorded=false;
        if (!properties.IsLeftButtonPressed && !properties.IsMiddleButtonPressed) return;
        Focus(); _start=ToWorld(e.GetPosition(this));
        if (properties.IsMiddleButtonPressed || _space)
        {
            _gesture="pan"; _start=e.GetPosition(this); _panStart=Pan;
        }
        else
        {
            if(BeginConnectorPointer(e,_start)) return;
            var chosen=SelectedShapes;
            var handlePoint=_start;
            if(chosen.Count==1) { _resizeTransform=DiagramRenderer.ShapeTransform(chosen[0]); handlePoint=_resizeTransform.Invert().Transform(_start); }
            _handle=chosen.Count!=1 || chosen[0].Collapsed ? -1 : Array.FindIndex(Handles(DiagramRenderer.ShapeBounds(chosen[0])),p=>new Rect(p.X-5/Zoom,p.Y-5/Zoom,10/Zoom,10/Zoom).Contains(handlePoint));
            var duplicate = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (_handle>=0 && !duplicate)
            {
                _gesture="resize"; _resizeRootId=chosen[0].Id; _resizeBounds=DiagramRenderer.ShapeBounds(chosen[0]); _before=OperationShapes.Select(Clone).ToList();_structureRoutesBefore=Document.Connectors.Select(CloneConnector).ToList();
            }
            else
            {
                var hit=HitShape(_start);
                if(hit is not null)hit=SelectionTarget(hit,e.KeyModifiers.HasFlag(KeyModifiers.Alt));
                var add=(e.KeyModifiers & (KeyModifiers.Control|KeyModifiers.Shift|KeyModifiers.Meta))!=0;
                if (hit is not null)
                {
                    if (duplicate)
                    {
                        BeginObjectDrag(hit.Id, "duplicate-drag", e);
                        return;
                    }
                    if (add) { if (!_selected.Add(hit.Id)) _selected.Remove(hit.Id); }
                    else if (!_selected.Contains(hit.Id)) { _selected.Clear(); _selected.Add(hit.Id); }
                    NotifySelection();
                    BeginObjectDrag(hit.Id, "move-shape", e);
                    return;
                }
                else
                {
                    if (!add) _selected.Clear();
                    _selectionStart=new(_selected); _gesture="range"; _range=new Rect(_start,_start);
                }
                NotifySelection();
            }
        }
        e.Pointer.Capture(this); e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_rightPanPointer == e.Pointer)
        {
            UpdateRightPan(e.GetPosition(this));
            return;
        }
        if(MoveConnectorPointer(ToWorld(e.GetPosition(this)),e))return;
        if (_gesture is null) return;
        if (_gesture=="pan")
        {
            var delta=e.GetPosition(this)-_start; Pan=_panStart+new Vector(delta.X,delta.Y); ViewChanged?.Invoke(); InvalidateVisual(); return;
        }
        var point=ToWorld(e.GetPosition(this));
        if (_gesture=="range")
        {
            var range = new Rect(_start, point).Normalize();
            _range = range;
            var requireContainment = point.X >= _start.X;
            bool Matches(Rect bounds) =>
                requireContainment ? range.Contains(bounds) : range.Intersects(bounds);

            _selected.Clear();
            _selected.UnionWith(_selectionStart);
            var candidates = Document.Shapes
                .Where(shape => shape.Kind != "group" && DiagramStructure.Visible(Document, shape))
                .GroupBy(shape => SelectionTarget(shape, false).Id);
            foreach (var candidate in candidates)
            {
                var bounds = candidate.Select(DiagramRenderer.VisualBounds);
                if (requireContainment ? bounds.All(Matches) : bounds.Any(Matches))
                    _selected.Add(candidate.Key);
            }
            foreach (var connector in Document.Connectors)
            {
                if (Matches(DiagramConnectorGeometry.Bounds(Document, connector)))
                    _selected.Add(connector.Id);
            }
            NotifySelection();
            return;
        }
        var duplicated = false;
        if (_gesture is "duplicate-drag" or "move-connector" or "move-shape")
        {
            if ((point - _start).Magnitude() <= 3 / Zoom)
                return;
            var target = _dragTarget;
            _dragTarget = null;
            _editOnClick = false;
            if (target is not null && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (!_selected.Contains(target))
                {
                    _selected.Clear();
                    _selected.Add(target);
                    NotifySelection();
                }
                var copy = CreateSelectionCopy(preserveDetachedRoutes: true);
                if (Document.Shapes.Count + copy.Shapes.Count > 1000 ||
                    Document.Connectors.Count + copy.Connectors.Count > 1000)
                {
                    _gesture = "blocked-move";
                    return;
                }
                InsertContents(copy, 0, 0);
                duplicated = true;
                _before = OperationShapes.Select(Clone).ToList();
                _connectorsBefore = MovementConnectors();
            }
            else if (_gesture == "move-shape")
            {
                _before = OperationShapes.Select(Clone).ToList();
                _connectorsBefore = MovementConnectors();
            }
            else if (_gesture == "move-connector" && SelectedConnector is {} connector)
            {
                _before = [];
                var before = CloneConnector(connector);
                DetachConnectorRoute(before);
                _connectorsBefore = [before];
            }
            else
            {
                _gesture = "blocked-move";
                return;
            }

            _gesture = "move";
        }
        if (_gesture=="move")
        {
            if(HasCrossLaneSelection())
            {
                if((point-_start).Magnitude()>3/Zoom){RejectCrossLaneMove();_gesture="blocked-move";_guideX=_guideY=null;InvalidateVisual();}
                return;
            }
            var delta=SnapMove(point-_start,e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            var dx=Math.Clamp(delta.X,_before.Count==0 ? -200000 : -100000-_before.Min(s=>s.X),_before.Count==0 ? 200000 : 100000-_before.Max(s=>s.X));
            var dy=Math.Clamp(delta.Y,_before.Count==0 ? -200000 : -100000-_before.Min(s=>s.Y),_before.Count==0 ? 200000 : 100000-_before.Max(s=>s.Y));
            var changed=false;
            foreach (var before in _before)
            {
                var shape=Document.Shapes.Single(s=>s.Id==before.Id);
                changed |= shape.X!=before.X+dx || shape.Y!=before.Y+dy;
                shape.X=before.X+dx; shape.Y=before.Y+dy;
            }
            changed |= MoveConnectors(dx,dy);
            if (changed || duplicated) { Commit(); NotifySelection(); }
        }
        else if (_gesture=="resize") Resize(SnapPoint(point,e.KeyModifiers.HasFlag(KeyModifiers.Alt)));
    }
    private void BeginObjectDrag(string id, string gesture, PointerPressedEventArgs e)
    {
        _dragTarget = id;
        _editOnClick = gesture != "duplicate-drag" && e.ClickCount == 2;
        _gesture = gesture;
        e.Pointer.Capture(this);
        e.Handled = true;
    }
    private void Resize(Point point)
    {
        point=_resizeTransform.Invert().Transform(point);
        var r=_resizeBounds;
        var left=_handle is 0 or 6 or 7; var right=_handle is 2 or 3 or 4;
        var top=_handle is 0 or 1 or 2; var bottom=_handle is 4 or 5 or 6;
        var width=Math.Max(1,right ? point.X-r.Left : left ? r.Right-point.X : r.Width);
        var height=Math.Max(1,bottom ? point.Y-r.Top : top ? r.Bottom-point.Y : r.Height);
        var before=_before.First(s=>s.Id==_resizeRootId);
        var sx=Math.Clamp(width/r.Width,16/before.Width,8192/before.Width);
        var sy=Math.Clamp(height/r.Height,16/before.Height,8192/before.Height);
        var x=left ? r.Right-r.Width*sx : r.Left; var y=top ? r.Bottom-r.Height*sy : r.Top;
        var shape=Document.Shapes.First(s=>s.Id==before.Id);
        var w=before.Width*sx;var h=before.Height*sy;var center=_resizeTransform.Transform(new Point(x+w/2,y+h/2));
        var nx=Math.Clamp(center.X-w/2,-100000,100000);var ny=Math.Clamp(center.Y-h/2,-100000,100000);
        var previous=(shape.X,shape.Y,shape.Width,shape.Height);var previousSizes=shape.LaneSizes.ToArray();
        shape.X=nx;shape.Y=ny;shape.Width=w;shape.Height=h;
        RestoreResizeMembers(before);ConstrainLaneResize(before,shape,_before);
        if(DiagramStructure.IsContainer(shape))NormalizeStructureGrid(shape);
        TransformChildren(before,shape,_before,Document,true,_structureRoutesBefore);
        if(previous!=(shape.X,shape.Y,shape.Width,shape.Height) || !previousSizes.SequenceEqual(shape.LaneSizes)) { Commit(); NotifySelection(); }
    }
    private void UpdateRightPan(Point position)
    {
        var delta = position - _start;
        if (!_rightPanDragged && delta.Magnitude() <= 3) return;
        _rightPanDragged = true;
        var pan = _panStart + delta;
        if (Pan == pan) return;
        Pan = pan;
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_rightPanPointer == e.Pointer)
        {
            if (e.InitialPressMouseButton != MouseButton.Right &&
                e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonReleased)
                return;
            UpdateRightPan(e.GetPosition(this));
            _rightPanPointer = null;
            if (_rightPanDragged)
                e.Handled = true;
            else
            {
                var location = ToWorld(_start);
                var shape = HitShape(location);
                var contextTargetId = shape is not null
                    ? SelectionTarget(shape, e.KeyModifiers.HasFlag(KeyModifiers.Alt)).Id
                    : HitConnector(location)?.Id;
                if (contextTargetId is not null && !_selected.Contains(contextTargetId))
                {
                    _selected.Clear();
                    _selected.Add(contextTargetId);
                    NotifySelection();
                }
            }
            base.OnPointerReleased(e);
            e.Pointer.Capture(null);
            return;
        }
        if (_dragTarget is {} id)
        {
            if (_gesture == "duplicate-drag")
            {
                if (!_selected.Add(id))
                    _selected.Remove(id);
                NotifySelection();
            }
            else if (_editOnClick)
            {
                _selected.Clear();
                _selected.Add(id);
                NotifySelection();
                EditTextRequested?.Invoke();
            }
        }
        _dragTarget = null;
        _editOnClick = false;
        FinishConnectorPointer(ToWorld(e.GetPosition(this)),e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        base.OnPointerReleased(e); _gesture=null; _range=null; _guideX=_guideY=null; e.Pointer.Capture(null); InvalidateVisual();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { if (_rightPanPointer == e.Pointer) _rightPanPointer=null; _previewConnector=null;_dragTarget=null;_editOnClick=false;_endpointEditBefore=null;_connectorRoute=[]; _gesture=null; _range=null; _guideX=_guideY=null; base.OnPointerCaptureLost(e); InvalidateVisual(); }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if ((e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            if (e.Delta.Y != 0)
                SetZoom(Zoom + Math.Sign(e.Delta.Y) * 0.25, e.GetPosition(this));
        }
        else if ((e.KeyModifiers & KeyModifiers.Meta) != 0)
            SetZoom(Zoom * Math.Pow(1.15, e.Delta.Y), e.GetPosition(this));
        else { Pan+=new Vector(e.Delta.X*32,e.Delta.Y*32); ViewChanged?.Invoke(); InvalidateVisual(); }
        e.Handled=true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key==Key.Space) { _space=true; e.Handled=true; }
        else if (e.Key is Key.Delete or Key.Back) { DeleteSelected(); e.Handled=true; }
        else if (e.Key==Key.Escape) { SetConnectionMode(false); _selected.Clear(); NotifySelection(); e.Handled=true; }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var amount=e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
            NudgeSelection(e.Key==Key.Left ? -amount : e.Key==Key.Right ? amount : 0,e.Key==Key.Up ? -amount : e.Key==Key.Down ? amount : 0);
            e.Handled=true;
        }
    }
    protected override void OnKeyUp(KeyEventArgs e) { if(e.Key==Key.Space) _space=false; base.OnKeyUp(e); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { _space=false; base.OnLostFocus(e); }
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(WorkspaceColors.Canvas,new Rect(Bounds.Size));
        if (ShowGrid)
        {
            var spacing=Math.Clamp(GridSpacing,10,100)*Zoom; while(spacing<8) spacing*=2;
            for(var y=((Pan.Y%spacing)+spacing)%spacing;y<Bounds.Height;y+=spacing)
                for(var x=((Pan.X%spacing)+spacing)%spacing;x<Bounds.Width;x+=spacing)
                    context.DrawEllipse(GridDots,null,new Point(x,y),1.1,1.1);
        }
        using var transform=context.PushTransform(new Matrix(Zoom,0,0,Zoom,Pan.X,Pan.Y));
        DiagramRenderer.Draw(context,Document);
        DrawConnectorInteraction(context);
        var selected=SelectedShapes;
        if(selected.Count==1)
        {
            var shape=selected[0];
            using var selectedTransform=context.PushTransform(DiagramRenderer.ShapeTransform(shape));
            var rect=DiagramStructure.DisplayBounds(shape);
            context.DrawRectangle(null,new Pen(WorkspaceColors.Accent,1.5/Zoom),rect);
            foreach(var point in shape.Collapsed ? Array.Empty<Point>() : Handles(rect)) context.DrawRectangle(Brushes.White,new Pen(WorkspaceColors.Accent,1/Zoom),new Rect(point.X-3/Zoom,point.Y-3/Zoom,6/Zoom,6/Zoom));
        }
        else if(selected.Count>1) context.DrawRectangle(null,new Pen(WorkspaceColors.Accent,1.5/Zoom),Union(selected));
        var visibleStart=ToWorld(default);var visibleEnd=ToWorld(new Point(Bounds.Width,Bounds.Height));
        var guidePen=new Pen(WorkspaceColors.Accent,1/Zoom);
        if(_guideX is {} gx) context.DrawLine(guidePen,new Point(gx,visibleStart.Y),new Point(gx,visibleEnd.Y));
        if(_guideY is {} gy) context.DrawLine(guidePen,new Point(visibleStart.X,gy),new Point(visibleEnd.X,gy));
        if(_range is { } range) context.DrawRectangle(new SolidColorBrush(Color.FromArgb(25,0,122,204)),new Pen(WorkspaceColors.Accent,1/Zoom),range);
    }
}
