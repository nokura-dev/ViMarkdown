using Avalonia;

namespace ViMarkdown;

internal sealed partial class DiagramCanvas
{
    private sealed record EditState(string Json, string[] Selection);
    private readonly List<EditState> _undo=[];
    private readonly List<EditState> _redo=[];
    private string _checkpoint="";
    private string[] _checkpointSelection=[];
    private bool _gestureRecorded;
    public bool CanUndo => _undo.Count>0;
    public bool CanRedo => _redo.Count>0;
    public event Action? HistoryChanged;
    public bool GridSnap { get; set; } = true;
    public bool ShapeSnap { get; set; } = true;
    private double? _guideX, _guideY;

    private void ResetHistory()
    {
        _undo.Clear(); _redo.Clear(); _checkpoint=Document.ToJson(); _checkpointSelection=[];
        HistoryChanged?.Invoke();
    }
    private bool RecordEdit()
    {
        var json=Document.ToJson();
        if(json==_checkpoint) return false;
        if(_gesture is not ("move" or "resize" or "connector-edit" or "callout-tip") || !_gestureRecorded)
        {
            _undo.Add(new(_checkpoint,_checkpointSelection));
            // Bound both entry count and approximate retained UTF-16 JSON memory.
            while(_undo.Count>100 || _undo.Count>1 && _undo.Sum(s=>(long)s.Json.Length)>8_000_000) _undo.RemoveAt(0);
            _gestureRecorded=true;
        }
        _redo.Clear(); _checkpoint=json; _checkpointSelection=_selected.ToArray();
        HistoryChanged?.Invoke();
        return true;
    }
    public void Undo() => RestoreHistory(_undo,_redo);
    public void Redo() => RestoreHistory(_redo,_undo);
    private void RestoreHistory(List<EditState> from,List<EditState> to)
    {
        if(from.Count==0 || _gesture is not null) return;
        var state=from[^1]; from.RemoveAt(from.Count-1);
        to.Add(new(Document.ToJson(),_selected.ToArray()));
        ApplyContents(DiagramDocument.FromJson(state.Json));
        _selected.Clear(); _selected.UnionWith(state.Selection.Where(id=>Document.Shapes.Any(s=>s.Id==id) || Document.Connectors.Any(c=>c.Id==id)));
        _checkpoint=Document.ToJson(); _checkpointSelection=_selected.ToArray();
        NotifySelection(); Changed?.Invoke(); HistoryChanged?.Invoke();
    }
    private void ApplyContents(DiagramDocument source)
    {
        // Keep the document object shared with the saving/draft code.
        Document.SchemaVersion=source.SchemaVersion; Document.Shapes=source.Shapes;
        Document.Connectors=source.Connectors; Document.Assets=source.Assets;
        Document.AdditionalProperties=source.AdditionalProperties;
    }
    public void ReplaceContents(DiagramDocument source)
    {
        ApplyContents(source); _selected.Clear(); Commit(); NotifySelection(); RequestContentFit();
    }
    public void SelectAll() { _selected.Clear(); _selected.UnionWith(Document.Shapes.Where(s=>DiagramStructure.Visible(Document,s)).Select(s=>s.Id).Concat(Document.Connectors.Where(c=>DiagramStructure.Visible(Document,c)).Select(c=>c.Id))); NotifySelection(); }
    public string? CopySelection()
    {
        if(_selected.Count==0)return null;
        return CreateSelectionCopy().ToJson();
    }
    private DiagramDocument CreateSelectionCopy(bool preserveDetachedRoutes = false)
    {
        var ids=EffectiveIds();
        var copy=new DiagramDocument {Shapes=OperationShapes.Select(Clone).ToList()};
        foreach(var s in copy.Shapes)
        {
            if(s.ParentId is {} parent && !ids.Contains(parent))s.ParentId=null;
            if(s.GroupId is {} group && !ids.Contains(group))s.GroupId=null;
            if(s.AssetId is {} asset)copy.Assets[asset]=Document.Assets[asset];
        }
        foreach(var line in Document.Connectors.Where(c=>ids.Contains(c.Id) || c.Start.ShapeId is {} a && c.End.ShapeId is {} b && ids.Contains(a) && ids.Contains(b)))
        {
            var c=CloneConnector(line);var(a,b)=DiagramConnectorGeometry.Endpoints(Document,c);
            var retainStart = c.Start.ShapeId is {} sa && ids.Contains(sa);
            var retainEnd = c.End.ShapeId is {} sb && ids.Contains(sb);
            if (preserveDetachedRoutes && !retainStart && !retainEnd)
                DetachConnectorRoute(c);
            else
            {
                if (!retainStart) c.Start = new(){X=a.X,Y=a.Y};
                if (!retainEnd) c.End = new(){X=b.X,Y=b.Y};
            }
            copy.Connectors.Add(c);
        }
        return copy;
    }
    public void ChangeShapeKind(string id, string kind)
    {
        var shape = Document.Shapes.FirstOrDefault(s => s.Id == id);
        if (shape is null || shape.Kind == kind || DiagramShapeLibrary.Find(shape.Kind) is null ||
            DiagramShapeLibrary.Find(kind) is null) return;

        foreach (var connector in Document.Connectors)
            DiagramConnectorGeometry.DetachFromShape(Document, connector, shape.Id);

        shape.Kind = kind;
        if (DiagramStructure.IsContainer(shape))
        {
            if (kind == "container")
                foreach (var child in Document.Shapes.Where(s => s.ParentId == id))
                    child.LaneIndex = 0;
            NormalizeStructureGrid(shape);
        }
        else
        {
            shape.Collapsed = false;
            foreach (var child in Document.Shapes.Where(s => s.ParentId == id))
            {
                child.ParentId = shape.ParentId;
                child.LaneIndex = shape.LaneIndex;
            }
        }
        Commit();
        NotifySelection();
    }

    public void DeleteIds(IEnumerable<string> ids)
    {
        var set=DiagramStructure.Closure(Document,ids).Select(s=>s.Id).Concat(ids).ToHashSet();DetachDeletedShapes(set);
        var removed=Document.Shapes.RemoveAll(s=>set.Contains(s.Id))+Document.Connectors.RemoveAll(c=>set.Contains(c.Id));
        if(removed==0)return;
        _selected.ExceptWith(set);Commit();NotifySelection();
    }
    private string? _lastPaste;
    private int _pasteCount;
    public void PasteContents(string json)
    {
        if(json.Length>80_000_000) throw new FormatException("クリップボードの図形データが大きすぎます。");
        var source=DiagramDocument.FromJson(json);
        if(source.Shapes.Count==0 && source.Connectors.Count==0) return;
        if(Document.Shapes.Count+source.Shapes.Count>1000 || Document.Connectors.Count+source.Connectors.Count>1000) throw new InvalidOperationException("図形は1000個まで配置できます。");
        _pasteCount=json==_lastPaste ? _pasteCount%20+1 : 1; _lastPaste=json;
        var dx=24*_pasteCount;var dy=dx;
        InsertContents(source, dx, dy);
        Commit(); NotifySelection();
    }
    private void InsertContents(DiagramDocument source, double dx, double dy)
    {
        source.ReassignIds();
        foreach(var asset in source.Assets)Document.Assets[asset.Key]=asset.Value;
        _selected.Clear();
        foreach(var shape in source.Shapes)
        {
            shape.X=Math.Clamp(shape.X+dx,-100000,100000);shape.Y=Math.Clamp(shape.Y+dy,-100000,100000);
            Document.Shapes.Add(shape);_selected.Add(shape.Id);
        }
        foreach(var c in source.Connectors)
        {
            if(c.Start.ShapeId is null){c.Start.X=Math.Clamp(c.Start.X+dx,-110000,110000);c.Start.Y=Math.Clamp(c.Start.Y+dy,-110000,110000);}
            if(c.End.ShapeId is null){c.End.X=Math.Clamp(c.End.X+dx,-110000,110000);c.End.Y=Math.Clamp(c.End.Y+dy,-110000,110000);}
            foreach(var p in c.Waypoints){p.X=Math.Clamp(p.X+dx,-110000,110000);p.Y=Math.Clamp(p.Y+dy,-110000,110000);}
            Document.Connectors.Add(c);_selected.Add(c.Id);
        }
    }
    public void Align(string mode)
    {
        var shapes=SelectedShapes;
        if(shapes.Count<2) return;
        var bounds=Union(shapes);
        var positions=shapes.ToDictionary(s=>s.Id,s=>DiagramRenderer.VisualBounds(s));
        EditSelected(s=>
        {
            var r=positions[s.Id];
            s.X+=mode switch { "left"=>bounds.Left-r.Left,"center-x"=>bounds.Center.X-r.Center.X,"right"=>bounds.Right-r.Right,_=>0 };
            s.Y+=mode switch { "top"=>bounds.Top-r.Top,"center-y"=>bounds.Center.Y-r.Center.Y,"bottom"=>bounds.Bottom-r.Bottom,_=>0 };
            s.X=Math.Clamp(s.X,-100000,100000);s.Y=Math.Clamp(s.Y,-100000,100000);
        });
    }
    public void Distribute(bool horizontal)
    {
        if(SelectedShapes.Count<3) return;
        var sorted=SelectedShapes.OrderBy(s=>horizontal ? DiagramRenderer.VisualBounds(s).Left : DiagramRenderer.VisualBounds(s).Top).ToArray();
        var boxes=sorted.Select(DiagramRenderer.VisualBounds).ToArray();
        var start=horizontal ? boxes[0].Left : boxes[0].Top;
        var end=horizontal ? boxes[^1].Right : boxes[^1].Bottom;
        var gap=(end-start-boxes.Sum(r=>horizontal ? r.Width : r.Height))/(sorted.Length-1);
        var targets=new Dictionary<string,double>();
        for(var i=0;i<sorted.Length;i++) { targets[sorted[i].Id]=start;start+=(horizontal ? boxes[i].Width : boxes[i].Height)+gap; }
        EditSelected(s=> { var r=DiagramRenderer.VisualBounds(s); if(horizontal)s.X=Math.Clamp(s.X+targets[s.Id]-r.Left,-100000,100000);else s.Y=Math.Clamp(s.Y+targets[s.Id]-r.Top,-100000,100000); });
    }
    public void Reorder(string mode)
    {
        if(_selected.Count==0)return;
        void Order<T>(List<T> list,Func<T,string> id)
        {
            if(mode is "front" or "back")
            {
                var chosen=list.Where(s=>_selected.Contains(id(s))).ToList();
                list.RemoveAll(s=>_selected.Contains(id(s)));
                if(mode=="front")list.AddRange(chosen);else list.InsertRange(0,chosen);
            }
            else if(mode=="forward")
            {
                for(var i=list.Count-2;i>=0;i--)if(_selected.Contains(id(list[i])) && !_selected.Contains(id(list[i+1]))) (list[i],list[i+1])=(list[i+1],list[i]);
            }
            else if(mode=="backward")
            {
                for(var i=1;i<list.Count;i++)if(_selected.Contains(id(list[i])) && !_selected.Contains(id(list[i-1]))) (list[i],list[i-1])=(list[i-1],list[i]);
            }
        }
        Order(Document.Shapes,s=>s.Id);Order(Document.Connectors,c=>c.Id);
        Commit(); NotifySelection();
    }
    private Point SnapPoint(Point p,bool bypass,bool gridOnly=false)
    {
        _guideX=_guideY=null;
        if(bypass) return p;
        var x=GridSnap ? Math.Round(p.X/GridSpacing)*GridSpacing : p.X;
        var y=GridSnap ? Math.Round(p.Y/GridSpacing)*GridSpacing : p.Y;
        if(ShapeSnap && !gridOnly)
        {
            var others=Document.Shapes.Where(s=>!_selected.Contains(s.Id)).Select(DiagramRenderer.VisualBounds).ToArray();
            var xs=others.SelectMany(r=>new[]{r.Left,r.Center.X,r.Right});
            var ys=others.SelectMany(r=>new[]{r.Top,r.Center.Y,r.Bottom});
            var nearestX=xs.OrderBy(v=>Math.Abs(v-p.X)).Select(v=>(double?)v).FirstOrDefault();
            var nearestY=ys.OrderBy(v=>Math.Abs(v-p.Y)).Select(v=>(double?)v).FirstOrDefault();
            if(nearestX is {} nx && Math.Abs(nx-p.X)<=6/Zoom) {x=nx;_guideX=nx;}
            if(nearestY is {} ny && Math.Abs(ny-p.Y)<=6/Zoom) {y=ny;_guideY=ny;}
        }
        return new(x,y);
    }
    private Vector SnapMove(Vector delta,bool bypass)
    {
        _guideX=_guideY=null;
        var structure=_before.FirstOrDefault(s=>DiagramStructure.IsContainer(s) && Math.Abs(s.Rotation%90)<1e-8);
        if(structure is not null)
        {
            var anchor=DiagramRenderer.VisualBounds(structure).TopLeft;
            return new Vector(DiagramStructure.SnapGrid(anchor.X+delta.X)-anchor.X,
                DiagramStructure.SnapGrid(anchor.Y+delta.Y)-anchor.Y);
        }
        if(bypass || _before.Count==0) return delta;
        var r=Union(_before).Translate(delta);
        var snapped=SnapPoint(r.TopLeft,false);
        var dx=snapped.X-r.Left;var dy=snapped.Y-r.Top;
        // Other shapes can match any edge or center of the moving selection.
        if(ShapeSnap)
        {
            var boxes=Document.Shapes.Where(s=>!_selected.Contains(s.Id)).Select(DiagramRenderer.VisualBounds).ToArray();
            (double Delta,double Guide)? Best(IEnumerable<double> moving,IEnumerable<double> targets) =>
                moving.SelectMany(a=>targets.Select(b=>(Delta:b-a,Guide:b))).Where(p=>Math.Abs(p.Delta)<=6/Zoom)
                .OrderBy(p=>Math.Abs(p.Delta)).Select(p=>((double,double)?)p).FirstOrDefault();
            var bx=Best(new[]{r.Left,r.Center.X,r.Right},boxes.SelectMany(b=>new[]{b.Left,b.Center.X,b.Right}));
            var by=Best(new[]{r.Top,r.Center.Y,r.Bottom},boxes.SelectMany(b=>new[]{b.Top,b.Center.Y,b.Bottom}));
            if(bx is {} ax){dx=ax.Delta;_guideX=ax.Guide;}if(by is {} ay){dy=ay.Delta;_guideY=ay.Guide;}
        }
        return delta+new Vector(dx,dy);
    }
}
