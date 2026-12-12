using Avalonia.Controls;
using ViMarkdown;

internal static class DiagramDraftRecoveryChecks
{
    public static void Run(Action<bool, string> check)
    {
        using (var f = new DiagramTestSession())
        {
            f.Open(); var editor = f.Editor; var id = editor.DiagramId;
            DiagramTestSession.AddRectangle(editor); DiagramTestSession.Text(editor, "異常終了から復元する内容");
            DiagramTestSession.Wait(TimeSpan.FromMilliseconds(2200));
            check(f.Store.GetDiagramDraft(id)?.InsertionTarget?.PageId == f.PageId, "自動保存が新規図面と元ページを保持");
            // Abrupt termination model: close native resources without save/discard or draft deletion.
            DiagramTestSession.Abandon(editor); f.Main.Close(); DiagramTestSession.Pump();
            using var restarted = new EditorSession(f.DatabasePath);
            var picker = DiagramTestSession.Dialog(restarted.Window);
            check(picker.Title == "未保存の図面を復元", "次回起動が未確定下書きを検出");
            DiagramTestSession.Click(picker, "後で");
            var offer = (Task)DiagramTestSession.Call(restarted.Window, "OfferDiagramRecoveryAsync", false)!;
            DiagramTestSession.Click(DiagramTestSession.Dialog(restarted.Window), "復元"); DiagramTestSession.Complete(offer);
            var restored = DiagramTestSession.Field<DiagramEditorWindow>(restarted.Window, "_diagramEditor");
            check(restored.DiagramId == id && DiagramTestSession.Document(restored).Shapes.Single().Text == "異常終了から復元する内容",
                "IDとJSONを維持して復元");
            check(!restarted.Editor.Text.Contains(id), "復元だけでは本文へ参照を追加しない");
            check(DiagramTestSession.Save(restored) && restarted.Editor.Text.Split("diagram://" + id).Length == 2,
                "復元した新規図面の明示保存で参照を一度だけ挿入");
            var store = DiagramTestSession.Field<WorkspaceStore>(restarted.Window, "_store");
            check(store.GetDiagramDraft(id) is null && store.GetDiagram(id) is not null, "確定後に下書きを削除");
            restarted.Window.Close(); DiagramTestSession.Pump();
        }
        var pendingId = Guid.NewGuid().ToString("N");
        var memo = $"![ダイアグラム](diagram://{pendingId} \"手入力メモ\")\n";
        using (var f = new DiagramTestSession((store, page) =>
        {
            var doc = DiagramTestSession.Example("保存途中");
            store.SaveDiagram(pendingId, "図面", doc, create: true);
            store.Save(page, memo);
            store.SaveDiagramDraft(new(pendingId, "図面", doc.ToJson(), true, new(page, 0), true, DateTimeOffset.UtcNow));
        }))
        {
            DiagramTestSession.Click(DiagramTestSession.Dialog(f.Main), "復元");
            check(DiagramTestSession.Save(f.Editor), "本文挿入後・下書き削除前の状態から復元して確定");
            check(f.Session.Editor.Text == memo && f.Store.GetDiagramDraft(pendingId) is null, "参照を重複させず任意名称メモも維持");
        }
    }
}
