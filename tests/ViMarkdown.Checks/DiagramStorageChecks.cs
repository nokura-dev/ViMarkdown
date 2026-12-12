using ViMarkdown;

internal static class DiagramStorageChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var fixture = new DiagramTestSession();
        var store = fixture.Store;
        var id = Guid.NewGuid().ToString("N");
        var doc = DiagramTestSession.Example();
        store.SaveDiagram(id, " 図面 ", doc, create: true);
        check(store.GetDiagram(id) is { Name: "図面", IsDraft: false }, "指定IDで新規登録し名前を正規化");
        var original = store.GetDiagram(id)!.Json;
        doc.Shapes[0].Text = "下書き";
        var draft = new StoredDiagramDraft(id, "未確定の名前", doc.ToJson(), false, null, false, DateTimeOffset.UtcNow);
        store.SaveDiagramDraft(draft);
        check(store.GetDiagram(id)!.Json == original && store.GetDiagram(id)!.Name == "図面", "下書きで本保存・名前を上書きしない");
        check(store.GetDiagramDraft(id)!.Json == draft.Json, "下書きのJSONを保持");
        var newId = Guid.NewGuid().ToString("N");
        var target = new DiagramInsertionTarget(fixture.PageId, 2);
        store.SaveDiagramDraft(new(newId, "", doc.ToJson(), true, target, true, DateTimeOffset.UtcNow));
        check(store.GetDiagram(newId) is null && store.GetDiagramDraft(newId)!.InsertionTarget == target, "新規下書きは図面登録せず挿入先を保持");
        check(!store.Diagrams().Any(d => d.Id == newId), "下書きを内容取込元の一覧に混ぜない");
        check(DiagramTestSession.Rejects(() => store.SaveDiagram("missing", "名前", doc)), "不正IDの更新を拒否");
        check(DiagramTestSession.Rejects(() => store.SaveDiagram(Guid.NewGuid().ToString("N"), "名前", doc)), "存在しないIDを勝手に新規登録しない");
        check(DiagramTestSession.Rejects(() => store.SaveDiagram(id, "", doc)), "空の本保存名を拒否");
        check(DiagramTestSession.Rejects(() => store.SaveDiagramDraft(draft with { Json = "{bad" })) && store.GetDiagramDraft(id)!.Json == draft.Json,
            "不正JSONの下書き更新は既存内容を保持");
        check(DiagramTestSession.Rejects(() => store.SaveDiagramDraft(draft with { ReferencePending = true })), "挿入待ち下書きに挿入先を要求");
        var backup = store.Backup(fixture.DirectoryPath);
        using (var copy = new WorkspaceStore(backup))
            check(copy.GetDiagram(id)!.Json == original && copy.GetDiagramDraft(newId)!.InsertionTarget == target, "WALのバックアップに本保存・下書き・挿入先を保持");
        using (var reopened = new WorkspaceStore(fixture.DatabasePath))
            check(reopened.GetDiagramDraft(id)!.Json == draft.Json, "DB再接続で下書きを保持");
        store.DeleteDiagramDraft(id);
        check(store.GetDiagramDraft(id) is null && store.GetDiagram(id)!.Json == original, "下書き破棄は本保存を変更しない");
        store.Delete(fixture.PageId); store.PermanentlyDelete(fixture.PageId);
        check(store.GetDiagram(id) is not null && store.GetDiagramDraft(newId) is not null, "本文削除では図面と復元用下書きを消さない");
        check(!Directory.EnumerateFiles(fixture.DirectoryPath, "*.png", SearchOption.AllDirectories).Any(), "DB保存でPNGファイルを作らない");
    }
}
