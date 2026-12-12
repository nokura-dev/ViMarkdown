using Avalonia;
using Avalonia.Input;

namespace ViMarkdown;

internal sealed partial class DiagramCanvas
{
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
    private Vector _calloutTipGrabOffset;
    private int _handle = -1;
    private bool _space;
    private string? _dragTarget;
    private bool _editOnClick;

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
            var duplicate = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (!ConnectionMode && !duplicate && SelectedShapes is [var callout] && callout.Kind == DiagramCallout.Kind)
            {
                var tip = DiagramRenderer.ShapeTransform(callout)
                    .Transform(DiagramCallout.Tip(DiagramRenderer.ShapeBounds(callout), callout));
                var grabOffset = tip - _start;
                if (Math.Abs(grabOffset.X) <= 5 / Zoom && Math.Abs(grabOffset.Y) <= 5 / Zoom)
                {
                    _gesture = "callout-tip";
                    _calloutTipGrabOffset = grabOffset;
                    e.Pointer.Capture(this);
                    e.Handled = true;
                    return;
                }
            }
            if(BeginConnectorPointer(e,_start)) return;
            var chosen=SelectedShapes;
            var handlePoint=_start;
            if(chosen.Count==1) { _resizeTransform=DiagramRenderer.ShapeTransform(chosen[0]); handlePoint=_resizeTransform.Invert().Transform(_start); }
            _handle = -1;
            if (chosen.Count == 1 && !chosen[0].Collapsed)
            {
                var handles = Handles(DiagramRenderer.ShapeBounds(chosen[0]));
                for (var i = 0; i < handles.Length; i++)
                {
                    var delta = handles[i] - handlePoint;
                    if (!HasResizeHandle(chosen[0], i) || Math.Abs(delta.X) > 5 / Zoom || Math.Abs(delta.Y) > 5 / Zoom)
                        continue;
                    _handle = i;
                    break;
                }
            }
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
        if (_gesture == "callout-tip")
        {
            if (Selected is { Kind: DiagramCallout.Kind } callout)
            {
                var body = DiagramRenderer.ShapeBounds(callout);
                var tip = DiagramRenderer.ShapeTransform(callout).Invert().Transform(point + _calloutTipGrabOffset);
                var offset = tip - body.Center;
                var x = Math.Clamp(offset.X, -DiagramCallout.MaxTipOffset, DiagramCallout.MaxTipOffset);
                var y = Math.Clamp(offset.Y, -DiagramCallout.MaxTipOffset, DiagramCallout.MaxTipOffset);
                if (DiagramCallout.Tip(body, callout) != body.Center + new Vector(x, y))
                {
                    callout.CalloutTipX = x;
                    callout.CalloutTipY = y;
                    Commit();
                }
            }
            e.Handled = true;
            return;
        }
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
        else if (_gesture=="resize")
            Resize(SnapPoint(point,e.KeyModifiers.HasFlag(KeyModifiers.Alt)),e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }
    private void BeginObjectDrag(string id, string gesture, PointerPressedEventArgs e)
    {
        _dragTarget = id;
        _editOnClick = gesture != "duplicate-drag" && e.ClickCount == 2;
        _gesture = gesture;
        e.Pointer.Capture(this);
        e.Handled = true;
    }
    private void Resize(Point point, bool preserveAspectRatio)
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
        if (preserveAspectRatio && _handle % 2 == 0)
        {
            // Project onto the original diagonal, keeping the opposite corner anchored.
            var scale = (width * r.Width + height * r.Height) /
                (r.Width * r.Width + r.Height * r.Height);
            var minimum = Math.Max(16 / before.Width, 16 / before.Height);
            var maximum = Math.Min(8192 / before.Width, 8192 / before.Height);
            sx = sy = Math.Clamp(scale, minimum, maximum);
        }
        var x=left ? r.Right-r.Width*sx : r.Left; var y=top ? r.Bottom-r.Height*sy : r.Top;
        var shape=Document.Shapes.First(s=>s.Id==before.Id);
        var w=before.Width*sx;var h=before.Height*sy;var center=_resizeTransform.Transform(new Point(x+w/2,y+h/2));
        var nx=Math.Clamp(center.X-w/2,-100000,100000);var ny=Math.Clamp(center.Y-h/2,-100000,100000);
        var previous=(shape.X,shape.Y,shape.Width,shape.Height);var previousSizes=shape.LaneSizes.ToArray();
        shape.X=nx;shape.Y=ny;shape.Width=w;shape.Height=h;
        if (shape.Kind == DiagramCallout.Kind)
        {
            if ((nx, ny, w, h) == (before.X, before.Y, before.Width, before.Height))
            {
                shape.CalloutTipX = before.CalloutTipX;
                shape.CalloutTipY = before.CalloutTipY;
            }
            else
            {
                var tip = _resizeTransform.Transform(DiagramCallout.Tip(r, before));
                var localTip = DiagramRenderer.ShapeTransform(shape).Invert().Transform(tip);
                var offset = localTip - DiagramRenderer.ShapeBounds(shape).Center;
                shape.CalloutTipX = Math.Clamp(offset.X, -DiagramCallout.MaxTipOffset, DiagramCallout.MaxTipOffset);
                shape.CalloutTipY = Math.Clamp(offset.Y, -DiagramCallout.MaxTipOffset, DiagramCallout.MaxTipOffset);
            }
        }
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
                if (Selected is { Kind: not "image" }) EditTextRequested?.Invoke();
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
}
