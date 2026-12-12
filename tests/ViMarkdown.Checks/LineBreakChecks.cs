using Avalonia;
using Avalonia.Input;
using ViMarkdown;

internal static class LineBreakChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var newline in new[] { "\n", "\r\n", "\r" })
        {
            var single = "前の段落" + newline + "次の段落";
            var paragraph = "前の段落" + newline + newline + "次の段落";
            var repeated = "前の段落" + newline + "  " + newline + newline + newline + "次の段落";
            using var lines = new RichTextLayout(Projection.Build(single), 1000);
            using var spaced = new RichTextLayout(Projection.Build(paragraph), 1000);
            var repeatedUnits = Projection.Build(repeated);
            using var expanded = new RichTextLayout(repeatedUnits, 1000);
            var next = paragraph.IndexOf("次の段落", StringComparison.Ordinal);
            var nextBounds = spaced.CaretBounds(next);
            check(nextBounds.Y > lines.CaretBounds(single.IndexOf("次の段落", StringComparison.Ordinal)).Y,
                "空白行は通常の行間に加えて段落間の余白を作る");
            check(expanded.CaretBounds(repeated.IndexOf("次の段落", StringComparison.Ordinal)).Y > nextBounds.Y &&
                expanded.Text == "前の段落\n\n\n\n次の段落",
                "原文の連続空行は空白文字だけの行も含め、一行ずつ表示する");
            check(spaced.HitTest(new Point(nextBounds.X + 0.1, nextBounds.Center.Y)) == next &&
                spaced.SelectionBounds(0, paragraph.Length).Count >= 2,
                "段落余白を挟んでもクリックとビジュアル選択が原文に対応");
            check(repeatedUnits.Where(unit => unit.Text == "\n")
                .All(unit => repeated[unit.Start..unit.End] == newline), "各表示改行は個別の原文改行に対応する");
        }
        using (var code = new RichTextLayout(Projection.Build("```\n最初\n\n\n最後\n```"), 1000))
            check(code.Text.Contains("最初\n\n\n最後"), "コードブロック内の連続空白行はそのまま保持");
        const string tabbed = "\n\n前の行\n\t次の行\n\n";
        var tabbedUnits = Projection.Build(tabbed);
        using (var tabbedLayout = new RichTextLayout(tabbedUnits, 1000))
        {
            var tab = tabbedUnits.Single(unit => unit.Text == "\t");
            check(tab.Start == tabbed.IndexOf('\t') && tab.End == tab.Start + 1 &&
                tabbedLayout.Text == "\n\n前の行\n    次の行\n\n",
                "段落冒頭と末尾の空行、継続行の先頭タブを原文位置に対応させて表示");
        }

        foreach (var newline in new[] { "\n", "\r\n", "\r" })
            foreach (var suffix in new[] { "", "  ", "\\" })
            {
                var source = "日本語 **English**" + suffix + newline + "次の行です";
                var units = Projection.Build(source);
                using var layout = new RichTextLayout(units, 2000);
                check(layout.Text.Contains("English\n次の行です"), "通常改行と明示改行をリッチ表示でも保持");
                var second = source.IndexOf("次の行", StringComparison.Ordinal);
                var firstBounds = layout.CaretBounds(0);
                var secondBounds = layout.CaretBounds(second);
                check(secondBounds.Y > firstBounds.Y && Math.Abs(firstBounds.X - secondBounds.X) < 0.01,
                    "幅に余裕があっても原文の次行を行頭へ配置");
                check(units.Any(unit => unit.Text == "\n" && unit.Start == second - newline.Length && unit.End == second),
                    "改行の原文範囲はLF/CRLF/CR全体と対応");
                check(layout.HitTest(new Point(secondBounds.X + 0.1, secondBounds.Center.Y)) == second,
                    "改行後のクリック位置が原文の次行先頭と対応");
                check(layout.SelectionBounds(0, source.Length).Count >= 2, "改行をまたぐ選択は複数行を表示");
                check(layout.MoveVertical(0, 1) == second && layout.MoveVertical(second, -1) == 0,
                    "原文改行をまたぐ上下移動");
            }

        foreach (var (source, expected) in new[]
        {
            ("上段<br>下段", "上段\n下段"),
            ("- 上段<BR/>下段", "• 上段\n    下段"),
            ("3. 上段<br />下段", "3. 上段\n    下段"),
            ("> 上段<br>下段", "│  上段\n│  下段"),
            ("| 上段<br>下段 |\n| --- |\n| 上段<br />下段 |", "上段\n下段")
        })
        {
            var units = Projection.Build(source);
            var table = units.FirstOrDefault(unit => unit.Table is not null)?.Table;
            var runs = table is null ? new[] { units } : table.SelectMany(row => row);
            foreach (var run in runs)
            {
                check(string.Concat(run.Select(unit => unit.Text)).StartsWith(expected, StringComparison.Ordinal),
                    $"改行後の表示と継続行の接頭辞 {source}");
                var lineBreak = run.Single(unit => unit.Text == "\n" && unit.Start < source.Length &&
                    source[unit.Start] == '<');
                check(source[lineBreak.Start..lineBreak.End].StartsWith("<br", StringComparison.OrdinalIgnoreCase) &&
                    source[lineBreak.End - 1] == '>' && source[lineBreak.End..].StartsWith("下段", StringComparison.Ordinal),
                    $"改行がタグ全体の原文範囲に対応する {source}");
                using var layout = new RichTextLayout(units, 1000);
                var first = lineBreak.Start - "上段".Length;
                var next = layout.CaretBounds(lineBreak.End);
                check(next.Y > layout.CaretBounds(first).Y &&
                    layout.HitTest(new Point(next.X + 0.1, next.Center.Y)) == lineBreak.End &&
                    layout.SelectionBounds(first, lineBreak.End + "下段".Length).Select(rect => rect.Y).Distinct().Count() == 2,
                    $"クリックと選択範囲が改行後の表示位置に対応する {source}");
            }
        }

        foreach (var (source, literal) in new[]
        {
            ("A \\<br> B", "<br>"), ("A `<br>` B", "<br>"), ("A &lt;br&gt; B", "&lt;br&gt;"),
            ("# A<br>B", "<br>"), ("```\nA<br>B\n```", "<br>")
        })
            check(string.Concat(Projection.Build(source).Select(unit => unit.Text)).Contains(literal),
                $"エスケープ、コード、見出しのタグは文字として表示する {source}");
        check(string.Concat(Projection.Build("A<br>\n\nB").Select(unit => unit.Text)) == "A\n\n\nB",
            "段落末尾のタグは段落の区切りに加えて改行する");

        using var session = new EditorSession();
        const string paragraphWithTag = "上<br>下";
        session.Reset(paragraphWithTag);
        var firstLine = session.Rich.CaretBounds.Y;
        session.Key(PhysicalKey.J);
        check(session.Rich.Caret == 5 && session.Rich.CaretBounds.Y > firstLine && session.Rich.SelectionRanges is null,
            "ノーマルモードのjでタグの直後へ表示行を移動する");
        session.Key(PhysicalKey.K);
        session.Keys("vj");
        check(session.Rich.SelectionRanges is [(0, 6)] && session.Rich.Caret == 5 && session.Rich.CaretBounds.Y > firstLine &&
            session.Editor.Text == paragraphWithTag, "ビジュアルモードで改行をまたいで選択し、原文を保持する");
    }
}
