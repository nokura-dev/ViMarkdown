using Avalonia.Controls;
using Microsoft.Data.Sqlite;
using ViMarkdown;

internal static class DiagramLifecycleChecks
{
    public static void Run(Action<bool, string> check)
    {
        using (var f = new DiagramTestSession())
        {
            f.Main.Hide();
            try
            {
                DiagramTestSession.Call(f.Main, "CreateTrayDiagram");
                DiagramTestSession.Pump();
                var editor = f.Editor;
                check(!f.Main.IsVisible && editor.IsVisible && editor.Owner is null,
                    "常駐メニューからメインを表示せず独立したダイアグラムエディタを開く");
                DiagramTestSession.AddRectangle(editor);
                check(DiagramTestSession.Save(editor) && f.Store.GetDiagram(editor.DiagramId) is not null &&
                    !f.Store.Items().Single(p => p.Id == f.PageId).Body.Contains(editor.DiagramId), "常駐メニューから開いた新規図面は単体で保存する");
            }
            finally
            {
                if (DiagramTestSession.Field<DiagramEditorWindow?>(f.Main, "_diagramEditor") is { } editor)
                    DiagramTestSession.Abandon(editor);
                f.Main.Close();
                DiagramTestSession.Pump();
            }
        }
        using (var f = new DiagramTestSession())
        {
            f.Open(); var first = f.Editor; var firstId = first.DiagramId;
            DiagramTestSession.AddRectangle(first);
            f.Open();
            DiagramTestSession.Click(DiagramTestSession.Dialog(first), "キャンセル");
            check(ReferenceEquals(f.Editor, first) && first.IsVisible, "別図面呼び出しの取消は元の編集を保持");
            f.Open(); DiagramTestSession.Click(DiagramTestSession.Dialog(first), "保存しない");
            check(f.Editor.DiagramId != firstId && !first.IsVisible, "別の新規呼び出しは前のIDを流用しない");
            var editor = f.Editor;
            DiagramTestSession.AddRectangle(editor);
            var other = f.Store.Create("別ページ", false, null, "別の本文");
            f.SelectPage(other);
            check(DiagramTestSession.Save(editor) && f.Store.Items().Single(p => p.Id == f.PageId).Body.Contains(editor.DiagramId) &&
                !f.Session.Editor.Text.Contains(editor.DiagramId), "ページ切替後も元ページへだけ参照を挿入");
            var baseline = f.Store.GetDiagram(editor.DiagramId)!.Json;
            DiagramTestSession.Text(editor, "破棄する変更");
            DiagramTestSession.Call(editor, "WriteDraft", false, true);
            var closing = editor.RequestCloseAsync();
            DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "キャンセル"); DiagramTestSession.Complete(closing);
            check(editor.IsVisible && f.Store.GetDiagramDraft(editor.DiagramId) is not null, "終了取消は下書きと編集中の内容を保持");
            closing = editor.RequestCloseAsync(); DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "保存しない");
            DiagramTestSession.Complete(closing);
            check(f.Store.GetDiagramDraft(editor.DiagramId) is null && f.Store.GetDiagram(editor.DiagramId)!.Json == baseline,
                "保存しない場合は下書きのみ破棄し本保存を維持");
        }
        using (var f = new DiagramTestSession())
        {
            f.Open(); var editor = f.Editor;
            DiagramTestSession.Wait(TimeSpan.FromMilliseconds(2200));
            check(f.Store.DiagramDrafts().Count == 0, "未編集の空図面をタイマーで自動登録しない");
            DiagramTestSession.AddRectangle(editor);
            DiagramTestSession.Wait(TimeSpan.FromMilliseconds(2200));
            var draft = f.Store.GetDiagramDraft(editor.DiagramId)!;
            check(draft is not null && f.Store.GetDiagram(editor.DiagramId) is null && !f.Session.Editor.Text.Contains(editor.DiagramId),
                "実タイマーの下書き保存は本保存・本文参照を変更しない");
            DiagramTestSession.Wait(TimeSpan.FromMilliseconds(2200));
            check(f.Store.GetDiagramDraft(editor.DiagramId)!.UpdatedAt == draft!.UpdatedAt, "同内容で下書きの更新時刻を書き換えない");
            f.Main.Close(); DiagramTestSession.Pump();
            DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "キャンセル");
            check(f.Main.IsVisible && editor.IsVisible, "親終了の取消でDBと両ウィンドウを保持");
            f.Main.Close(); DiagramTestSession.Pump();
            DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "保存");
            check(DiagramTestSession.Until(() => !f.Main.IsVisible && !editor.IsVisible), "図面の保存確認後に親の終了を自動再開: root=" + f.Main.IsVisible + ", child=" + editor.IsVisible + ", waiting=" + DiagramTestSession.Field<bool>(f.Main, "_waitingForDiagramClose") + ", confirming=" + DiagramTestSession.Field<bool>(editor, "_confirming") + "/" + DiagramTestSession.Field<TextBlock>(editor, "_status").Text + "/" + DiagramTestSession.Field<TextBlock>(f.Main, "_saveStatus").Text);
            using var reopened = new WorkspaceStore(f.DatabasePath);
            check(reopened.GetDiagram(editor.DiagramId) is not null && reopened.GetDiagramDraft(editor.DiagramId) is null,
                "親終了後に本保存が残り下書きが消える");
        }
        using (var f = new DiagramTestSession())
        {
            f.Open(); var editor = f.Editor;
            DiagramTestSession.AddRectangle(editor); DiagramTestSession.Save(editor);
            DiagramTestSession.Text(editor, "保存失敗しても残す");
            using (var connection = new SqliteConnection("Data Source=" + f.DatabasePath))
            {
                connection.Open(); using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM diagrams"; command.ExecuteNonQuery();
            }
            check(!DiagramTestSession.Save(editor) && editor.IsVisible && f.Store.GetDiagramDraft(editor.DiagramId) is not null,
                "既存レコード消失の保存失敗で編集・下書きを保持");
            var closing = editor.RequestCloseAsync(); DiagramTestSession.Click(DiagramTestSession.Dialog(editor), "保存");
            DiagramTestSession.Complete(closing);
            check(!closing.Result && editor.IsVisible, "保存失敗時に閉じない");
        }
        using (var f = new DiagramTestSession())
        {
            var id = Guid.NewGuid().ToString("N");
            f.Store.SaveDiagram(id, "元図面", DiagramTestSession.Example(), create: true);
            f.Store.SaveDiagramDraft(new(id, "復元候補", DiagramTestSession.Example().ToJson(), false, null, false, DateTimeOffset.UtcNow));
            using (var connection = new SqliteConnection("Data Source=" + f.DatabasePath))
            {
                connection.Open(); using var command = connection.CreateCommand();
                command.CommandText = "UPDATE diagram_drafts SET json='{broken'"; command.ExecuteNonQuery();
            }
            f.Open(id); DiagramTestSession.Click(DiagramTestSession.Dialog(f.Main), "復元");
            check(f.Store.GetDiagramDraft(id)!.Json == "{broken" && DiagramTestSession.Field<DiagramEditorWindow?>(f.Main, "_diagramEditor") is null,
                "壊れた下書きは復元失敗しても削除・上書きしない");
        }
    }
}
