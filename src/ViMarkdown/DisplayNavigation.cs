namespace ViMarkdown;

// Keep source offsets for edits, but expose only projected glyphs to navigation.
internal sealed class DisplayNavigation
{
    private sealed record Glyph(string Text, int Offset, int Line, bool CanStop);
    private readonly Glyph[] _glyphs;
    private readonly int[] _lineStarts;
    private readonly int _sourceLength;
    private readonly Dictionary<int, int> _firstStop;
    private readonly Glyph[][] _lineStops;
    private readonly int[] _sourceStops;
    private readonly int[] _caretStops;

    public DisplayNavigation(string source, IReadOnlyList<DisplayUnit> units)
    {
        _sourceLength = source.Length;
        var lineStarts = new List<int> { 0 };
        for (var offset = source.IndexOf('\n'); offset >= 0; offset = source.IndexOf('\n', offset + 1))
            lineStarts.Add(offset + 1);
        _lineStarts = lineStarts.ToArray();
        var glyphs = new List<Glyph>();
        void Add(IEnumerable<DisplayUnit> items)
        {
            foreach (var unit in items)
            {
                if (unit.Table is { } rows)
                {
                    foreach (var row in rows)
                    foreach (var cell in row)
                    {
                        Add(cell);
                        var end = cell.LastOrDefault()?.End ?? unit.Start;
                        glyphs.Add(new(" ", end, Line(end), true));
                    }
                    continue;
                }
                var line = Line(unit.Start);
                var newline = unit.Text is "\n" or "\r\n";
                var blank = newline && unit.Start < source.Length &&
                    source.AsSpan(_lineStarts[line], unit.Start - _lineStarts[line]).Trim().IsEmpty;
                if (unit.End == unit.Start && !blank && unit.Text != " ") continue; // display-only indentation/spacers
                if (newline)
                    glyphs.Add(new("\n", unit.Start, line, blank));
                else
                    glyphs.Add(new(unit.Rule || unit.ImageUrl is not null || unit.D2Code is not null ? "\uFFFC" : unit.Text,
                        unit.Start, line, true));
            }
        }
        Add(units);
        if (source.EndsWith('\n') && glyphs.All(g => !g.CanStop || g.Offset != source.Length))
            glyphs.Add(new("\n", source.Length, Line(source.Length), true));
        _glyphs = glyphs.ToArray();

        // Motions within a line follow projection order, which may include
        // duplicate offsets and synthetic separators pointing backwards.
        _firstStop = new Dictionary<int, int>();
        var stopsByLine = new List<Glyph>?[_lineStarts.Length];
        for (var i = 0; i < _glyphs.Length; i++)
        {
            var glyph = _glyphs[i];
            if (!glyph.CanStop) continue;
            _firstStop.TryAdd(glyph.Offset, i);
            (stopsByLine[glyph.Line] ??= []).Add(glyph);
        }
        _lineStops = stopsByLine.Select(stops => stops?.ToArray() ?? []).ToArray();
        _sourceStops = _firstStop.Keys.ToArray();
        Array.Sort(_sourceStops);
        var lineEnds = new List<int>();
        for (var line = 0; line < _lineStops.Length; line++)
        {
            if (_lineStops[line].Length == 0) continue;
            var end = line + 1 < _lineStarts.Length ? _lineStarts[line + 1] - 1 : _sourceLength;
            if (end > _lineStarts[line] && source[end - 1] == '\r') end--;
            if (!_firstStop.ContainsKey(end)) lineEnds.Add(end);
        }
        if (lineEnds.Count == 0)
            _caretStops = _sourceStops;
        else
        {
            _caretStops = new int[_sourceStops.Length + lineEnds.Count];
            _sourceStops.CopyTo(_caretStops, 0);
            lineEnds.CopyTo(_caretStops, _sourceStops.Length);
            Array.Sort(_caretStops);
        }
    }

    private int Line(int offset)
    {
        var index = Array.BinarySearch(_lineStarts, offset);
        return index >= 0 ? index : Math.Max(0, ~index - 1);
    }

    public int Normalize(int offset)
    {
        if (_firstStop.ContainsKey(offset)) return offset;
        var sameLine = _lineStops[Line(offset)];
        var candidates = sameLine.Length > 0 ? sameLine : _glyphs;
        var last = 0;
        foreach (var glyph in candidates)
        {
            if (!glyph.CanStop) continue;
            if (glyph.Offset >= offset) return glyph.Offset;
            last = glyph.Offset;
        }
        return last;
    }

    public int AtOrAfter(int offset)
    {
        var index = Array.BinarySearch(_sourceStops, offset);
        if (index < 0) index = ~index;
        return index < _sourceStops.Length ? _sourceStops[index] : _sourceLength;
    }

    public int Horizontal(int offset, int direction, int count)
    {
        offset = Normalize(offset);
        var stops = _lineStops[Line(offset)];
        var index = Array.FindIndex(stops, g => g.Offset == offset);
        return index < 0 ? offset : stops[Math.Clamp(index + direction * count, 0, stops.Length - 1)].Offset;
    }

    public int PreviousInLine(int offset)
    {
        // Projection order may include synthetic separators pointing back to the
        // start of a source line. Choose the closest source offset, not the last unit.
        var previous = int.MinValue;
        foreach (var glyph in _lineStops[Line(offset)])
            if (glyph.Offset < offset && glyph.Offset > previous) previous = glyph.Offset;
        return previous == int.MinValue ? offset : previous;
    }

    public int CaretHorizontal(int offset, int direction)
    {
        var index = Array.BinarySearch(_caretStops, offset);
        var next = direction < 0 ? (index < 0 ? ~index : index) - 1
            : index < 0 ? ~index : index + 1;
        return next >= 0 && next < _caretStops.Length ? _caretStops[next] : offset;
    }

    public int Boundary(int offset, bool end, bool nonWhitespace = false)
    {
        offset = Normalize(offset);
        var stops = _lineStops[Line(offset)];
        return (end ? stops.LastOrDefault() : nonWhitespace
            ? stops.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g.Text)) ?? stops.FirstOrDefault()
            : stops.FirstOrDefault())?.Offset ?? offset;
    }

    public int Word(int offset, char motion, int count)
    {
        offset = Normalize(offset);
        if (!_firstStop.TryGetValue(offset, out var index)) return offset;
        var big = char.IsUpper(motion);
        int Kind(int i) => string.IsNullOrWhiteSpace(_glyphs[i].Text) ? 0
            : big || char.IsLetterOrDigit(_glyphs[i].Text, 0) || _glyphs[i].Text[0] == '_' ? 1 : 2;
        while (count-- > 0)
        {
            if (motion is 'b' or 'B')
            {
                index = Math.Max(0, index - 1);
                while (index > 0 && Kind(index) == 0) index--;
                var kind = Kind(index);
                while (index > 0 && Kind(index - 1) == kind) index--;
            }
            else if (motion is 'e' or 'E')
            {
                index = Math.Min(_glyphs.Length - 1, index + 1);
                while (index < _glyphs.Length - 1 && Kind(index) == 0) index++;
                var kind = Kind(index);
                while (index < _glyphs.Length - 1 && Kind(index + 1) == kind) index++;
            }
            else
            {
                var kind = Kind(index);
                while (index < _glyphs.Length - 1 && Kind(index) == kind) index++;
                while (index < _glyphs.Length - 1 && Kind(index) == 0) index++;
            }
        }
        return Normalize(_glyphs[index].Offset);
    }
}
