using System.Text.Json;
using System.Text.Json.Serialization;

namespace ViMarkdown;

public sealed class DiagramPoint
{
    public double X { get; set; }
    public double Y { get; set; }
    [JsonIgnore] public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && Math.Abs(X)<=110000 && Math.Abs(Y)<=110000;
}
public sealed class DiagramEndpoint
{
    public string? ShapeId { get; set; }
    public string Port { get; set; } = "auto";
    public double X { get; set; }
    public double Y { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiagramPoint? AutoDirection { get; set; }
    [JsonIgnore] public bool IsValid => (AutoDirection is null or { IsValid: true }) && (Port == "auto" || DiagramPorts.Find(Port) is not null) &&
        double.IsFinite(X) && double.IsFinite(Y) && Math.Abs(X)<=110000 && Math.Abs(Y)<=110000;
}
public sealed class DiagramConnector
{
    [JsonRequired] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "orthogonal";
    [JsonRequired] public DiagramEndpoint Start { get; set; } = new();
    [JsonRequired] public DiagramEndpoint End { get; set; } = new();
    public string StartArrow { get; set; } = "none";
    public string EndArrow { get; set; } = "arrow";
    public string Color { get; set; } = "#000000";
    public string LabelColor { get; set; } = "#000000";
    public double Width { get; set; } = DiagramDocument.DefaultStrokeWidth;
    public string LineStyle { get; set; } = "solid";
    public string Text { get; set; } = "";
    // Fallback for older JSON without a fontSize. The canvas sets the default for new connectors.
    public double FontSize { get; set; } = 10;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BendPosition { get; set; }
    public List<DiagramPoint> Waypoints { get; set; } = [];
    [JsonExtensionData] public Dictionary<string,JsonElement>? AdditionalProperties { get; set; }
    internal void Reconnect(DiagramEndpoint endpoint, bool start, DiagramConnector? original = null)
    {
        original ??= this;
        var previous = start ? original.Start : original.End;
        var sameAttachment = endpoint.ShapeId == previous.ShapeId && endpoint.Port == previous.Port;
        // A port change can put the old bends behind the new connection point.
        Waypoints = sameAttachment ? original.Waypoints : [];
        BendPosition = sameAttachment ? original.BendPosition : null;
        if (sameAttachment && endpoint.ShapeId is not null)
            endpoint = previous;

        if (start)
            Start = endpoint;
        else
            End = endpoint;
    }

    internal static bool IsValidColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    public bool IsValid(ISet<string> shapes) => !string.IsNullOrWhiteSpace(Id) && Kind is "straight" or "orthogonal" &&
        Start is {IsValid:true} && End is {IsValid:true} &&
        (Start.ShapeId is null || shapes.Contains(Start.ShapeId)) && (End.ShapeId is null || shapes.Contains(End.ShapeId)) &&
        StartArrow is "none" or "arrow" or "triangle" or "diamond" or "circle" &&
        EndArrow is "none" or "arrow" or "triangle" or "diamond" or "circle" &&
        IsValidColor(Color) && IsValidColor(LabelColor) &&
        double.IsFinite(Width) && Width is >= .5 and <= 20 && LineStyle is "solid" or "dash" or "dot" &&
        Text is not null && Text.Length<=10000 && double.IsFinite(FontSize) && FontSize is >=6 and <=200 &&
        (BendPosition is null or > 0 and < 1) &&
        Waypoints is not null && Waypoints.Count<=128 && Waypoints.All(p=>p is {IsValid:true});
}
