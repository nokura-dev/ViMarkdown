using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramStep4Checks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);
        DiagramInteraction.Do(canvas,"AddShape","server-rack",(Point?)new Point(80,100));
        DiagramInteraction.MenuCommand(canvas, "回転", "時計回り90°");
        DiagramInteraction.MenuCommand(canvas, "反転", "水平");
        DiagramTestSession.Text(e,"サーバー");check(DiagramTestSession.Save(e),"採用図形を配置・変形・文字入力して保存");
        var shape=DiagramDocument.FromJson(fixture.Store.GetDiagram(e.DiagramId)!.Json).Shapes.Single();
        check(shape.Kind=="server-rack" && shape.Rotation==90 && shape.FlipHorizontal && shape.Text=="サーバー","形状・回転・反転・文字を保持");
        var zoom = e.GetVisualDescendants().OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "表示倍率");
        zoom.SelectedItem = "200%";
        DiagramTestSession.Pump();
        check(DiagramInteraction.Get<double>(canvas, "Zoom") == 2, "ステータスバーからズーム倍率を変更");
        DiagramInteraction.Tool(e, "全体表示");
        check(DiagramTestSession.Save(e), "全体表示後も本保存可能");
    }
}
