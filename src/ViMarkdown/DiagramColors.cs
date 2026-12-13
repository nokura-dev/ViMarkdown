using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ViMarkdown;

internal sealed record DiagramColor(string Name, string Hex, string FillHex);

internal static class DiagramColors
{
    public static IReadOnlyList<DiagramColor> Palette { get; } =
    [
        new("黒", "#000000", "#FFFFFF"),
        new("灰", "#888888", "#FCFCFC"),
        new("白", "#FFFFFF", "#FFFFFF"),
        new("赤", "#9E1B32", "#FFFBFB"),
        new("橙", "#B45309", "#FFFCF9"),
        new("黄", "#B38A00", "#FFFBE6"),
        new("緑", "#0B6E4F", "#FAFEFA"),
        new("青緑", "#0F766E", "#F8FEFD"),
        new("青", "#1D4ED8", "#E0F2FE"),
        new("紺", "#061969", "#F7F8FE"),
        new("紫", "#4B1B7A", "#FCF8FF")
    ];

    // Keep the background of diagrams saved with previous palette colors.
    private static readonly Dictionary<string, IBrush> Fills = Palette.Concat(
        [
            new DiagramColor("灰1", "#333333", "#FBFBFB"),
            new DiagramColor("灰2", "#555555", "#FCFCFC"),
            new DiagramColor("青", "#2563EB", "#F6FBFF")
        ]).ToDictionary(
        color => color.Hex, color => (IBrush)new ImmutableSolidColorBrush(Color.Parse(color.FillHex)),
        StringComparer.OrdinalIgnoreCase);

    public static IBrush FillFor(string? strokeColor) =>
        strokeColor is not null && Fills.TryGetValue(strokeColor, out var fill) ? fill : Brushes.White;
}
