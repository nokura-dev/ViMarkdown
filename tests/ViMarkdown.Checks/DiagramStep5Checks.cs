using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramStep5Checks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(80,100));
        var doc=DiagramTestSession.Document(e);var id=e.DiagramId;
        DiagramInteraction.Do(canvas,"DuplicateSelected");check(doc.Shapes.Count==2,"ショートカットと共通の複製操作");
        DiagramInteraction.Tool(e,"元に戻す");check(doc.Shapes.Count==1,"ツールバーのUndo");
        DiagramInteraction.Tool(e,"やり直す");check(doc.Shapes.Count==2,"ツールバーのRedo");
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e,"CopyShapesAsync",false)!);
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e,"PasteShapesAsync")!);
        check(doc.Shapes.Count==3,"OSクリップボードの専用形式で貼り付け");
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e,"CopyShapesAsync",true)!);
        check(doc.Shapes.Count==2,"OSコピー成功後のカット");
        DiagramInteraction.Tool(e,"元に戻す");DiagramInteraction.Tool(e,"元に戻す");
        check(doc.Shapes.Count==2,"クリップボード操作も履歴で戻せる");
        check(canvas.ContextMenu!.Items.Cast<MenuItem>().Select(m => m.Header)
            .SequenceEqual(new[] { "グループ", "反転", "回転", "重なり順", "整列" }), "右クリックの親メニューを指定順で表示");
        check(!e.GetVisualDescendants().OfType<Button>().Any(b=>AutomationProperties.GetName(b) is "図形を複製" or "図形を削除"),"複製・削除ツールバーボタンは非表示");
        DiagramInteraction.Do(canvas, "SelectAll");
        DiagramInteraction.MenuCommand(canvas, "整列", "左揃え");
        check(doc.Shapes[0].X==doc.Shapes[1].X,"選択図形を左揃え");
        check(DiagramTestSession.Save(e) && e.DiagramId==id,"履歴・整列後も固定IDで保存");
        check(fixture.Session.Editor.Text.Split("diagram://"+id).Length==2,"本文参照の重複なし");
    }
}
