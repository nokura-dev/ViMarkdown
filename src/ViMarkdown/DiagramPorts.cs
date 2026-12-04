namespace ViMarkdown;

internal sealed record DiagramPort(string Id, string Side, double Fraction = .5);

internal static class DiagramPorts
{
    private static readonly DiagramPort[] Fixed =
    [
        new("top", "top"), new("right", "right"),
        new("bottom", "bottom"), new("left", "left"),
        // Keep the serialized IDs so existing connectors follow the adjusted positions.
        new("top-35", "top", .30), new("top-65", "top", .70),
        new("right-35", "right", .30), new("right-65", "right", .70),
        new("bottom-35", "bottom", .30), new("bottom-65", "bottom", .70),
        new("left-35", "left", .30), new("left-65", "left", .70)
    ];
    private static readonly Dictionary<string, DiagramPort> ById = Fixed.ToDictionary(port => port.Id);

    public static DiagramPort? Find(string? id) => id is null ? null : ById.GetValueOrDefault(id);

    public static IEnumerable<DiagramPort> ForShape(string kind) =>
        Fixed.Where(port => port.Fraction == .5 || AllowsOffsets(kind, port.Side));

    private static bool AllowsOffsets(string kind, string side) => kind switch
    {
        "circle" or "diamond" or "arrow" or "decision" or "onpage" => false,
        "triangle" or "person" => side != "top",
        "preparation" => side is "top" or "bottom",
        "offpage" => side != "bottom",
        _ => true
    };
}
