using System.Globalization;

namespace ViMarkdown;

// Source offsets are UTF-16, matching AvaloniaEdit. Grapheme boundaries prevent
// navigation from splitting surrogate pairs, combining marks or emoji sequences.
public static class TextBoundaries
{
    public static int Next(string text, int offset)
        => new GraphemeBoundaries(text).Next(offset);
    public static int Previous(string text, int offset)
        => new GraphemeBoundaries(text).Previous(offset);
}

internal sealed class GraphemeBoundaries(string text)
{
    private readonly int[] _starts = StringInfo.ParseCombiningCharacters(text);
    private readonly int _length = text.Length;

    public int Next(int offset)
    {
        var index = Array.BinarySearch(_starts, offset);
        var next = index >= 0 ? index + 1 : ~index;
        return next < _starts.Length ? _starts[next] : _length;
    }

    public int Previous(int offset)
    {
        var index = Array.BinarySearch(_starts, offset);
        var previous = (index >= 0 ? index : ~index) - 1;
        return previous >= 0 ? _starts[previous] : 0;
    }
}
