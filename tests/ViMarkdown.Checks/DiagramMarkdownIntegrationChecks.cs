using ViMarkdown;

internal static class DiagramMarkdownIntegrationChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var fixture = new DiagramTestSession();
        fixture.Open(); var first = fixture.Editor; var id = first.DiagramId;
        DiagramTestSession.AddRectangle(first); DiagramTestSession.Text(first, "申請受付");
        check(DiagramTestSession.Save(first), "図形を本保存して本文へ挿入");
        var body = fixture.Session.Editor.Text;
        check(body.Split("diagram://" + id).Length == 2, "初回保存の参照は1つ");
        check(DiagramTestSession.Call(fixture.Main, "ResolvePageImage", "diagram://" + id) is byte[] { Length: > 100 }, "本文用のPNGをJSONから解決");
        DiagramTestSession.Text(first, "更新した申請受付");
        check(DiagramTestSession.Save(first) && fixture.Session.Editor.Text == body, "再編集で本文参照を追加しない");
        DiagramTestSession.Complete(first.RequestCloseAsync());
        DiagramTestSession.Call(fixture.Main, "SwitchMode", EditorMode.Insert, false);
        fixture.Session.Editor.CaretOffset = fixture.Session.Editor.Text.Length;
        fixture.Open(); var second = fixture.Editor; var secondId = second.DiagramId;
        check(secondId != id, "新しい行からの呼び出しは別のID");
        var task = DiagramTestSession.Import(second);
        DiagramTestSession.Click(DiagramTestSession.Dialog(second), "取り込む");
        DiagramTestSession.Click(DiagramTestSession.Dialog(second), "取り込む"); DiagramTestSession.Complete(task);
        check(DiagramTestSession.Save(second) && fixture.Session.Editor.Text.Contains(secondId) && fixture.Session.Editor.Text.Contains(id),
            "報告された操作順でも新しい行の図面へ内容を取り込める");
        DiagramTestSession.Text(second, "新しい行だけの編集"); DiagramTestSession.Save(second);
        check(DiagramDocument.FromJson(fixture.Store.GetDiagram(id)!.Json).Shapes.Single().Text == "更新した申請受付", "新規参照の編集が元図面へ波及しない");
    }
}
