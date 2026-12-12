using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public static class DiagramConnectorGeometry
{
    public static double Magnitude(this Point delta)=>Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y);
    public static Point Point(DiagramPoint p) => new(p.X,p.Y);
    public static DiagramPoint Data(Point p) => new(){X=p.X,Y=p.Y};
    public static Point Endpoint(DiagramDocument document,DiagramEndpoint endpoint,Point toward)
        => Endpoint(endpoint, DiagramStructure.Representative(document, endpoint.ShapeId), toward);

    private static Point Endpoint(DiagramEndpoint endpoint, DiagramRectangle? shape, Point toward)
    {
        if(shape is null) return new(endpoint.X,endpoint.Y);
        var r=DiagramStructure.DisplayBounds(shape);var matrix=DiagramRenderer.ShapeTransform(shape);
        var definition = (DiagramShapeLibrary.Find(shape.Kind) ?? DiagramShapeLibrary.Find("rectangle"))!;
        var port = DiagramPorts.Find(endpoint.Port);
        if (port is not null && UsesSideBoundary(shape, port))
            return matrix.Transform(definition.OffsetBoundaryPoint(r, port));
        var local=port?.Side switch
        {
            "top"=>new Point(r.Center.X,r.Top-1),"right"=>new Point(r.Right+1,r.Center.Y),
            "bottom"=>new Point(r.Center.X,r.Bottom+1),"left"=>new Point(r.Left-1,r.Center.Y),
            _=>endpoint.AutoDirection is { } direction ? r.Center + new Vector(direction.X,direction.Y) :
                matrix.Invert().Transform(toward)
        };
        if((local-r.Center).Magnitude()<.01) local=new(r.Right+1,r.Center.Y);
        return matrix.Transform(definition.BoundaryPoint(r,local));
    }
    private static bool UsesSideBoundary(DiagramRectangle shape, DiagramPort port) =>
        port.Fraction != .5 || shape.Kind == "pc" && port.Side is "top" or "bottom";

    private static Point Center(DiagramEndpoint endpoint, DiagramRectangle? shape)
        => shape is null ? new(endpoint.X, endpoint.Y) : DiagramStructure.DisplayBounds(shape).Center;

    public static (Point Start, Point End) Endpoints(DiagramDocument document, DiagramConnector connector)
        => Endpoints(connector, DiagramStructure.Representative(document, connector.Start.ShapeId),
            DiagramStructure.Representative(document, connector.End.ShapeId));

    private static (Point Start, Point End) Endpoints(DiagramConnector connector, DiagramRectangle? start, DiagramRectangle? end)
    {
        var startToward = connector.Waypoints.Count > 0 ? Point(connector.Waypoints[0]) : Center(connector.End, end);
        var endToward = connector.Waypoints.Count > 0 ? Point(connector.Waypoints[^1]) : Center(connector.Start, start);
        var selfLoop = connector.Start.ShapeId is not null && connector.Start.ShapeId == connector.End.ShapeId &&
            connector.Waypoints.Count == 0;
        var startEndpoint = selfLoop && connector.Start.Port == "auto" ? new DiagramEndpoint { Port = "right" } : connector.Start;
        var endEndpoint = selfLoop && connector.End.Port == "auto" ? new DiagramEndpoint { Port = "top" } : connector.End;
        return (Endpoint(startEndpoint, start, startToward), Endpoint(endEndpoint, end, endToward));
    }
    internal static void DetachFromShape(DiagramDocument document, DiagramConnector connector, string shapeId)
    {
        var detachStart = connector.Start.ShapeId == shapeId;
        var detachEnd = connector.End.ShapeId == shapeId;
        if (!detachStart && !detachEnd) return;

        var route = Route(document, connector);
        if (connector.Waypoints.Count == 0)
        {
            // Automatic ports originally aimed at the old shape's center.
            var other = detachStart ? connector.End : connector.Start;
            if (detachStart != detachEnd && other.Port == "auto" && other.AutoDirection is null &&
                DiagramStructure.Representative(document, other.ShapeId) is { } attachedShape)
            {
                var detached = detachStart ? connector.Start : connector.End;
                var toward = Center(detached, DiagramStructure.Representative(document, detached.ShapeId));
                var local = DiagramRenderer.ShapeTransform(attachedShape).Invert().Transform(toward);
                var direction = local - DiagramStructure.DisplayBounds(attachedShape).Center;
                var length = direction.Magnitude();
                other.AutoDirection = length < .01 ? new() { X = 1 } :
                    new() { X = direction.X / length, Y = direction.Y / length };
            }

            if (connector.Kind == "orthogonal")
            {
                connector.Waypoints = route.Skip(1).SkipLast(1).Select(Data).ToList();
                if (connector.Waypoints.Count == 0)
                    connector.Waypoints.Add(Data(LabelPoint(route)));
            }
        }
        if (detachStart) connector.Start = new() { X = route[0].X, Y = route[0].Y };
        if (detachEnd) connector.End = new() { X = route[^1].X, Y = route[^1].Y };
        connector.BendPosition = null;
    }

    private static Vector Exit(DiagramEndpoint e, DiagramRectangle? shape, Point p, Point toward)
    {
        var v=e.ShapeId is not null ? p-Center(e,shape) : toward-p;
        if (DiagramPorts.Find(e.Port) is { } port && shape is not null && UsesSideBoundary(shape, port))
        {
            var normal = port.Side switch
            {
                "top" => new Vector(0, -1), "right" => new Vector(1, 0),
                "bottom" => new Vector(0, 1), _ => new Vector(-1, 0)
            };
            var matrix = DiagramRenderer.ShapeTransform(shape);
            v = matrix.Transform(new Point(normal.X, normal.Y)) - matrix.Transform(default(Point));
        }
        if(v.Magnitude()<.01)v=new(1,0);
        return Math.Abs(v.X)>=Math.Abs(v.Y) ? new(Math.Sign(v.X),0) : new(0,Math.Sign(v.Y));
    }
    public static List<Point> Route(DiagramDocument document, DiagramConnector connector)
        => Route(connector, DiagramStructure.Representative(document, connector.Start.ShapeId),
            DiagramStructure.Representative(document, connector.End.ShapeId));

    internal static List<Point> Route(DiagramConnector c, DiagramRectangle? start, DiagramRectangle? end)
    {
        var (a,b)=Endpoints(c,start,end);
        var result=new List<Point>{a};
        if(c.Kind=="straight") {result.AddRange(c.Waypoints.Select(Point));result.Add(b);return result;}
        void Leg(Point p,bool horizontal)
        {
            var last=result[^1];
            if(Math.Abs(last.X-p.X)>.001 && Math.Abs(last.Y-p.Y)>.001) result.Add(horizontal ? new(p.X,last.Y) : new(last.X,p.Y));
            if((result[^1]-p).Magnitude()>.001)result.Add(p);
        }
        if(c.Waypoints.Count>0)
        {
            var horizontal=Math.Abs(b.X-a.X)>=Math.Abs(b.Y-a.Y);
            foreach(var p in c.Waypoints) {Leg(Point(p),horizontal);horizontal=!horizontal;}
            Leg(b,horizontal);
        }
        else
        {
            var va=Exit(c.Start,start,a,b);var vb=Exit(c.End,end,b,a);
            var gap = b - a;
            var forward = gap.X * va.X + gap.Y * va.Y;
            if (va.Equals(-vb) && forward > 0)
            {
                var middle = a + gap * (c.BendPosition ?? .5);
                if (va.X != 0)
                {
                    Leg(new(middle.X, a.Y), true);
                    Leg(new(middle.X, b.Y), false);
                }
                else
                {
                    Leg(new(a.X, middle.Y), false);
                    Leg(new(b.X, middle.Y), true);
                }
                Leg(b, va.X != 0);
                return Simplify(result, b);
            }
            var sa=a+va*20;var sb=b+vb*20;result.Add(sa);
            if(va.X!=0 && vb.X!=0)
            {
                var x=(sa.X+sb.X)/2;
                // Same-facing endpoints need a turn beyond both stubs.
                if(va.X==vb.X)x=va.X>0 ? Math.Max(sa.X,sb.X)+20 : Math.Min(sa.X,sb.X)-20;
                Leg(new(x,sa.Y),true);Leg(new(x,sb.Y),false);Leg(sb,true);
            }
            else if(va.Y!=0 && vb.Y!=0)
            {
                var y=(sa.Y+sb.Y)/2;
                if(va.Y==vb.Y)y=va.Y>0 ? Math.Max(sa.Y,sb.Y)+20 : Math.Min(sa.Y,sb.Y)-20;
                Leg(new(sa.X,y),false);Leg(new(sb.X,y),true);Leg(sb,false);
            }
            else Leg(sb,va.X!=0);
            Leg(b,vb.X!=0);
        }
        return Simplify(result, b);
    }

    private static List<Point> Simplify(List<Point> route, Point end)
    {
        var result = new List<Point>();
        foreach (var point in route)
        {
            while (result.Count >= 2 && Collinear(result[^2], result[^1], point))
                result.RemoveAt(result.Count - 1);
            if (result.Count == 0 || (result[^1] - point).Magnitude() > .001)
                result.Add(point);
        }
        if (result.Count == 1)
            result.Add(end);
        return result;
    }

    private static bool Collinear(Point a, Point b, Point c) =>
        Math.Abs(a.X - b.X) <= .001 && Math.Abs(b.X - c.X) <= .001 ||
        Math.Abs(a.Y - b.Y) <= .001 && Math.Abs(b.Y - c.Y) <= .001;

    internal static int CentralSegment(IReadOnlyList<Point> route)
    {
        if (route.Count < 3)
            return -1;
        var direction = route.FirstOrDefault(p => (p - route[0]).Magnitude() > .001, route[0]) - route[0];
        if (!route.Any(p => Math.Abs(direction.X * (p.Y - route[0].Y) -
            direction.Y * (p.X - route[0].X)) > .001))
            return -1;

        return Enumerable.Range(1, route.Count - 1)
            .Where(i => (route[i] - route[i - 1]).Magnitude() > .001)
            .MinBy(i => Math.Abs(i - route.Count / 2));
    }

    internal static bool MoveAutomaticBend(DiagramDocument document, DiagramConnector connector,
        IReadOnlyList<Point> route, Point moved)
    {
        if (connector.Waypoints.Count != 0 || route.Count != 4)
            return false;

        var a = route[0];
        var b = route[^1];
        var start = DiagramStructure.Representative(document, connector.Start.ShapeId);
        var end = DiagramStructure.Representative(document, connector.End.ShapeId);
        var direction = Exit(connector.Start, start, a, b);
        var gap = b - a;
        var forward = gap.X * direction.X + gap.Y * direction.Y;
        if (!direction.Equals(-Exit(connector.End, end, b, a)) || forward <= 0)
            return false;

        var delta = moved - a;
        var position = (delta.X * direction.X + delta.Y * direction.Y) / forward;
        connector.BendPosition = Math.Clamp(position, .01, .99);
        return true;
    }
    public static double Distance(Point p,Point a,Point b)
    {
        var v=b-a;var length=v.X*v.X+v.Y*v.Y;
        var t=length<.000001 ? 0 : Math.Clamp(((p.X-a.X)*v.X+(p.Y-a.Y)*v.Y)/length,0,1);
        return (p-(a+v*t)).Magnitude();
    }
    public static Point LabelPoint(IReadOnlyList<Point> points)
    {
        var half=Enumerable.Range(1,points.Count-1).Sum(i=>(points[i]-points[i-1]).Magnitude())/2;
        for(var i=1;i<points.Count;i++)
        {
            var length=(points[i]-points[i-1]).Magnitude();
            if(half<=length && length>.001)return points[i-1]+(points[i]-points[i-1])*(half/length);
            half-=length;
        }
        return points[0];
    }
    public static TextLayout Label(DiagramConnector connector) => DiagramConnectorDrawing.Label(connector);

    public static Rect Bounds(DiagramDocument document, DiagramConnector connector)
        => DiagramConnectorDrawing.Bounds(connector, Route(document, connector));

    public static void Draw(DrawingContext context, DiagramDocument document, DiagramConnector connector)
        => DiagramConnectorDrawing.Draw(context, connector, Route(document, connector));
}
