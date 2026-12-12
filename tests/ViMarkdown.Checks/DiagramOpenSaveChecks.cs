using Avalonia.Controls;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramOpenSaveChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var fixture = new DiagramTestSession();
        var toolbar = fixture.Main.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "ダイアグラム編集"));
        var siblings = ((Panel)toolbar.Parent!).Children.OfType<Button>().ToArray();
        var index = Array.IndexOf(siblings, toolbar);
        check(Equals(siblings[index - 1].Tag, "INSERT (i)") && Equals(siblings[index + 1].Tag, "Undo"), "起動アイコンは挿入モードとUndoの間");
        fixture.Open(); var editor = fixture.Editor; var id = editor.DiagramId;
        check(editor.IsVisible && Guid.TryParseExact(id, "N", out _) && fixture.Store.GetDiagram(id) is null, "起動時にIDを固定するが未編集図面はDBに登録しない");
        DiagramTestSession.Name(editor, " 空図面の保存 ");
        DiagramInteraction.Tool(editor, "保存");
        check(fixture.Store.GetDiagram(id)?.Name == "空図面の保存", "B1の実際の保存ボタンから空図面を保存");
        check(!DiagramTestSession.Field<bool>(editor, "_dirty") && fixture.Store.GetDiagramDraft(id) is null, "保存時の名前正規化イベントを新しい編集にしない");
        DiagramTestSession.Complete(editor.RequestCloseAsync());
        fixture.Open(id);
        check(fixture.Editor.DiagramId == id && DiagramTestSession.Field<TextBox>(fixture.Editor, "_name").Text == "空図面の保存" &&
            DiagramTestSession.Document(fixture.Editor).Shapes.Count == 0, "ViMarkdownから同一IDを再編集できる");
        var existing = fixture.Editor;
        fixture.Open(id);
        check(ReferenceEquals(existing, fixture.Editor), "同じIDは窓を増やさず前面へ戻す");
    }
}
