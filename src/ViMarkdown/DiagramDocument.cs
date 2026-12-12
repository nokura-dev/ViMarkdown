using System.Text.Json;
using System.Text.Json.Serialization;

namespace ViMarkdown;

// Versioned envelope shared by the editor, DB storage and transient PNG rendering.
public sealed class DiagramDocument
{
    public const double DefaultStrokeWidth = 1.8;
    public const int DefaultFontSize = 12;
    public string Format { get; set; } = "ViMarkdown.Diagram";
    public int SchemaVersion { get; set; } = 4;
    public List<DiagramRectangle> Shapes { get; set; } = [];
    public List<DiagramConnector> Connectors { get; set; } = [];
    public Dictionary<string, DiagramAsset> Assets { get; set; } = [];
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public string ToJson()
    {
        Validate();
        return JsonSerializer.Serialize(this, Options);
    }

    public static DiagramDocument FromJson(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            root.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != root.EnumerateObject().Count() ||
            !root.TryGetProperty("format", out _) || !root.TryGetProperty("schemaVersion", out _) ||
            !root.TryGetProperty("shapes", out _) || !root.TryGetProperty("connectors", out _) ||
            !root.TryGetProperty("assets", out _))
            throw new FormatException("ViMarkdownの図面データではありません。");
        var result = root.Deserialize<DiagramDocument>(Options)
            ?? throw new FormatException("図面データが空です。");
        if(result.SchemaVersion<4 && result.Shapes is not null)
            foreach(var s in result.Shapes)
            {
                if(s is null)continue;
                if(s.Kind is "horizontal-lanes" or "vertical-lanes")s.LaneTitles=["A","B","C"];
            }
        result.Validate();
        result.SchemaVersion = 4; // Upgrade supported older documents in memory, retaining all IDs.
        return result;
    }

    public void ReassignIds()
    {
        var map=Shapes.ToDictionary(s=>s.Id,_=>Guid.NewGuid().ToString("N"));
        foreach(var shape in Shapes)
        {
            shape.Id=map[shape.Id];
            if(shape.ParentId is {} p)shape.ParentId=map[p];
            if(shape.GroupId is {} g)shape.GroupId=map[g];
        }
        foreach(var c in Connectors)
        {
            c.Id=Guid.NewGuid().ToString("N");
            if(c.Start.ShapeId is {} a)c.Start.ShapeId=map[a];
            if(c.End.ShapeId is {} b)c.End.ShapeId=map[b];
        }
    }

    internal void Validate()
    {
        var shapeIds=Shapes?.Where(s=>s is not null).Select(s=>s.Id).ToHashSet(StringComparer.Ordinal) ?? [];
        if (Format != "ViMarkdown.Diagram" || SchemaVersion is not (1 or 2 or 3 or 4) || Shapes is null || Connectors is null || Assets is null ||
            Shapes.Count > 1000 || Shapes.Any(x => x is null || !x.IsValid) ||
            Shapes.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != Shapes.Count ||
            Connectors.Count > 1000 || SchemaVersion < 3 && Connectors.Count != 0 ||
            Connectors.Any(c=>c is null || !c.IsValid(shapeIds)) ||
            Shapes.Select(s=>s.Id).Concat(Connectors.Select(c=>c.Id)).Distinct(StringComparer.Ordinal).Count()!=Shapes.Count+Connectors.Count ||
            Assets.Count>1000 || Assets.Values.Sum(a=>(long)(a?.Data?.Length ?? 0))>64_000_000 || SchemaVersion<4 && Assets.Count!=0 || Assets.Any(a=>a.Value is null || !a.Value.IsValid(a.Key)) || !DiagramStructure.Validate(this))
            throw new FormatException("対応していない図面データ形式です。");
    }
}

// The legacy CLR name is retained for callers; Kind now selects any built-in shape.
public sealed class DiagramRectangle
{
    [JsonRequired]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonRequired]
    public string Kind { get; set; } = "rectangle";
    [JsonRequired]
    public double X { get; set; } = 64;
    [JsonRequired]
    public double Y { get; set; } = 64;
    [JsonRequired]
    public double Width { get; set; } = 100;
    [JsonRequired]
    public double Height { get; set; } = 100;
    [JsonRequired]
    public string Text { get; set; } = "四角形";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StrokeColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TextColor { get; set; }
    public string? GroupId { get; set; }
    public string? ParentId { get; set; }
    public int LaneIndex { get; set; }
    public bool Collapsed { get; set; }
    public bool AutoExpand { get; set; } = true;
    public List<double> LaneSizes { get; set; } = [];
    public List<string> LaneTitles { get; set; } = ["A","B","C"];
    public string? AssetId { get; set; }
    public double Rotation { get; set; }
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CalloutTipX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CalloutTipY { get; set; }
    // Fallback for older JSON without a fontSize. The canvas sets the default for new shapes.
    public double FontSize { get; set; } = 10;
    public string HorizontalAlignment { get; set; } = "center";
    public string VerticalAlignment { get; set; } = "center";
    public bool Wrap { get; set; } = true;
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }
    [JsonIgnore]
    public bool IsValid => (DiagramShapeLibrary.Find(Kind) is not null || Kind is "group" or "image") && !string.IsNullOrWhiteSpace(Id) && Text is not null &&
        Text.Length <= 10000 && double.IsFinite(Rotation) && Rotation is >= -36000 and <= 36000 &&
        (StrokeColor is null || DiagramConnector.IsValidColor(StrokeColor)) &&
        (TextColor is null || DiagramConnector.IsValidColor(TextColor)) &&
        (CalloutTipX is null || Math.Abs(CalloutTipX.Value) <= DiagramCallout.MaxTipOffset) &&
        (CalloutTipY is null || Math.Abs(CalloutTipY.Value) <= DiagramCallout.MaxTipOffset) &&
        double.IsFinite(FontSize) && FontSize is >= 6 and <= 200 && HorizontalAlignment is "left" or "center" or "right" &&
        VerticalAlignment is "top" or "center" or "bottom" && double.IsFinite(X) && double.IsFinite(Y) && Math.Abs(X) <= 100000 && Math.Abs(Y) <= 100000 &&
        double.IsFinite(Width) && Width is >= 16 and <= 8192 && double.IsFinite(Height) && Height is >= 16 and <= 8192;
}

public sealed record StoredDiagram(string Id, string Name, string Json, bool IsDraft, DateTimeOffset UpdatedAt)
{
    public DateTimeOffset? DeletedAt { get; init; }
    public override string ToString() => Name + (IsDraft ? "（下書き）" : "");
}
