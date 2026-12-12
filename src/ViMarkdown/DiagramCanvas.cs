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
    public DiagramRectangle? Selected => Document.Shapes.FindLast(shape => _selected.Contains(shape.Id));
    public event Action? Changed;
    public event Action<DiagramRectangle?>? SelectionChanged;
    public event Action? EditTextRequested;
    public event Action? ViewChanged;
    private const double InitialZoom = 2;
    public double Zoom { get; private set; } = InitialZoom;
    public Vector Pan { get; private set; }
    public bool ShowGrid { get; set; } = true;
    public double GridSpacing { get; set; } = DiagramStructure.Grid;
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
        if (_selected.Count != 1 || Selected is not { Kind: not "image" } shape || shape.Text==text) return;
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
    private void Commit()
    {
        NormalizeStructures();
        if (!RecordEdit()) return;
        Changed?.Invoke();
        InvalidateVisual();
    }
    private void NotifySelection() { if(Document.ToJson()==_checkpoint) _checkpointSelection=_selected.ToArray(); SelectionChanged?.Invoke(Selected); InvalidateVisual(); }
    private static Rect Union(IEnumerable<DiagramRectangle> shapes) => shapes.Select(DiagramRenderer.VisualBounds).Aggregate((a,b)=>a.Union(b));
    private static Point[] Handles(Rect r) => [r.TopLeft,new(r.Center.X,r.Top),r.TopRight,new(r.Right,r.Center.Y),r.BottomRight,new(r.Center.X,r.Bottom),r.BottomLeft,new(r.Left,r.Center.Y)];
    private static bool HasResizeHandle(DiagramRectangle shape, int index) =>
        shape.Kind != DiagramCallout.Kind || index % 2 == 0;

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
            context.DrawRectangle(null, new Pen(WorkspaceColors.Accent, 1.5 / Zoom), rect);
            var handlePen = new Pen(WorkspaceColors.Accent, 1 / Zoom);
            void DrawHandle(Point point) =>
                context.DrawRectangle(Brushes.White, handlePen,
                    new Rect(point.X - 3 / Zoom, point.Y - 3 / Zoom, 6 / Zoom, 6 / Zoom));
            var handles = shape.Collapsed ? Array.Empty<Point>() : Handles(rect);
            for (var i = 0; i < handles.Length; i++)
            {
                if (HasResizeHandle(shape, i)) DrawHandle(handles[i]);
            }
            if (shape.Kind == DiagramCallout.Kind)
                DrawHandle(DiagramCallout.Tip(rect, shape));
        }
        else if(selected.Count>1) context.DrawRectangle(null,new Pen(WorkspaceColors.Accent,1.5/Zoom),Union(selected));
        var visibleStart=ToWorld(default);var visibleEnd=ToWorld(new Point(Bounds.Width,Bounds.Height));
        var guidePen=new Pen(WorkspaceColors.Accent,1/Zoom);
        if(_guideX is {} gx) context.DrawLine(guidePen,new Point(gx,visibleStart.Y),new Point(gx,visibleEnd.Y));
        if(_guideY is {} gy) context.DrawLine(guidePen,new Point(visibleStart.X,gy),new Point(visibleEnd.X,gy));
        if(_range is { } range) context.DrawRectangle(new SolidColorBrush(Color.FromArgb(25,0,122,204)),new Pen(WorkspaceColors.Accent,1/Zoom),range);
    }
}
