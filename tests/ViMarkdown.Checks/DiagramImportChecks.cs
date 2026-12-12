using Avalonia.Controls;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramImportChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var fixture = new DiagramTestSession();
        var sourceId = Guid.NewGuid().ToString("N");
        var original = DiagramTestSession.Example("流用する内容");
        fixture.Store.SaveDiagram(sourceId, "取り込み元", original, create: true);
        fixture.Open(); var editor = fixture.Editor; var targetId = editor.DiagramId;
        DiagramTestSession.Name(editor, "取り込み先");
        DiagramTestSession.AddRectangle(editor); DiagramTestSession.Text(editor, "元の編集");
        var task = DiagramTestSession.Import(editor);
        DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "キャンセル"); DiagramTestSession.Complete(task);
        check(DiagramTestSession.Document(editor).Shapes[0].Text == "元の編集", "元選択の取消で編集中の内容を保持");
        task = DiagramTestSession.Import(editor);
        var picker = DiagramTestSession.Dialog(editor);
        check(picker.Title == "他の図面から内容を取り込む", "指定された取り込み画面名");
        check(picker.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.UniformGrid>().Any(panel=>panel.Columns==4),"取り込み元は4列グリッドで表示");
        check(picker.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text==sourceId),"プレビューの下に図面IDを表示");
        DiagramTestSession.Click(picker, "取り込む");
        DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "キャンセル"); DiagramTestSession.Complete(task);
        check(DiagramTestSession.Document(editor).Shapes[0].Text == "元の編集", "置換確認の取消で内容を保持");
        task = DiagramTestSession.Import(editor);
        DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "取り込む");
        DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "取り込む"); DiagramTestSession.Complete(task);
        var imported = DiagramTestSession.Document(editor).Shapes.Single();
        check(imported.Text == "流用する内容" && imported.Id != original.Shapes[0].Id, "内容のみ独立コピーし図形IDを分離");
        check(editor.DiagramId == targetId && DiagramTestSession.Field<TextBox>(editor, "_name").Text == "取り込み先", "図面ID・図面名を維持");
        check(fixture.Store.GetDiagram(targetId) is null, "取り込みだけでは新規図面を本保存しない");
        DiagramTestSession.Text(editor, "取り込み先だけ変更");
        check(DiagramTestSession.Save(editor), "取り込み先IDへ保存");
        check(DiagramDocument.FromJson(fixture.Store.GetDiagram(sourceId)!.Json).Shapes.Single().Text == "流用する内容", "元図面を変更しない");
        check(fixture.Session.Editor.Text.Contains(targetId) && !fixture.Session.Editor.Text.Contains(sourceId), "本文は取り込み先IDへ紐づく");
        var savedTarget = fixture.Store.GetDiagram(targetId)!.Json;
        task = DiagramTestSession.Import(editor);
        picker = DiagramTestSession.Dialog(editor);
        check(picker.GetVisualDescendants().OfType<ListBox>().Single().Items.OfType<StoredDiagram>().All(d => d.Id != targetId),
            "編集中の図面自身を取り込み元へ提示しない");
        DiagramTestSession.Click(picker, "取り込む");
        DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "取り込む"); DiagramTestSession.Complete(task);
        check(editor.DiagramId == targetId && fixture.Store.GetDiagram(targetId)!.Json == savedTarget,
            "既存図面への再取り込みでも保存先を変えず、明示保存までは本保存を維持");
    }
}
