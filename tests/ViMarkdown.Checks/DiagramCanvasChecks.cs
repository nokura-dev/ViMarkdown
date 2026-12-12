using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ViMarkdown;

internal static class DiagramCanvasChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var fixture = new DiagramTestSession(); fixture.Open();
        var editor = fixture.Editor;
        DiagramTestSession.AddRectangle(editor);
        var canvas = DiagramTestSession.Field<Control>(editor, "_canvas");
        var doc = DiagramTestSession.Document(editor);
        check(doc.Shapes.Count == 1 && doc.Shapes[0] is { Width: 100, Height: 40, FontSize: 12 },
            "四角形をパレット操作で初期寸法・文字サイズで追加");
        DiagramTestSession.Text(editor, "文字\n入力");
        check(doc.Shapes[0].Text == "文字\n入力", "選択図形の文字を入力欄から更新");
        var before = new Point(doc.Shapes[0].X, doc.Shapes[0].Y);
        var hit = before + new Vector(35, doc.Shapes[0].Height / 2);
        DiagramInteraction.Drag(editor, hit, hit + new Vector(44, 31), RawInputModifiers.Alt);
        check(Math.Abs(doc.Shapes[0].X - before.X - 44) < .01 && Math.Abs(doc.Shapes[0].Y - before.Y - 31) < .01,
            "Altでスナップを解除し、ポインター操作で四角形を自由移動");
        DiagramTestSession.AddRectangle(editor);
        check(doc.Shapes.Count == 2 && doc.Shapes.Select(s => s.Id).Distinct().Count() == 2, "追加ごとに図形IDを分離");
        var blank = canvas.TranslatePoint(new Point(15, 15), editor)!.Value;
        editor.MouseDown(blank, MouseButton.Left); editor.MouseUp(blank, MouseButton.Left); DiagramTestSession.Pump();
        check(!DiagramTestSession.Field<TextBox>(editor, "_shapeText").IsEnabled, "空白クリックで選択と文字入力を解除");
        check(DiagramTestSession.Save(editor), "移動と文字を保存できる");
        var saved = DiagramDocument.FromJson(fixture.Store.GetDiagram(editor.DiagramId)!.Json);
        check(saved.Shapes.Count == 2 && saved.Shapes[0].Text == "文字\n入力" && saved.Shapes[0].X == doc.Shapes[0].X,
            "操作結果がJSONへ保持される");

        var rangeDiagram = new DiagramDocument
        {
            Shapes = [new() { Id = "inside", X = 60, Y = 60, Width = 40, Height = 40 },
                new() { Id = "overlap", X = 130, Y = 60, Width = 80, Height = 40 }]
        };
        DiagramInteraction.Do(canvas, "ReplaceContents", rangeDiagram);
        DiagramTestSession.Pump();
        var start = new Point(40, 40);
        var end = new Point(160, 120);
        var selected = DiagramTestSession.Field<HashSet<string>>(canvas, "_selected");
        DiagramInteraction.Drag(editor, start, end);
        check(selected.SetEquals(["inside"]), "左から右の範囲選択は完全に入った図形だけを選ぶ");
        DiagramInteraction.Drag(editor, end, start);
        check(selected.SetEquals(["inside", "overlap"]), "右から左の範囲選択は一部が重なる図形も選ぶ");
    }
}
