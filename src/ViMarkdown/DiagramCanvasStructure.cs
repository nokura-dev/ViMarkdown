using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ViMarkdown;

internal sealed partial class DiagramCanvas
{
    private static Point StructureGridOrigin(DiagramRectangle shape)
    {
        // At quarter turns, the inverse world-grid origin preserves the grid phase
        // even when the local rectangle starts at a half-cell coordinate.
        return Math.Abs(shape.Rotation % 90) < 1e-8
            ? DiagramRenderer.ShapeTransform(shape).Invert().Transform(new Point())
            : new Point(shape.X,shape.Y);
    }
    private static Rect StructureGridEnvelope(DiagramRectangle shape,Rect rect)
    {
        var origin=StructureGridOrigin(shape);
        var left=origin.X+DiagramStructure.FloorGrid(rect.Left-origin.X);
        var top=origin.Y+DiagramStructure.FloorGrid(rect.Top-origin.Y);
        var right=origin.X+DiagramStructure.CeilGrid(rect.Right-origin.X);
        var bottom=origin.Y+DiagramStructure.CeilGrid(rect.Bottom-origin.Y);
        return new Rect(left,top,right-left,bottom-top);
    }
    private static Rect StructureChildBounds(DiagramRectangle parent,DiagramRectangle child) =>
        DiagramStructure.DisplayBounds(child).TransformToAABB(
            DiagramRenderer.ShapeTransform(child)*DiagramRenderer.ShapeTransform(parent).Invert());
    private static bool ApplyStructureBounds(DiagramRectangle shape,Rect localBounds)
    {
        if(localBounds.Width>DiagramStructure.MaxGridSize || localBounds.Height>DiagramStructure.MaxGridSize)return false;
        var displayHeight=shape.Collapsed ? Math.Min(DiagramStructure.HeaderHeight,localBounds.Height) : localBounds.Height;
        var center=DiagramRenderer.ShapeTransform(shape).Transform(new Point(localBounds.X+localBounds.Width/2,localBounds.Y+displayHeight/2));
        var x=center.X-localBounds.Width/2;var y=center.Y-displayHeight/2;
        if(Math.Abs(x)>100000 || Math.Abs(y)>100000)return false;
        var changed=Math.Abs(shape.X-x)>1e-7 || Math.Abs(shape.Y-y)>1e-7 ||
            Math.Abs(shape.Width-localBounds.Width)>1e-7 || Math.Abs(shape.Height-localBounds.Height)>1e-7;
        if(changed){shape.X=x;shape.Y=y;shape.Width=localBounds.Width;shape.Height=localBounds.Height;}
        return changed;
    }
    private bool NormalizeStructureGrid(DiagramRectangle shape)
    {
        var count=shape.Kind=="container" ? 1 : Math.Max(1,shape.LaneTitles.Count);
        var minimumWidth=shape.Kind=="vertical-lanes" ? count*DiagramStructure.Grid :
            shape.Kind=="horizontal-lanes" ? DiagramStructure.HeaderWidth+DiagramStructure.Grid : DiagramStructure.Grid;
        var minimumHeight=shape.Kind=="horizontal-lanes" ? count*DiagramStructure.Grid : DiagramStructure.HeaderHeight+DiagramStructure.Grid;
        var width=Math.Clamp(DiagramStructure.CeilGrid(shape.Width),minimumWidth,DiagramStructure.MaxGridSize);
        var height=Math.Clamp(DiagramStructure.CeilGrid(shape.Height),minimumHeight,DiagramStructure.MaxGridSize);
        var origin=StructureGridOrigin(shape);
        var envelope=new Rect(origin.X+DiagramStructure.SnapGrid(shape.X-origin.X),
            origin.Y+DiagramStructure.SnapGrid(shape.Y-origin.Y),width,height);
        var changed=ApplyStructureBounds(shape,envelope);
        if(shape.Kind is "horizontal-lanes" or "vertical-lanes")
        {
            var sizes=DiagramStructure.GridLaneSizes(shape.Kind=="horizontal-lanes" ? shape.Height : shape.Width,count,shape.LaneSizes);
            if(!sizes.SequenceEqual(shape.LaneSizes)){shape.LaneSizes=sizes;changed=true;}
        }
        return changed;
    }

    private string? _resizeRootId;
    private List<DiagramConnector> _structureRoutesBefore=[];
    private List<DiagramConnector> MovementConnectors()
    {
        var ids=EffectiveIds();return Document.Connectors.Where(c=>_selected.Contains(c.Id) || c.Start.ShapeId is {} a && c.End.ShapeId is {} b && ids.Contains(a) && ids.Contains(b)).Select(CloneConnector).ToList();
    }
    private HashSet<string> EffectiveIds()=>DiagramStructure.Closure(Document,_selected).Select(s=>s.Id).Concat(_selected).ToHashSet();
    private IReadOnlyList<DiagramRectangle> OperationShapes=>DiagramStructure.Closure(Document,_selected);
    public event Action<string>? OperationRejected;
    private bool HasCrossLaneSelection()
    {
        var moving=EffectiveIds();var boundaries=new HashSet<(string Parent,int Lane)>();
        foreach(var shape in OperationShapes)
        {
            var member=shape;var seen=new HashSet<string>();
            while(seen.Add(member.Id))
            {
                if(member.ParentId is {} parentId)
                {
                    // The selected owner moves as a whole; its own external membership is checked separately.
                    if(moving.Contains(parentId))break;
                    var parent=Document.Shapes.FirstOrDefault(s=>s.Id==parentId);
                    if(parent is not null && DiagramStructure.IsContainer(parent))
                    {
                        boundaries.Add((parentId,parent.Kind=="container" ? 0 : member.LaneIndex));
                        if(boundaries.Count>1)return true;
                    }
                    break;
                }
                if(member.GroupId is not {} group || Document.Shapes.FirstOrDefault(s=>s.Id==group) is not {} owner)break;
                member=owner;
            }
        }
        return false;
    }
    private bool RejectCrossLaneMove()
    {
        if(!HasCrossLaneSelection())return false;
        OperationRejected?.Invoke("異なるレーン・スイムレーン・コンテナに属する図形はまとめて移動できません");return true;
    }
    public void GroupSelected()
    {
        var roots=SelectedShapes.Where(s=>!DiagramStructure.Ancestors(Document,s).Any(_selected.Contains)).ToArray();
        if(roots.Length<2 || Document.Shapes.Count>=1000)return;
        var bounds=Union(roots);if(bounds.Width>8192 || bounds.Height>8192)return;var parent=roots.Select(s=>s.ParentId).Distinct().Count()==1 ? roots[0].ParentId : null;
        var group=new DiagramRectangle{Kind="group",X=bounds.X,Y=bounds.Y,Width=Math.Max(16,bounds.Width),Height=Math.Max(16,bounds.Height),Text="グループ",ParentId=parent,GroupId=roots.Select(s=>s.GroupId).Distinct().Count()==1 ? roots[0].GroupId : null,LaneIndex=roots[0].LaneIndex};
        foreach(var s in roots){s.GroupId=group.Id;s.ParentId=null;}
        Document.Shapes.Add(group);_selected.Clear();_selected.Add(group.Id);Commit();NotifySelection();
    }
    public void UngroupSelected()
    {
        var groups=SelectedShapes.Where(s=>s.Kind=="group").ToArray();if(groups.Length==0)return;
        foreach(var g in groups)
        {
            foreach(var s in Document.Shapes.Where(s=>s.GroupId==g.Id)){s.GroupId=g.GroupId;s.ParentId ??= g.ParentId;_selected.Add(s.Id);}
            DetachDeletedShapes(new HashSet<string>{g.Id});Document.Shapes.Remove(g);_selected.Remove(g.Id);
        }
        Commit();NotifySelection();
    }
    private DiagramRectangle SelectionTarget(DiagramRectangle hit,bool internalEdit)
    {
        if(internalEdit)return hit;
        while(hit.GroupId is {} group && Document.Shapes.FirstOrDefault(s=>s.Id==group) is {} parent)hit=parent;
        return hit;
    }
    public void AssignContainer(string? id,int lane=0)
    {
        var parent=Document.Shapes.FirstOrDefault(s=>s.Id==id);
        if(id is not null && (parent is null || !DiagramStructure.IsContainer(parent)))return;
        var roots=SelectedShapes.Select(s=>SelectionTarget(s,false)).DistinctBy(s=>s.Id).Where(s=>!DiagramStructure.Ancestors(Document,s).Any(_selected.Contains)).ToArray();
        if(roots.Any(s=>s.Id==id || parent is not null && DiagramStructure.Ancestors(Document,parent).Contains(s.Id))){NotifySelection();return;}
        if(parent is not null)NormalizeStructureGrid(parent);
        foreach(var s in roots)
        {
            s.ParentId=id;s.LaneIndex=parent is null ? 0 : Math.Clamp(lane,0,parent.Kind=="container" ? 0 : Math.Max(0,parent.LaneTitles.Count-1));
            if(parent is not null)
            {
                var region=LaneBounds(parent,s.LaneIndex);
                var target=DiagramRenderer.ShapeTransform(parent).Transform(region.TopLeft+new Vector(DiagramStructure.ContentPadding,DiagramStructure.ContentPadding));
                var dx=DiagramStructure.SnapGrid(target.X)-s.X;var dy=DiagramStructure.SnapGrid(target.Y)-s.Y;
                foreach(var child in DiagramStructure.Closure(Document,new[]{s.Id})){child.X=Math.Clamp(child.X+dx,-100000,100000);child.Y=Math.Clamp(child.Y+dy,-100000,100000);}
            }
        }
        Commit();NotifySelection();
    }
    public static Rect LaneBounds(DiagramRectangle s,int index)
    {
        var rect=DiagramRenderer.ShapeBounds(s);
        if(s.Kind=="horizontal-lanes"){var frame=DiagramStructure.LaneFrame(s,index);return new(frame.X+DiagramStructure.HeaderWidth,frame.Y,Math.Max(0,frame.Width-DiagramStructure.HeaderWidth),frame.Height);}
        if(s.Kind=="vertical-lanes"){var frame=DiagramStructure.LaneFrame(s,index);return new(frame.X,frame.Y+DiagramStructure.HeaderHeight,frame.Width,Math.Max(0,frame.Height-DiagramStructure.HeaderHeight));}
        return new(rect.X,rect.Y+DiagramStructure.HeaderHeight,rect.Width,Math.Max(DiagramStructure.Grid,rect.Height-DiagramStructure.HeaderHeight));
    }
    public void SetLaneCount(int count)
    {
        if(Selected is not {} s || s.Kind is not ("horizontal-lanes" or "vertical-lanes"))return;
        count=Math.Clamp(count,1,20);
        var sizes=DiagramStructure.LaneExtents(s);
        s.LaneSizes=sizes.Take(count).Concat(Enumerable.Repeat(sizes.Average(),Math.Max(0,count-sizes.Length))).ToList();
        while(s.LaneTitles.Count<count)s.LaneTitles.Add($"レーン{s.LaneTitles.Count+1}");
        if(s.LaneTitles.Count>count)s.LaneTitles.RemoveRange(count,s.LaneTitles.Count-count);
        foreach(var child in Document.Shapes.Where(c=>c.ParentId==s.Id))child.LaneIndex=Math.Min(child.LaneIndex,count-1);
        NormalizeStructureGrid(s);
        Commit();NotifySelection();
    }
    public void SetLaneTitle(int index,string text)
    {
        if(Selected is not {} s || index<0 || index>=s.LaneTitles.Count || text.Length>1000)return;
        s.LaneTitles[index]=text;Commit();
    }
    public void PasteImage(Bitmap bitmap)
    {
        if (Document.Shapes.Count >= 1000)
            throw new InvalidOperationException("図面内の図形数が上限に達しています。");

        const int maxWidth = 1280;
        const int maxHeight = 8192;
        var size = bitmap.PixelSize;
        var scale = Math.Min((double)maxWidth / size.Width, (double)maxHeight / size.Height);
        using var resized = scale < 1
            ? bitmap.CreateScaledBitmap(new PixelSize(
                Math.Max(1, (int)Math.Round(size.Width * scale)),
                Math.Max(1, (int)Math.Round(size.Height * scale))), BitmapInterpolationMode.HighQuality)
            : null;
        using var stream = new MemoryStream();
        (resized ?? bitmap).Save(stream);
        AddImage(stream.ToArray(), "image/png", maxWidth);
    }

    public void AddImage(byte[] bytes,string mime) => AddImage(bytes, mime, 320);

    private void AddImage(byte[] bytes,string mime,int maxDisplayWidth)
    {
        if(Document.Shapes.Count>=1000)return;
        var asset=DiagramAsset.Read(bytes,mime);var id=asset.Id();
        if(!Document.Assets.ContainsKey(id) && Document.Assets.Values.Sum(a=>(long)a.Data.Length)+asset.Data.Length>64_000_000)throw new InvalidOperationException("図面内の画像データが上限を超えます。");
        Document.Assets[id]=asset;
        var size=asset.Bitmap.PixelSize;var width=Math.Min(maxDisplayWidth,size.Width);var height=Math.Max(16,width*(double)size.Height/size.Width);
        var p=ToWorld(new Point(80,100));var s=new DiagramRectangle{Kind="image",AssetId=id,X=Math.Clamp(p.X,-100000,100000),Y=Math.Clamp(p.Y,-100000,100000),Width=Math.Max(16,width),Height=Math.Min(8192,height),Text=""};
        Document.Shapes.Add(s);_selected.Clear();_selected.Add(s.Id);Commit();NotifySelection();
    }
    private static void TransformChildren(DiagramRectangle before,DiagramRectangle after,IEnumerable<DiagramRectangle> snapshots,DiagramDocument document,bool resizeOnly=false,IReadOnlyList<DiagramConnector>? routes=null)
    {
        var group=before.Kind=="group";
        var sx=group ? after.Width/before.Width : 1;var sy=group ? after.Height/before.Height : 1;
        var angle=after.Rotation-before.Rotation;var flipX=before.FlipHorizontal!=after.FlipHorizontal;var flipY=before.FlipVertical!=after.FlipVertical;
        var oldCenter=new Point(before.X+before.Width/2,before.Y+before.Height/2);
        var newCenter=new Point(after.X+after.Width/2,after.Y+after.Height/2);
        if(resizeOnly && !group)return;
        var source=snapshots.ToArray();var ids=source.Select(s=>s.Id).ToHashSet();
        routes ??= document.Connectors.Select(CloneConnector).ToArray();
        Point Transform(Point center)
        {
            if(group || angle!=0 || flipX || flipY)
            {
                var relative=center-oldCenter;
                var matrix=Matrix.CreateScale(sx*(flipX ? -1 : 1),sy*(flipY ? -1 : 1))*Matrix.CreateRotation(angle*Math.PI/180);
                return newCenter+matrix.Transform(relative);
            }
            return center+new Point(after.X-before.X,after.Y-before.Y);
        }
        foreach(var old in source.Where(s=>s.Id!=before.Id))
        {
            if(document.Shapes.FirstOrDefault(s=>s.Id==old.Id) is not {} s)continue;
            var center=new Point(old.X+old.Width/2,old.Y+old.Height/2);
            Point target;
            if(group || angle!=0 || flipX || flipY)
            {
                var relative=center-oldCenter;
                var matrix=Matrix.CreateScale(sx*(flipX ? -1 : 1),sy*(flipY ? -1 : 1))*Matrix.CreateRotation(angle*Math.PI/180);
                target=newCenter+matrix.Transform(relative);
            }
            else target=center+new Point(after.X-before.X,after.Y-before.Y);
            s.Width=Math.Clamp(old.Width*sx,16,8192);s.Height=Math.Clamp(old.Height*sy,16,8192);
            s.X=Math.Clamp(target.X-s.Width/2,-100000,100000);s.Y=Math.Clamp(target.Y-s.Height/2,-100000,100000);
            s.Rotation=(old.Rotation+angle)%360;s.FlipHorizontal=old.FlipHorizontal!=flipX;s.FlipVertical=old.FlipVertical!=flipY;
        }
            foreach(var old in routes.Where(c=>c.Start.ShapeId is {} a && c.End.ShapeId is {} b && ids.Contains(a) && ids.Contains(b)))
        {
            if(document.Connectors.FirstOrDefault(c=>c.Id==old.Id) is not {} c)continue;
            c.Waypoints=old.Waypoints.Select(p=>DiagramConnectorGeometry.Data(ClampPoint(Transform(new Point(p.X,p.Y))))).ToList();
        }
    }
    private void ConstrainLaneResize(DiagramRectangle before,DiagramRectangle after,IReadOnlyList<DiagramRectangle> snapshots)
    {
        if(before.Kind is not ("horizontal-lanes" or "vertical-lanes") || !after.AutoExpand)return;
        var horizontal=before.Kind=="horizontal-lanes";var count=before.LaneTitles.Count;
        var origin=StructureGridOrigin(before);
        var laneOrigin=horizontal ? origin.Y : origin.X;
        double Floor(double value)=>laneOrigin+DiagramStructure.FloorGrid(value-laneOrigin);
        double Ceil(double value)=>laneOrigin+DiagramStructure.CeilGrid(value-laneOrigin);
        double Snap(double value)=>laneOrigin+DiagramStructure.SnapGrid(value-laneOrigin);
        var matrix=DiagramRenderer.ShapeTransform(before);var inverse=matrix.Invert();
        var center=inverse.Transform(DiagramRenderer.ShapeBounds(after).Center);
        var requested=new Rect(center.X-after.Width/2,center.Y-after.Height/2,after.Width,after.Height);
        var members=snapshots.Where(s=>s.ParentId==before.Id).ToArray();
        var bounds=members.Select(s=>DiagramStructure.DisplayBounds(s).TransformToAABB(DiagramRenderer.ShapeTransform(s)*inverse)).ToArray();
        var lower=Enumerable.Repeat(double.NegativeInfinity,count+1).ToArray();
        var upper=Enumerable.Repeat(double.PositiveInfinity,count+1).ToArray();
        for(var i=0;i<count;i++)
        {
            lower[i+1]=lower[i]+DiagramStructure.Grid;
            for(var j=0;j<members.Length;j++)if(members[j].LaneIndex==i)lower[i+1]=Math.Max(lower[i+1],(horizontal ? bounds[j].Bottom : bounds[j].Right)+DiagramStructure.ContentPadding);
        }
        for(var i=count-1;i>=0;i--)
        {
            upper[i]=upper[i+1]-DiagramStructure.Grid;
            for(var j=0;j<members.Length;j++)if(members[j].LaneIndex==i)upper[i]=Math.Min(upper[i],(horizontal ? bounds[j].Top : bounds[j].Left)-DiagramStructure.ContentPadding);
        }
        var start=Floor(Math.Min(horizontal ? requested.Top : requested.Left,upper[0]));
        var end=Ceil(Math.Max(horizontal ? requested.Bottom : requested.Right,lower[count]));end=Math.Max(end,start+DiagramStructure.Grid*count);
        var oldSizes=DiagramStructure.LaneExtents(before);var oldTotal=oldSizes.Sum();
        var boundaries=new double[count+1];boundaries[0]=start;boundaries[count]=end;
        var accumulated=0d;
        for(var i=1;i<count;i++)
        {
            accumulated+=oldSizes[i-1];
            var wanted=(horizontal ? requested.Top : requested.Left)+accumulated/oldTotal*(horizontal ? requested.Height : requested.Width);
            var lo=Ceil(Math.Max(lower[i],boundaries[i-1]+DiagramStructure.Grid));var hi=Floor(Math.Min(upper[i],end-DiagramStructure.Grid*(count-i)));
            if(lo>hi) {after.X=before.X;after.Y=before.Y;after.Width=before.Width;after.Height=before.Height;after.LaneSizes=before.LaneSizes.ToList();return;}
            boundaries[i]=Math.Clamp(Snap(wanted),lo,hi);
        }
        var left=requested.Left;var top=requested.Top;var right=requested.Right;var bottom=requested.Bottom;
        if(horizontal){top=start;bottom=end;}else{left=start;right=end;}
        if(bounds.Length>0)
        {
            if(horizontal){left=Math.Min(left,bounds.Min(b=>b.Left)-(DiagramStructure.HeaderWidth+DiagramStructure.ContentPadding));right=Math.Max(right,bounds.Max(b=>b.Right)+DiagramStructure.ContentPadding);}
            else{top=Math.Min(top,bounds.Min(b=>b.Top)-(DiagramStructure.HeaderHeight+DiagramStructure.ContentPadding));bottom=Math.Max(bottom,bounds.Max(b=>b.Bottom)+DiagramStructure.ContentPadding);}
        }
        left=origin.X+DiagramStructure.FloorGrid(left-origin.X);top=origin.Y+DiagramStructure.FloorGrid(top-origin.Y);
        right=origin.X+DiagramStructure.CeilGrid(right-origin.X);bottom=origin.Y+DiagramStructure.CeilGrid(bottom-origin.Y);
        var width=right-left;var height=bottom-top;
        if(width>DiagramStructure.MaxGridSize || height>DiagramStructure.MaxGridSize){after.X=before.X;after.Y=before.Y;after.Width=before.Width;after.Height=before.Height;after.LaneSizes=before.LaneSizes.ToList();return;}
        var worldCenter=matrix.Transform(new Point((left+right)/2,(top+bottom)/2));
        after.X=worldCenter.X-width/2;after.Y=worldCenter.Y-height/2;after.Width=width;after.Height=height;
        after.LaneSizes=Enumerable.Range(0,count).Select(i=>boundaries[i+1]-boundaries[i]).ToList();
    }
    private void RestoreResizeMembers(DiagramRectangle root)
    {
        if(root.Kind is not ("horizontal-lanes" or "vertical-lanes"))return;
        var ids=_before.Select(s=>s.Id).ToHashSet();
        foreach(var old in _before.Where(s=>s.Id!=root.Id))
            if(Document.Shapes.FirstOrDefault(s=>s.Id==old.Id) is {} s)
            {
                s.X=old.X;s.Y=old.Y;s.Width=old.Width;s.Height=old.Height;s.Rotation=old.Rotation;s.FlipHorizontal=old.FlipHorizontal;s.FlipVertical=old.FlipVertical;
                s.LaneSizes=old.LaneSizes.ToList();
            }
        foreach(var old in _structureRoutesBefore.Where(c=>c.Start.ShapeId is {} a && c.End.ShapeId is {} b && ids.Contains(a) && ids.Contains(b)))
            if(Document.Connectors.FirstOrDefault(c=>c.Id==old.Id) is {} c)c.Waypoints=old.Waypoints.Select(p=>new DiagramPoint{X=p.X,Y=p.Y}).ToList();
    }
    private bool ExpandLanes(DiagramRectangle parent,IReadOnlyList<DiagramRectangle> children)
    {
        var horizontal=parent.Kind=="horizontal-lanes";var count=parent.LaneTitles.Count;
        var transform=DiagramRenderer.ShapeTransform(parent);
        var origin=StructureGridOrigin(parent);var laneOrigin=horizontal ? origin.Y : origin.X;
        var frames=Enumerable.Range(0,count).Select(i=>DiagramStructure.LaneFrame(parent,i)).ToArray();
        var starts=frames.Select(r=>horizontal ? r.Top : r.Left).ToArray();
        var ends=frames.Select(r=>horizontal ? r.Bottom : r.Right).ToArray();
        var shifts=new double[count];
        var members=Enumerable.Range(0,count).Select(i=>children.Where(c=>c.ParentId==parent.Id && c.LaneIndex==i).ToArray()).ToArray();
        for(var i=0;i<count;i++)
            foreach(var child in members[i])
            {
                var b=StructureChildBounds(parent,child);
                starts[i]=Math.Min(starts[i],(horizontal ? b.Top : b.Left)-DiagramStructure.ContentPadding);
                ends[i]=Math.Max(ends[i],(horizontal ? b.Bottom : b.Right)+DiagramStructure.ContentPadding);
            }
        for(var i=0;i<count;i++)
        {
            starts[i]=laneOrigin+DiagramStructure.FloorGrid(starts[i]-laneOrigin);
            ends[i]=Math.Max(starts[i]+DiagramStructure.Grid,laneOrigin+DiagramStructure.CeilGrid(ends[i]-laneOrigin));
        }
        // Keep the edited lane in place and move neighboring lanes outward when needed.
        var active=Array.FindIndex(members,lane=>lane.Any(child=>_selected.Contains(child.Id) || DiagramStructure.Closure(Document,new[]{child.Id}).Any(s=>_selected.Contains(s.Id))));
        if(active<0)active=0;
        for(var i=active-1;i>=0;i--)
        {
            var shift=Math.Min(0,starts[i+1]-ends[i]);starts[i]+=shift;ends[i]+=shift;shifts[i]=shift;
            ends[i]=starts[i+1];
        }
        for(var i=active+1;i<count;i++)
        {
            var shift=Math.Max(0,ends[i-1]-starts[i]);starts[i]+=shift;ends[i]+=shift;shifts[i]=shift;
            starts[i]=ends[i-1];
        }
        var content=children.Select(child=>StructureChildBounds(parent,child)).Aggregate((a,b)=>a.Union(b));
        var old=DiagramRenderer.ShapeBounds(parent);
        starts[0]=laneOrigin+DiagramStructure.FloorGrid(Math.Min(starts[0],horizontal ? old.Top : old.Left)-laneOrigin);
        ends[^1]=laneOrigin+DiagramStructure.CeilGrid(Math.Max(ends[^1],horizontal ? old.Bottom : old.Right)-laneOrigin);
        var rect=horizontal
            ? new Rect(Math.Min(old.Left,content.Left-(DiagramStructure.HeaderWidth+DiagramStructure.ContentPadding)),starts[0],Math.Max(old.Right,content.Right+DiagramStructure.ContentPadding)-Math.Min(old.Left,content.Left-(DiagramStructure.HeaderWidth+DiagramStructure.ContentPadding)),ends[^1]-starts[0])
            : new Rect(starts[0],Math.Min(old.Top,content.Top-(DiagramStructure.HeaderHeight+DiagramStructure.ContentPadding)),ends[^1]-starts[0],Math.Max(old.Bottom,content.Bottom+DiagramStructure.ContentPadding)-Math.Min(old.Top,content.Top-(DiagramStructure.HeaderHeight+DiagramStructure.ContentPadding)));
        rect=StructureGridEnvelope(parent,rect);
        var displayHeight=parent.Collapsed ? Math.Min(DiagramStructure.HeaderHeight,rect.Height) : rect.Height;
        var proposedCenter=transform.Transform(new Point(rect.X+rect.Width/2,rect.Y+displayHeight/2));
        if(rect.Width>DiagramStructure.MaxGridSize || rect.Height>DiagramStructure.MaxGridSize ||
            Math.Abs(proposedCenter.X-rect.Width/2)>100000 || Math.Abs(proposedCenter.Y-displayHeight/2)>100000)return false;
        var sizes=Enumerable.Range(0,count).Select(i=>ends[i]-starts[i]).ToArray();
        var sizesChanged=!sizes.SequenceEqual(parent.LaneSizes);
        var changed=ApplyStructureBounds(parent,rect);
        if(!changed && !sizesChanged && shifts.All(v=>Math.Abs(v)<.000001))return false;
        parent.LaneSizes=sizes.ToList();
        for(var i=0;i<count;i++)
        {
            if(Math.Abs(shifts[i])<.000001)continue;
            var localShift=horizontal ? new Point(0,shifts[i]) : new Point(shifts[i],0);
            var worldShift=transform.Transform(localShift)-transform.Transform(new Point());
            var ids=DiagramStructure.Closure(Document,members[i].Select(s=>s.Id)).Select(s=>s.Id).ToHashSet();
            foreach(var child in Document.Shapes.Where(s=>ids.Contains(s.Id)))
            {
                child.X=Math.Clamp(child.X+worldShift.X,-100000,100000);
                child.Y=Math.Clamp(child.Y+worldShift.Y,-100000,100000);
            }
            foreach(var c in Document.Connectors.Where(c=>c.Start.ShapeId is {} a && c.End.ShapeId is {} b && ids.Contains(a) && ids.Contains(b)))
                foreach(var p in c.Waypoints){p.X=Math.Clamp(p.X+worldShift.X,-110000,110000);p.Y=Math.Clamp(p.Y+worldShift.Y,-110000,110000);}
        }
        return true;
    }
    private void NormalizeStructures()
    {
        foreach(var empty in Document.Shapes.Where(s=>s.Kind=="group" && !Document.Shapes.Any(c=>c.GroupId==s.Id)).ToArray())
        {
            DetachDeletedShapes(new HashSet<string>{empty.Id});Document.Shapes.Remove(empty);_selected.Remove(empty.Id);
        }
        foreach(var structure in Document.Shapes.Where(DiagramStructure.IsContainer))NormalizeStructureGrid(structure);
        // Child-first expansion; repeated passes handle mixed group/container nesting.
        for(var pass=0;pass<Math.Min(20,Document.Shapes.Count);pass++)
        {
            var changed=false;
            foreach(var parent in Document.Shapes.Where(s=>s.Kind=="group" || DiagramStructure.IsContainer(s)))
            {
                var children=Document.Shapes.Where(s=>s.GroupId==parent.Id || s.ParentId==parent.Id).ToArray();
                if(children.Length==0)continue;
                if(parent.Kind is "horizontal-lanes" or "vertical-lanes")
                {
                    if(parent.AutoExpand)changed |= ExpandLanes(parent,children);
                    continue;
                }
                if(parent.Kind=="container")
                {
                    if(parent.AutoExpand)
                    {
                        var members=children.Select(child=>StructureChildBounds(parent,child)).Aggregate((a,b)=>a.Union(b));
                        var required=new Rect(members.X-DiagramStructure.ContentPadding,members.Y-DiagramStructure.HeaderHeight-DiagramStructure.ContentPadding,
                            members.Width+2*DiagramStructure.ContentPadding,members.Height+DiagramStructure.HeaderHeight+2*DiagramStructure.ContentPadding);
                        changed |= ApplyStructureBounds(parent,StructureGridEnvelope(parent,DiagramRenderer.ShapeBounds(parent).Union(required)));
                    }
                    continue;
                }
                var content=children.Select(DiagramRenderer.VisualBounds).Aggregate((a,b)=>a.Union(b));
                var target=content;
                if(parent.Kind=="group")parent.Rotation=0;
                var x=Math.Clamp(target.X,-100000,100000);var y=Math.Clamp(target.Y,-100000,100000);var w=Math.Clamp(target.Width,16,8192);var h=Math.Clamp(target.Height,16,8192);
                if(parent.X!=x || parent.Y!=y || parent.Width!=w || parent.Height!=h){parent.X=x;parent.Y=y;parent.Width=w;parent.Height=h;changed=true;}
            }
            if(!changed)break;
        }
        foreach(var key in Document.Assets.Keys.Where(key=>!Document.Shapes.Any(s=>s.AssetId==key)).ToArray())Document.Assets.Remove(key);
    }
}
