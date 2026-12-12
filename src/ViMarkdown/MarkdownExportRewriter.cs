using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ViMarkdown;

internal static class MarkdownExportRewriter
{
    public static string Rewrite(string source, Func<string, string> resolve, Func<string, string?>? resolveDiagram)
    {
        var parsed = Markdown.Parse(source, MarkdownPipelines.MarkdownExport);
        var edits = new List<(int Start, int Length, string Value)>();
        if (resolveDiagram is not null) foreach (var block in parsed.Descendants<FencedCodeBlock>().Where(D2Renderer.IsD2))
        {
            var url = resolveDiagram(D2Renderer.Code(block));
            if (url is not null)
            {
                var end = block.Span.End + 1;
                while (end > block.Span.Start && source[end - 1] is '\r' or '\n') end--;
                edits.Add((block.Span.Start, end - block.Span.Start, "![D2](" + url + ")"));
            }
        }
        foreach (var link in parsed.Descendants<LinkInline>())
        {
            var url = link.Url ?? "";
            var converted = resolve(url);
            if (link.Reference is not null)
            {
                // Inline reference uses so exported image URLs point to their media folder.
                var first = link.FirstChild?.Span.Start ?? (link.Span.Start + (link.IsImage ? 2 : 1));
                var last = link.LastChild?.Span.End ?? (first - 1);
                var label = last >= first ? source[first..(last + 1)] : "";
                var title = link.Title is null ? "" : " \"" + link.Title.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                edits.Add((link.Span.Start, link.Span.Length, (link.IsImage ? "!" : "") + "[" + label + "](<" + converted.Replace(">", "%3E").Replace("<", "%3C") + ">" + title + ")"));
            }
            else if (converted != url)
                edits.Add((link.UrlSpan.Start, link.UrlSpan.Length, converted));
        }
        // Remove definitions; all live uses have been converted above.
        foreach (var definition in parsed.Descendants<LinkReferenceDefinition>())
            edits.Add((definition.Span.Start, definition.Span.Length, ""));
        if (edits.Count == 0) return source;
        var result = new StringBuilder(source);
        foreach (var edit in edits.OrderByDescending(e => e.Start)) result.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Value);
        return result.ToString();
    }
}
