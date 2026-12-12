namespace ViMarkdown;

public enum WorkspaceSearchScope { AllNotes, SelectedNote, CurrentPage }

public sealed record WorkspaceSearchHit(long PageId, long? NoteId, string NoteName, string PageName,
    int LineNumber, int Offset, string LineText, string Keyword);

public static class WorkspaceSearch
{
    public static List<(int Start, int End)> Matches(string text, string keyword)
    {
        var result = new List<(int, int)>();
        if (string.IsNullOrWhiteSpace(keyword)) return result;
        for (var offset = 0; offset <= text.Length - keyword.Length;)
        {
            var relative = FirstMatch(text.AsSpan(offset), keyword);
            if (relative < 0) break;
            var index = offset + relative;
            result.Add((index, index + keyword.Length));
            offset = index + keyword.Length;
        }
        return result;
    }

    private static int FirstMatch(ReadOnlySpan<char> text, string keyword)
        => text.IndexOf(keyword.AsSpan(), StringComparison.OrdinalIgnoreCase);

    public static List<WorkspaceSearchHit> Find(IEnumerable<WorkspaceItem> items, WorkspaceSearchScope scope,
        long? noteId, long? pageId, string keyword, string? currentBody = null)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return [];
        var notes = new Dictionary<long, string>();
        var pages = new List<WorkspaceItem>();
        foreach (var item in items)
        {
            if (item.IsNote) notes.Add(item.Id, item.Name);
            else if (scope == WorkspaceSearchScope.AllNotes ||
                     (scope == WorkspaceSearchScope.SelectedNote ? item.NoteId == noteId : item.Id == pageId))
                pages.Add(item);
        }
        var hits = new List<WorkspaceSearchHit>();
        foreach (var page in pages.OrderBy(p => p.NoteId.HasValue ? notes.GetValueOrDefault(p.NoteId.Value) : "未分類")
                     .ThenBy(p => p.Name).ThenBy(p => p.Id))
        {
            var body = page.Id == pageId && currentBody is not null ? currentBody : page.Body;
            var noteName = page.NoteId.HasValue ? notes.GetValueOrDefault(page.NoteId.Value, "未分類") : "未分類";
            foreach (var (line, start, end, offset) in MatchingLines(body, keyword))
                hits.Add(new(page.Id, page.NoteId, noteName, page.Name, line, offset, body[start..end], keyword));
        }
        return hits;
    }

    internal static int? NearestMatch(string body, string keyword, int lineNumber)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return null;
        int? nearestOffset = null;
        var bestDistance = long.MaxValue;
        foreach (var (line, _, _, offset) in MatchingLines(body, keyword))
        {
            var distance = Math.Abs((long)line - lineNumber);
            if (distance >= bestDistance) break;
            bestDistance = distance;
            nearestOffset = offset;
            if (distance == 0) break;
        }
        return nearestOffset;
    }

    private static IEnumerable<(int Line, int Start, int End, int Offset)> MatchingLines(string body, string keyword)
    {
        var start = 0;
        for (var line = 1; start < body.Length; line++)
        {
            var length = body.AsSpan(start).IndexOfAny('\r', '\n');
            var end = length < 0 ? body.Length : start + length;
            var match = FirstMatch(body.AsSpan(start, end - start), keyword);
            if (match >= 0) yield return (line, start, end, start + match);
            start = end < body.Length && body[end] == '\r' && end + 1 < body.Length && body[end + 1] == '\n'
                ? end + 2 : end + 1;
        }
    }
}
