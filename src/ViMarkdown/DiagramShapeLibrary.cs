using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ViMarkdown;

// Built-in geometry transcribed from the user's numbered, adopted designs.
public sealed class DiagramShapeDefinition(string kind, string name, string category, string svg,
    double initialWidth = 100, double initialHeight = 40)
{
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public string Category { get; } = category;
    public Size InitialSize { get; } = new(initialWidth, initialHeight);
    private List<(Geometry Geometry, Vector Offset)>? _parts;
    private Rect _bounds;
    public Size NaturalSize { get { Prepare(); return _bounds.Size; } }

    private void Prepare()
    {
        if (_parts is not null) return;
        var parts = new List<(Geometry, Vector)>();
        var root = XElement.Parse("<svg>" + svg + "</svg>");
        double Number(XElement e, string key) => double.Parse(e.Attribute(key)?.Value ?? "0", CultureInfo.InvariantCulture);
        void Visit(XElement element, Vector offset)
        {
            if (element.Name.LocalName == "g")
            {
                var transform = element.Attribute("transform")?.Value;
                if (transform is not null)
                {
                    var values = transform[10..^1].Split(',');
                    offset += new Vector(double.Parse(values[0], CultureInfo.InvariantCulture), double.Parse(values[1], CultureInfo.InvariantCulture));
                }
            }
            Geometry? geometry = element.Name.LocalName switch
            {
                "path" => Geometry.Parse(element.Attribute("d")!.Value),
                "rect" => new RectangleGeometry(new Rect(Number(element,"x"),Number(element,"y"),Number(element,"width"),Number(element,"height")),Number(element,"rx"),Number(element,"rx")),
                "ellipse" => new EllipseGeometry(new Rect(Number(element,"cx")-Number(element,"rx"),Number(element,"cy")-Number(element,"ry"),Number(element,"rx")*2,Number(element,"ry")*2)),
                _ => null
            };
            if (geometry is not null) parts.Add((geometry, offset));
            foreach (var child in element.Elements()) Visit(child, offset);
        }
        Visit(root, default);
        _bounds = parts.Count == 0 ? new Rect(0,0,200,100) : parts.Select(p => p.Item1.Bounds.Translate(p.Item2)).Aggregate((a,b) => a.Union(b));
        _parts = parts;
    }

    private bool Contains(Rect target, Point point)
    {
        var natural = new Point(
            _bounds.X + (point.X - target.X) * _bounds.Width / target.Width,
            _bounds.Y + (point.Y - target.Y) * _bounds.Height / target.Height);
        return _parts!.Any(part => part.Geometry.FillContains(natural - part.Offset));
    }

    internal Point OffsetBoundaryPoint(Rect target, DiagramPort port)
    {
        Prepare();
        if (Kind == "pc" && port.Side is "top" or "bottom")
        {
            // Use the monitor's center, and place the bottom ports on the open stand path.
            var top = port.Side == "top";
            var offset = (top ? 25 : 18) * Math.Sign(port.Fraction - .5);
            return new Point(
                target.Left + (83 + offset - _bounds.Left) * target.Width / _bounds.Width,
                target.Top + ((top ? 16 : 86) - _bounds.Top) * target.Height / _bounds.Height);
        }
        var x = target.Left + target.Width * port.Fraction;
        var y = target.Top + target.Height * port.Fraction;
        var (edge, inward) = port.Side switch
        {
            "top" => (new Point(x, target.Top), new Vector(0, target.Height)),
            "right" => (new Point(target.Right, y), new Vector(-target.Width, 0)),
            "bottom" => (new Point(x, target.Bottom), new Vector(0, -target.Height)),
            _ => (new Point(target.Left, y), new Vector(target.Width, 0))
        };
        if (_parts!.Count == 0 || Contains(target, edge))
            return edge;

        // Search from the requested side so separate components can supply the first boundary.
        const int steps = 64;
        for (var step = 1; step <= steps; step++)
        {
            var inside = (double)step / steps;
            if (!Contains(target, edge + inward * inside))
                continue;
            var outside = (double)(step - 1) / steps;
            for (var i = 0; i < 24; i++)
            {
                var middle = (outside + inside) / 2;
                if (Contains(target, edge + inward * middle))
                    inside = middle;
                else
                    outside = middle;
            }
            return edge + inward * inside;
        }
        return edge;
    }

    public Point BoundaryPoint(Rect target,Point toward)
    {
        Prepare();
        var center=target.Center;var vector=toward-center;
        if(vector.Magnitude()<.001)vector=new Point(1,0);
        vector/=vector.Magnitude();
        // Text has no outline; use its frame as a connection boundary.
        var limit=Math.Sqrt(target.Width*target.Width+target.Height*target.Height);
        double lo=0,hi=limit;
        if(_parts!.Count==0 || !Contains(target, center))
        {
            var tx=Math.Abs(vector.X)<.0001 ? double.MaxValue : target.Width/2/Math.Abs(vector.X);
            var ty=Math.Abs(vector.Y)<.0001 ? double.MaxValue : target.Height/2/Math.Abs(vector.Y);
            return center+vector*Math.Min(tx,ty);
        }
        for(var i=0;i<30;i++){var mid=(lo+hi)/2;if(Contains(target, center+vector*mid))lo=mid;else hi=mid;}
        return center+vector*lo;
    }

    public void Draw(DrawingContext context, Rect target, IBrush? stroke = null, IBrush? fill = null)
    {
        if (Kind == "text") return;
        Prepare();
        var sx = target.Width / Math.Max(1,_bounds.Width);
        var sy = target.Height / Math.Max(1,_bounds.Height);
        var scale=new Matrix(sx,0,0,sy,target.X-_bounds.X*sx,target.Y-_bounds.Y*sy);
        var pen=new Pen(stroke ?? WorkspaceColors.Text,DiagramDocument.DefaultStrokeWidth);
        foreach(var (geometry,offset) in _parts!)
        {
            // Transform the path before stroking, keeping the outline width uniform.
            // Keep the source geometry unchanged for other sizes and connection hit testing.
            var outline=geometry.Clone();
            outline.Transform=new MatrixTransform(Matrix.CreateTranslation(offset)*scale);
            context.DrawGeometry(fill ?? Brushes.White, pen, outline);
        }
    }
}

public static class DiagramShapeLibrary
{
    public static IReadOnlyList<DiagramShapeDefinition> All { get; } = new DiagramShapeDefinition[]
    {
        new("rectangle", "四角形", "基本", """<rect x="59" y="12" width="82" height="76" rx="0"/>"""),
        new("circle", "円", "基本", """<ellipse cx="100" cy="50" rx="34" ry="34"/>""", 60, 60),
        new("triangle", "三角形", "基本", """<path d="M100,12 L148,86 H52 Z"/>"""),
        new("diamond", "ひし形", "基本", """<path d="M100,8 L142,50 L100,92 L58,50 Z"/>"""),
        new("trapezoid-top", "台形（上辺が短い）", "基本", """<path d="M60,20 H140 L170,80 H30 Z"/>"""),
        new("trapezoid-bottom", "台形（下辺が短い）", "基本", """<path d="M30,20 H170 L140,80 H60 Z"/>"""),
        new(DiagramCallout.Kind, "吹き出し", "基本", """<rect x="0" y="0" width="100" height="40" rx="6.4"/>"""),
        new("arrow", "矢印", "基本", """<path d="M25,42 H135 V27 L175,50 L135,73 V58 H25 Z"/>"""),
        new("text", "テキスト", "基本", """<text x="100" y="55" fill="#242424" stroke="none" font-size="12" text-anchor="middle">テキスト</text>"""),
        new("process", "処理", "フロー", """<rect x="30" y="20" width="140" height="60" rx="0"/>"""),
        new("decision", "判断", "フロー", """<path d="M25,50 L100,16 L175,50 L100,84 Z"/>"""),
        new("terminal", "開始・終了", "フロー", """<rect x="25" y="22" width="150" height="56" rx="28"/>"""),
        new("data", "データ（入出力）", "フロー", """<path d="M45,20 H175 L155,80 H25 Z"/>"""),
        new("predefined", "定義済み処理", "フロー", """<rect x="25" y="20" width="150" height="60" rx="0"/><path d="M36,20 V80 M164,20 V80"/>"""),
        new("document", "書類", "フロー", """<path d="M40,18 H160 V72 Q130,57 100,72 Q70,87 40,72 Z"/>"""),
        new("documents", "複数書類", "フロー", """<g transform="translate(14,-8)"><path d="M40,18 H160 V72 Q130,57 100,72 Q70,87 40,72 Z"/></g><g transform="translate(7,-4)"><path d="M40,18 H160 V72 Q130,57 100,72 Q70,87 40,72 Z"/></g><path d="M40,18 H160 V72 Q130,57 100,72 Q70,87 40,72 Z"/>"""),
        new("database", "データベース", "フロー", """<path d="M50,20 A50.0,6 0 0 1 150,20 V80 A50.0,6 0 0 1 50,80 Z"/><ellipse cx="100.0" cy="20" rx="50.0" ry="6"/>"""),
        new("stored-data", "記憶データ", "フロー", """<path d="M50,20 H170 C157.0,20 157.0,80 170,80 H50 C36.5,80 36.5,20 50,20 Z"/>"""),
        new("manual-input", "手入力", "フロー", """<path d="M30,30 L170,18 V80 H30 Z"/>"""),
        new("preparation", "準備", "フロー", """<path d="M48,22 H152 L174,50 L152,78 H48 L26,50 Z"/>"""),
        new("onpage", "ページ内結合子", "フロー", """<ellipse cx="100" cy="50" rx="34" ry="34"/>""", 40, 40),
        new("offpage", "ページ外結合子", "フロー", """<path d="M60,18 H140 V65 L100,86 L60,65 Z"/>""", 60, 40),
        new("server-rack", "サーバー（ラック型）", "システム", """<rect x="12" y="34" width="176" height="32" rx="2"/><rect x="5" y="34" width="7" height="32" rx="1"/><rect x="188" y="34" width="7" height="32" rx="1"/><path d="M8,40 V44 M8,56 V60 M192,40 V44 M192,56 V60"/><rect x="20" y="40" width="27" height="20" rx="1"/><rect x="51" y="40" width="27" height="20" rx="1"/><rect x="82" y="40" width="27" height="20" rx="1"/><rect x="113" y="40" width="27" height="20" rx="1"/><path d="M24,45 H43 M24,49 H43 M24,53 H43 M55,45 H74 M55,49 H74 M55,53 H74 M86,45 H105 M86,49 H105 M86,53 H105 M117,45 H136 M117,49 H136 M117,53 H136"/><ellipse cx="153" cy="44" rx="2" ry="2"/><ellipse cx="161" cy="44" rx="2" ry="2"/><rect x="149" y="52" width="12" height="5" rx="0"/><ellipse cx="175" cy="50" rx="4" ry="4"/>""", 240, 40),
        new("server-tower", "サーバー（タワー型）", "システム", """<rect x="72" y="10" width="56" height="80" rx="3"/><rect x="80" y="20" width="40" height="10" rx="0"/><path d="M82,42 H118 M82,49 H118 M82,56 H118"/><ellipse cx="100" cy="76" rx="4" ry="4"/>""", 100, 140),
        new("pc", "PC", "システム", """<rect x="33" y="16" width="100" height="58" rx="3"/><path d="M83,74 V86 M60.5,86 H105.5"/><rect x="145" y="24" width="25" height="62" rx="2"/><ellipse cx="157" cy="70" rx="2" ry="2"/>""", 120, 60),
        new("laptop", "ノートPC", "システム", """<rect x="50" y="15" width="100" height="59" rx="3"/><path d="M50,74 L32,86 H168 L150,74 Z"/>""", 120, 60),
        new("phone", "スマートフォン", "システム", """<rect x="75" y="8" width="50" height="84" rx="10"/><rect x="80" y="18" width="40" height="59" rx="5"/><path d="M94,13 H106"/><ellipse cx="100" cy="85" rx="2" ry="2"/>""", 60, 100),
        new("system-database", "データベース", "システム", """<path d="M50,23 A50.0,9 0 0 1 150,23 V77 A50.0,9 0 0 1 50,77 Z"/><ellipse cx="100.0" cy="23" rx="50.0" ry="9"/>""", 120, 80),
        new("storage", "ストレージ", "システム", """<path d="M48,25 A52.0,9 0 0 1 152,25 V75 A52.0,9 0 0 1 48,75 Z"/><ellipse cx="100.0" cy="25" rx="52.0" ry="9"/><path d="M48,41 A52,9 0 0 0 152,41 M48,57 A52,9 0 0 0 152,57"/>""", 120, 80),
        new("router", "ルーター", "システム", """<rect x="35" y="48" width="130" height="32" rx="4"/><path d="M50,48 V15 M150,48 V15"/><ellipse cx="50" cy="65" rx="2" ry="2"/><path d="M75,65 H140"/>""", 120, 60),
        new("switch", "スイッチ", "システム", """<rect x="25" y="30" width="150" height="42" rx="2"/><rect x="37" y="44" width="12" height="13" rx="0"/><rect x="57" y="44" width="12" height="13" rx="0"/><rect x="77" y="44" width="12" height="13" rx="0"/><rect x="97" y="44" width="12" height="13" rx="0"/><rect x="117" y="44" width="12" height="13" rx="0"/><rect x="137" y="44" width="12" height="13" rx="0"/><rect x="157" y="44" width="12" height="13" rx="0"/>""", 140, 40),
        new("firewall", "ファイアウォール", "システム", """<rect x="40" y="18" width="120" height="66" rx="0"/><path d="M40,40 H160 M40,62 H160 M70,18 V40 M130,18 V40 M100,40 V62 M70,62 V84 M130,62 V84"/>""", 140, 80),
        new("cloud", "クラウド", "システム", """<path d="M43,78 C20,72 23,48 42,45 C30,28 60,10 75,23 C90,3 119,11 124,29 C147,20 167,31 161,48 C186,52 180,79 157,79 Z"/>""", 140, 60),
        new("person", "利用者", "システム", """<ellipse cx="100" cy="29" rx="17" ry="17"/><path d="M58,85 V76 C58,44 142,44 142,76 V85 Z"/>""", 120, 100),
        new("container", "コンテナ", "領域", """<rect x="25" y="14" width="150" height="72" rx="2"/><path d="M25,36 H175"/><text x="63" y="29" fill="#242424" stroke="none" font-size="12" text-anchor="middle">見出し</text>""", 500, 300),
        new("horizontal-lanes", "水平スイムレーン", "領域", """<rect x="20" y="12" width="160" height="76" rx="0"/><path d="M20,37 H180 M20,63 H180"/><path d="M53,12 V88"/><text x="37" y="29" fill="#242424" stroke="none" font-size="12" text-anchor="middle">A</text><text x="37" y="54" fill="#242424" stroke="none" font-size="12" text-anchor="middle">B</text><text x="37" y="80" fill="#242424" stroke="none" font-size="12" text-anchor="middle">C</text>""", 500, 300),
        new("vertical-lanes", "垂直スイムレーン", "領域", """<rect x="25" y="12" width="150" height="76" rx="0"/><path d="M75,12 V88 M125,12 V88"/><path d="M25,35 H175"/><text x="50" y="29" fill="#242424" stroke="none" font-size="12" text-anchor="middle">A</text><text x="100" y="29" fill="#242424" stroke="none" font-size="12" text-anchor="middle">B</text><text x="150" y="29" fill="#242424" stroke="none" font-size="12" text-anchor="middle">C</text>""", 500, 300),
    };
    public static IReadOnlyList<DiagramShapeDefinition> Palette { get; } = All.Where(s=>s.Kind!="text").ToArray();
    private static readonly Dictionary<string,DiagramShapeDefinition> ByKind = All.ToDictionary(s=>s.Kind,StringComparer.Ordinal);
    public static DiagramShapeDefinition? Find(string? kind) => kind is null ? null : ByKind.GetValueOrDefault(kind);
}

internal sealed class DiagramShapeThumbnail(DiagramShapeDefinition definition) : Control
{
    public override void Render(DrawingContext context)
    {
        if (definition.Kind == DiagramCallout.Kind)
        {
            var body = new Rect(3, 4, 34, 15);
            DiagramCallout.Draw(context, body, DiagramCallout.Tip(body));
            return;
        }
        if(definition.Kind=="text")
        {
            using var label=new Avalonia.Media.TextFormatting.TextLayout("T",Typography.BodyTypeface,20,WorkspaceColors.Text);
            label.Draw(context,new Point(14,2));return;
        }
        var size=definition.NaturalSize;
        var scale=Math.Min(34/Math.Max(1,size.Width),23/Math.Max(1,size.Height));
        definition.Draw(context,new Rect(3+(34-size.Width*scale)/2,3+(23-size.Height*scale)/2,size.Width*scale,size.Height*scale));
    }
}
