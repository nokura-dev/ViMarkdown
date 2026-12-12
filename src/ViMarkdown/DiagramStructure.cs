using Avalonia;

namespace ViMarkdown;

public static class DiagramStructure
{
    public const double Grid = 20;
    public const double HeaderHeight = 40;
    public const double HeaderWidth = 60;
    public const double ContentPadding = 20;
    public const double MaxGridSize = 8180; // Largest grid multiple within the document's 8192 limit.
    public static double FloorGrid(double value) => Math.Floor(value / Grid + 1e-9) * Grid;
    public static double CeilGrid(double value) => Math.Ceiling(value / Grid - 1e-9) * Grid;
    public static double SnapGrid(double value) => Math.Round(value / Grid) * Grid;

    // Quantize cumulative boundaries rather than independently rounding each lane.
    // This keeps the total exact and distributes indivisible grid cells between lanes.
    public static List<double> GridLaneSizes(double total, int count, IReadOnlyList<double> previous)
    {
        var units = Math.Max(count, (int)Math.Round(total / Grid));
        var weights = previous.Count == count ? previous.ToArray() : Enumerable.Repeat(1d, count).ToArray();
        var sum = weights.Sum();
        var result = new List<double>();
        var boundary = 0; var accumulated = 0d;
        for (var i = 0; i < count - 1; i++)
        {
            accumulated += weights[i];
            var next = Math.Clamp((int)Math.Round(units * accumulated / sum), boundary + 1, units - (count - i - 1));
            result.Add((next - boundary) * Grid); boundary = next;
        }
        result.Add((units - boundary) * Grid);
        return result;
    }

    public static bool IsContainer(DiagramRectangle s)=>s.Kind is "container" or "horizontal-lanes" or "vertical-lanes";
    internal static Func<string, DiagramRectangle?> IndexShapes(DiagramDocument document)
    {
        // Keep the index local to an operation because the editor mutates the document.
        var shapes = new Dictionary<string, DiagramRectangle>(document.Shapes.Count, StringComparer.Ordinal);
        foreach (var shape in document.Shapes) shapes.TryAdd(shape.Id, shape);
        return id => shapes.GetValueOrDefault(id);
    }

    public static IEnumerable<string> Ancestors(DiagramDocument document, DiagramRectangle shape)
        => Ancestors(shape, id => document.Shapes.FirstOrDefault(s => s.Id == id));

    internal static IEnumerable<string> Ancestors(DiagramRectangle shape, Func<string, DiagramRectangle?> findShape)
    {
        if (shape.ParentId is null && shape.GroupId is null) yield break;
        var pending = new Stack<string>();
        var seen = new HashSet<string>();
        void PushParents(DiagramRectangle item)
        {
            if (item.ParentId is { } parent) pending.Push(parent);
            if (item.GroupId is { } group) pending.Push(group);
        }
        PushParents(shape);
        while (pending.Count > 0)
        {
            var id = pending.Pop();
            if (!seen.Add(id)) continue;
            yield return id;
            if (findShape(id) is { } parent) PushParents(parent);
        }
    }
    public static List<DiagramRectangle> Closure(DiagramDocument d,IEnumerable<string> roots)
    {
        var ids = roots.ToHashSet();
        var findShape = IndexShapes(d);
        return d.Shapes.Where(s => ids.Contains(s.Id) || Ancestors(s, findShape).Any(ids.Contains)).ToList();
    }
    public static bool Visible(DiagramDocument document, DiagramRectangle shape)
        => Visible(shape, id => document.Shapes.FirstOrDefault(s => s.Id == id));

    internal static bool Visible(DiagramRectangle shape, Func<string, DiagramRectangle?> findShape)
        => !Ancestors(shape, findShape).Any(id => findShape(id)?.Collapsed == true);

    public static DiagramRectangle? Representative(DiagramDocument document, string? id)
        => Representative(id, key => document.Shapes.FirstOrDefault(s => s.Id == key));

    internal static DiagramRectangle? Representative(string? id, Func<string, DiagramRectangle?> findShape)
    {
        if (id is null || findShape(id) is not { } shape) return null;
        var representative = shape;
        foreach (var ancestor in Ancestors(shape, findShape))
        {
            var parent = findShape(ancestor) ?? throw new InvalidOperationException("図面の親図形が見つかりません。");
            if (parent.Collapsed) representative = parent;
        }
        return representative;
    }
    public static bool Visible(DiagramDocument document, DiagramConnector connector)
        => Visible(connector, id => document.Shapes.FirstOrDefault(s => s.Id == id));

    internal static bool Visible(DiagramConnector connector, Func<string, DiagramRectangle?> findShape)
    {
        var start = Representative(connector.Start.ShapeId, findShape);
        var end = Representative(connector.End.ShapeId, findShape);
        return Visible(connector, start, end);
    }

    internal static bool Visible(DiagramConnector connector, DiagramRectangle? start, DiagramRectangle? end)
        => connector.Start.ShapeId == connector.End.ShapeId || start is null || start.Id != end?.Id;
    public static Rect DisplayBounds(DiagramRectangle s)=>new(s.X,s.Y,s.Width,s.Collapsed ? Math.Min(HeaderHeight,s.Height) : s.Height);
    public static double[] LaneExtents(DiagramRectangle s)
    {
        var count=Math.Max(1,s.LaneTitles.Count);var total=s.Kind=="horizontal-lanes" ? s.Height : s.Width;
        if(s.LaneSizes.Count!=count)return Enumerable.Repeat(total/count,count).ToArray();
        var sum=s.LaneSizes.Sum();return s.LaneSizes.Select(size=>size/sum*total).ToArray();
    }
    public static Rect LaneFrame(DiagramRectangle s,int index)
    {
        var sizes=LaneExtents(s);var offset=sizes.Take(index).Sum();
        return s.Kind=="horizontal-lanes" ? new Rect(s.X,s.Y+offset,s.Width,sizes[index]) : new Rect(s.X+offset,s.Y,sizes[index],s.Height);
    }
    public static bool Validate(DiagramDocument d)
    {
        if(d.Shapes.Any(s=>s.LaneTitles is null))return false;
        var findShape = IndexShapes(d);
        foreach(var s in d.Shapes)
        {
            if(s.Collapsed && !IsContainer(s))return false;
            if(s.LaneSizes is null || s.LaneSizes.Count!=0 && s.LaneSizes.Count!=s.LaneTitles.Count || s.LaneSizes.Any(v=>!double.IsFinite(v) || v<=0 || v>8192))return false;
            if(s.LaneTitles.Count>20)return false;
            if(s.ParentId is {} parent && (findShape(parent) is not {} p || !IsContainer(p) || s.LaneIndex<0 || s.LaneIndex>=(p.Kind=="container" ? 1 : Math.Max(1,p.LaneTitles.Count))))return false;
            if(s.GroupId is {} group && findShape(group)?.Kind!="group")return false;
            var ancestorCount = 0;
            foreach (var ancestor in Ancestors(s, findShape))
                if (ancestor == s.Id || ++ancestorCount > 16) return false;
            if(s.AssetId is {} image && (s.Kind!="image" || !d.Assets.ContainsKey(image)))return false;
            if(s.Kind=="image" && s.AssetId is null)return false;
            if(s.Kind is "horizontal-lanes" or "vertical-lanes" && (s.LaneTitles.Count<1 || s.LaneTitles.Count>20))return false;
            if(s.LaneTitles is null || s.LaneTitles.Any(x=>x is null || x.Length>1000))return false;
        }
        return true;
    }
}
