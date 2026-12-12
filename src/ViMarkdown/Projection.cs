using System.Globalization;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Extensions.Tables;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.DefinitionLists;
using Avalonia.Media;

namespace ViMarkdown;

public static class Projection
{
    private static readonly MarkdownPipeline Pipeline = MarkdownPipelines.Projection;
    private static readonly Regex BreakTag = new(@"\A<br[ \t\r\n]*/?>\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<DisplayUnit> Build(string source)
    {
        var output = new List<DisplayUnit>();
        void Add(string text, int start, double size = Typography.Body, bool bold = false,
            bool italic = false, bool code = false, int? codeBlockStart = null)
        {
            for (var offset = 0; offset < text.Length;)
            {
                var end = offset + StringInfo.GetNextTextElementLength(text.AsSpan(offset));
                output.Add(new(text[offset..end], Math.Clamp(start + offset, 0, source.Length),
                    Math.Clamp(start + end, 0, source.Length), size, bold, italic, code, CodeBlockStart: codeBlockStart));
                offset = end;
            }
        }
        void Inline(ContainerInline container, double size, bool bold = false, bool italic = false,
            bool strike = false, string? linkUrl = null, bool renderBreakTags = false,
            bool preserveLeadingTabs = false)
        {
            var firstUnit = output.Count;
            foreach (var node in container)
            {
                switch (node)
                {
                    case LiteralInline literal:
                        Add(literal.Content.ToString(), literal.Span.Start, size, bold, italic);
                        break;
                    case CodeInline code:
                        // The span includes delimiters; content starts after opening backticks.
                        var start = code.Span.Start;
                        while (start < source.Length && source[start] == '`') start++;
                        while (start < code.Span.End && source[start] == ' ' && code.Content.Length > 0
                               && !source.AsSpan(start).StartsWith(code.Content.AsSpan(), StringComparison.CurrentCulture)) start++;
                        Add(code.Content, start, size, bold, italic, true);
                        break;
                    case HtmlInline html when renderBreakTags && BreakTag.IsMatch(html.Tag):
                        output.Add(new("\n", html.Span.Start, html.Span.End + 1, size, bold, italic));
                        break;
                    case LineBreakInline line:
                        // This editor preserves source line breaks even when
                        // Markdown classifies them as soft breaks. Normalize
                        // their display to LF while mapping the entire CRLF.
                        var breakStart = Math.Clamp(line.Span.Start, 0, source.Length);
                        while (breakStart < source.Length && source[breakStart] is not ('\r' or '\n'))
                            breakStart++;
                        var breakEnd = breakStart < source.Length
                            ? LineBreakEnd(breakStart, source.Length) : breakStart;
                        output.Add(new("\n", breakStart, breakEnd, size, bold, italic));
                        if (preserveLeadingTabs)
                        {
                            // Paragraph parsing discards leading tabs on continuation lines.
                            for (var offset = breakEnd; offset < source.Length && source[offset] == '\t'; offset++)
                                Add("\t", offset, size, bold, italic);
                        }
                        break;
                    case EmphasisInline emphasis:
                        Inline(emphasis, size, bold || (emphasis.DelimiterChar != '~' && emphasis.DelimiterCount == 2),
                            italic || (emphasis.DelimiterChar != '~' && emphasis.DelimiterCount == 1),
                            strike || emphasis.DelimiterChar == '~', linkUrl, renderBreakTags, preserveLeadingTabs);
                        break;
                    case LinkInline link when link.IsImage:
                        // An optional Markdown title (including a diagram memo) is source-only.
                        // Resolve the URL alone; never display or synchronize link.Title.
                        output.Add(new("[画像]", link.Span.Start, link.Span.End + 1, size, ImageUrl: link.Url ?? ""));
                        break;
                    case TaskList task:
                        var taskStart = source.IndexOf('[', Math.Clamp(task.Span.Start, 0, source.Length));
                        if (taskStart < 0) taskStart = task.Span.Start;
                        output.Add(new(task.Checked ? "☑" : "☐", taskStart, Math.Min(source.Length, taskStart + 3),
                            Typography.Checkbox, TaskOffset: taskStart));
                        break;
                    case LinkInline link:
                        var url = link.Url;
                        var urlSpan = link.Reference?.UrlSpan ?? link.UrlSpan;
                        // Markdown unescapes the doubled backslash at the start of a UNC path.
                        if (url is not null && url.StartsWith('\\') && !url.StartsWith(@"\\", StringComparison.Ordinal) &&
                            urlSpan.Start >= 0 && urlSpan.Start + 1 < source.Length &&
                            source[urlSpan.Start] == '\\' && source[urlSpan.Start + 1] == '\\')
                            url = "\\" + url;
                        Inline(link, size, bold, italic, strike, url, renderBreakTags, preserveLeadingTabs);
                        break;
                    case ContainerInline nested:
                        Inline(nested, size, bold, italic, strike, linkUrl, renderBreakTags, preserveLeadingTabs);
                        break;
                    default:
                        if (node.Span.Start >= 0 && node.Span.End < source.Length)
                            Add(source[node.Span.Start..(node.Span.End + 1)], node.Span.Start, size);
                        break;
                }
            }
            for (var i = firstUnit; i < output.Count; i++)
            {
                if (i > firstUnit && output[i - 1].TaskOffset.HasValue && output[i].Text == " ")
                    output[i] = output[i] with { Size = Typography.CheckboxSeparator };
                var unit = output[i];
                if ((strike && !unit.Strike) || (linkUrl is not null && unit.LinkUrl is null))
                    output[i] = unit with { Strike = unit.Strike || strike, LinkUrl = unit.LinkUrl ?? linkUrl };
            }
        }
        bool IsTagBreak(DisplayUnit unit) => unit.Text == "\n" &&
            unit.End - unit.Start >= 4 && source[unit.Start] == '<';

        // List container spans can include trailing blank lines. Measure the
        // source gap from the final content block so those lines are not lost.
        int ContentEnd(Block block)
            => block is ContainerBlock { Count: > 0 } container
                ? ContentEnd(container[container.Count - 1]) : block.Span.End + 1;

        int LineBreakEnd(int start, int limit)
            => source[start] == '\r' && start + 1 < limit && source[start + 1] == '\n'
                ? start + 2 : start + 1;

        void AddSourceGap(int start, int end, bool skipTerminator = false)
        {
            start = Math.Clamp(start, 0, source.Length);
            end = Math.Clamp(end, start, source.Length);
            for (var offset = start; offset < end;)
            {
                if (source[offset] is not ('\r' or '\n'))
                {
                    offset++;
                    continue;
                }
                var next = LineBreakEnd(offset, end);
                if (!skipTerminator) output.Add(new("\n", offset, next));
                skipTerminator = false;
                offset = next;
            }
        }

        int BlockEnd(Block block) => block is ListBlock ? ContentEnd(block) : block.Span.End + 1;

        IReadOnlyList<DisplayUnit> PrefixUnits(string prefix, int contentOffset)
        {
            if (!prefix.Contains('│')) return new[] { new DisplayUnit(prefix, contentOffset, contentOffset) };
            var lineStart = contentOffset;
            while (lineStart > 0 && source[lineStart - 1] is not ('\r' or '\n')) lineStart--;
            var cursor = lineStart;
            var result = new List<DisplayUnit>();
            for (var i = 0; i < prefix.Length;)
            {
                if (prefix[i] == '│')
                {
                    while (cursor < contentOffset && source[cursor] is ' ' or '\t') cursor++;
                    if (cursor >= contentOffset || source[cursor] != '>')
                        return new[] { new DisplayUnit(prefix, contentOffset, contentOffset) };
                    result.Add(new("│", cursor, cursor + 1));
                    cursor++;
                    i++;
                }
                else
                {
                    var start = i;
                    while (i < prefix.Length && prefix[i] != '│') i++;
                    var sourceStart = cursor;
                    while (cursor < contentOffset && source[cursor] is ' ' or '\t') cursor++;
                    // Quote padding is visual spacing, not a separate caret stop.
                    result.Add(new(prefix[start..i], sourceStart, sourceStart));
                }
            }
            return result;
        }

        void Blocks(ContainerBlock blocks, string prefix = "")
        {
            Block? previous = null;
            var listIndex = blocks is ListBlock list && int.TryParse(list.OrderedStart, out var number) ? number : 1;
            // Markdig collects reference definitions in a document-level group.
            // Its synthetic span is not a source position: projecting that group
            // as a block can append a newline mapped back to the document start.
            // Merge the actual definitions with the body in source order so both
            // hit testing and source-to-display lookup follow the visible lines.
            var orderedBlocks = blocks.SelectMany(block => block is LinkReferenceDefinitionGroup group
                ? group.Cast<Block>() : new[] { block }).OrderBy(block => block.Span.Start);
            foreach (var block in orderedBlocks)
            {
                if (previous is not null)
                    AddSourceGap(BlockEnd(previous), block.Span.Start, skipTerminator: true);
                else if (blocks is MarkdownDocument)
                    AddSourceGap(0, block.Span.Start);
                var contentStart = output.Count;
                if (block is ThematicBreakBlock)
                    output.Add(new("", block.Span.Start, block.Span.End + 1, Rule: true));
                else if (block is Table table)
                {
                    var rows = new List<IReadOnlyList<IReadOnlyList<DisplayUnit>>>();
                    var pageOutput = output;
                    output = [];
                    foreach (var row in table.OfType<TableRow>())
                    {
                        var cells = new List<IReadOnlyList<DisplayUnit>>();
                        foreach (var cell in row.OfType<TableCell>())
                        {
                            output.Clear();
                            foreach (var paragraph in cell.OfType<LeafBlock>())
                                if (paragraph.Inline is not null)
                                    Inline(paragraph.Inline, Typography.Body, row.IsHeader, renderBreakTags: true);
                            // Pipe-table parsing may include the leading cell space in
                            // inline spans. Align visible literals with their source text.
                            for (var i = 0; i < output.Count; i++)
                            {
                                var unit = output[i];
                                if (unit.Text.Length > 0 && unit.End <= source.Length &&
                                    !source.AsSpan(unit.Start, unit.End - unit.Start).SequenceEqual(unit.Text) &&
                                    unit.Start + 1 + unit.Text.Length <= source.Length &&
                                    source.AsSpan(unit.Start + 1, unit.Text.Length).SequenceEqual(unit.Text))
                                    output[i] = unit with { Start = unit.Start + 1, End = unit.Start + 1 + unit.Text.Length };
                            }
                            if (output.Count == 0) output.Add(new(" ", cell.Span.Start, cell.Span.Start));
                            cells.Add(output.ToArray());
                        }
                        rows.Add(cells);
                    }
                    output = pageOutput;
                    output.Add(new("", block.Span.Start, block.Span.End + 1, Table: rows,
                        Alignments: table.ColumnDefinitions.Select(c => c.Alignment switch {
                            TableColumnAlign.Center => TextAlignment.Center,
                            TableColumnAlign.Right => TextAlignment.Right,
                            _ => TextAlignment.Left }).ToArray()));
                }
                else if (block is HeadingBlock { IsSetext: true, Inline: not null } underlined)
                {
                    // Keep the parser's separation of body text and underline,
                    // but display a dash underline as a standalone horizontal rule.
                    Inline(underlined.Inline, Typography.Body);
                    if (underlined.Level == 2)
                    {
                        var ruleStart = Math.Clamp(block.Span.End, 0, source.Length);
                        while (ruleStart > block.Span.Start && source[ruleStart - 1] is not ('\r' or '\n')) ruleStart--;
                        Add("\n", Math.Max(block.Span.Start, ruleStart - 1));
                        output.Add(new("", ruleStart, block.Span.End + 1, Rule: true));
                    }
                }
                else if (block is LeafBlock { Inline: not null } leaf)
                    Inline(leaf.Inline, block is HeadingBlock h ? (32 - h.Level * 2) * Typography.RichScale : Typography.Body,
                        block is HeadingBlock || block is DefinitionTerm, renderBreakTags: block is ParagraphBlock,
                        preserveLeadingTabs: block is ParagraphBlock && blocks is MarkdownDocument);
                else if (block is FencedCodeBlock d2 && D2Renderer.IsD2(d2))
                    output.Add(new("", block.Span.Start, block.Span.End + 1, D2Code: D2Renderer.Code(d2)));
                else if (block is CodeBlock code)
                {
                    // Empty fences have no backing array for their content lines.
                    for (var i = 0; i < code.Lines.Count; i++)
                    {
                        var line = code.Lines.Lines[i];
                        Add(line.Slice.ToString(), line.Slice.Start, Typography.Code, code: true, codeBlockStart: code.Span.Start);
                        var end = Math.Clamp(line.Slice.End + 1, 0, source.Length);
                        if (end < source.Length && (source[end] is '\r' or '\n'))
                            output.Add(new("\n", end, LineBreakEnd(end, source.Length),
                                CodeBlockStart: code.Span.Start));
                    }
                }
                else if (block is ListBlock listBlock) Blocks(listBlock, prefix);
                else if (block is ListItemBlock item)
                {
                    var marker = blocks is ListBlock { IsOrdered: true } ? $"{listIndex++}. "
                        : item.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList } ? "" : "• ";
                    Blocks(item, prefix + "    ");
                    if (marker.Length == 0)
                    {
                        var task = output.FindIndex(contentStart, unit => unit.TaskOffset.HasValue);
                        if (task >= 0)
                        {
                            var taskStart = output[task].Start;
                            output.RemoveRange(contentStart, task - contentStart);
                            if (prefix.Length > 0)
                                output.InsertRange(contentStart, PrefixUnits(prefix, taskStart));
                        }
                    }
                    else if (output.FindIndex(contentStart, u => u.Text.Trim().Length > 0) >= 0)
                    {
                        // Replace the first continuation indent with the item marker.
                        if (output[contentStart].Text == prefix + "    ") output.RemoveAt(contentStart);
                        var markerEnd = Math.Max(item.Span.Start, output[contentStart].Start);
                        output.Insert(contentStart, new(prefix + marker, item.Span.Start, markerEnd));
                    }
                }
                else if (block is QuoteBlock quote) Blocks(quote, prefix + "│  ");
                else if (block is DefinitionItem definition) Blocks(definition, prefix);
                else if (block is ContainerBlock container) Blocks(container, prefix);
                else if (block.Span.Start >= 0 && block.Span.End < source.Length)
                    Add(source[block.Span.Start..(block.Span.End + 1)], block.Span.Start);
                // Attach the divider to the final heading glyph so wrapping places
                // it below the last visual line without adding source characters.
                if (block is HeadingBlock { IsSetext: false, Level: 1 or 2 } heading && output.Count > contentStart)
                    output[^1] = output[^1] with { HeadingRuleThickness = heading.Level == 1 ? 2 : 1 };
                if (block is LeafBlock && prefix.Length > 0)
                {
                    for (var i = output.Count - 1; i >= contentStart; i--)
                    {
                        var offset = output[i].Start;
                        if (i > contentStart && IsTagBreak(output[i - 1]))
                            output.Insert(i, new(prefix, offset, offset));
                        else if (i == contentStart || output[i - 1].Text.EndsWith('\n'))
                            output.InsertRange(i, PrefixUnits(prefix, offset));
                    }
                }
                // Rules, tables and D2 objects terminate their own visual lines.
                // A trailing HTML break is separate from the source line terminator.
                if (output.Count > contentStart && !output[^1].Rule &&
                    output[^1].D2Code is null && output[^1].Table is null &&
                    (!output[^1].Text.EndsWith('\n') ||
                     block is ParagraphBlock && IsTagBreak(output[^1])))
                {
                    var end = Math.Clamp(block.Span.End + 1, 0, source.Length);
                    while (end < source.Length && source[end] is ' ' or '\t') end++;
                    if (end < source.Length && (source[end] is '\r' or '\n'))
                        output.Add(new("\n", end, LineBreakEnd(end, source.Length)));
                }
                if ((block is HeadingBlock { IsSetext: false, Level: <= 3 } ||
                    block is ListBlock && blocks is not ListItemBlock) && output.Count > contentStart)
                    output[^1] = output[^1] with { BottomSpacing = Typography.HeadingSpacing };
                previous = block;
            }
            if (blocks is MarkdownDocument)
                AddSourceGap(previous is null ? 0 : BlockEnd(previous), source.Length,
                    skipTerminator: previous is not null);
        }
        Blocks(Markdown.Parse(source, Pipeline));
        if (output.Count == 0) output.Add(new(" ", 0, 0));
        return output;
    }
}
