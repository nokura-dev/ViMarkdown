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
    [JsonIgnore] public bool IsValid => Port is "auto" or "top" or "right" or "bottom" or "left" &&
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
    public string Color { get; set; } = "#242424";
    public double Width { get; set; } = DiagramDocument.DefaultStrokeWidth;
    public string LineStyle { get; set; } = "solid";
    public string Text { get; set; } = "";
    // Fallback for older JSON without a fontSize. The canvas sets the default for new connectors.
    public double FontSize { get; set; } = 10;
    public List<DiagramPoint> Waypoints { get; set; } = [];
    [JsonExtensionData] public Dictionary<string,JsonElement>? AdditionalProperties { get; set; }
    public bool IsValid(ISet<string> shapes) => !string.IsNullOrWhiteSpace(Id) && Kind is "straight" or "orthogonal" &&
        Start is {IsValid:true} && End is {IsValid:true} &&
        (Start.ShapeId is null || shapes.Contains(Start.ShapeId)) && (End.ShapeId is null || shapes.Contains(End.ShapeId)) &&
        StartArrow is "none" or "arrow" or "triangle" or "diamond" or "circle" &&
        EndArrow is "none" or "arrow" or "triangle" or "diamond" or "circle" &&
        Color is {Length:7} && Color[0]=='#' && Color.Skip(1).All(Uri.IsHexDigit) &&
        double.IsFinite(Width) && Width is >= .5 and <= 20 && LineStyle is "solid" or "dash" or "dot" &&
        Text is not null && Text.Length<=10000 && double.IsFinite(FontSize) && FontSize is >=6 and <=200 &&
        Waypoints is not null && Waypoints.Count<=128 && Waypoints.All(p=>p is {IsValid:true});
}
