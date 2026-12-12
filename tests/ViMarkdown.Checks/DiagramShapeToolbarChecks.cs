using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramShapeToolbarChecks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);
        check(DiagramInteraction.Get<double>(canvas, "Zoom") == 2, "新規図面の初期表示は200%");
        DiagramInteraction.Do(canvas,"AddShape","server-rack",(Point?)new Point(80,100));
        DiagramInteraction.MenuCommand(canvas, "回転", "時計回り90°");
        DiagramInteraction.MenuCommand(canvas, "反転", "水平");
        DiagramTestSession.Text(e,"サーバー");check(DiagramTestSession.Save(e),"採用図形を配置・変形・文字入力して保存");
        var shape=DiagramDocument.FromJson(fixture.Store.GetDiagram(e.DiagramId)!.Json).Shapes.Single();
        check(shape.Kind=="server-rack" && shape.Rotation==90 && shape.FlipHorizontal && shape.Text=="サーバー","形状・回転・反転・文字を保持");
        var zoom = e.GetVisualDescendants().OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "表示倍率");
        zoom.SelectedItem = "150%";
        DiagramTestSession.Pump();
        check(DiagramInteraction.Get<double>(canvas, "Zoom") == 1.5, "ステータスバーから初期値200%を150%へ変更");
        DiagramInteraction.Tool(e, "全体表示");
        check(DiagramTestSession.Save(e), "全体表示後も本保存可能");

        DiagramInteraction.Do(canvas, "ReplaceContents", DiagramConnectorChecks.Example());
        DiagramInteraction.Do(canvas, "SelectAll");
        void SelectColor(string label, string name)
        {
            var selector = e.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => AutomationProperties.GetName(box) == label);
            selector.SelectedItem = selector.Items.Single(item =>
                Equals(item!.GetType().GetProperty("Name")!.GetValue(item), name));
            DiagramTestSession.Pump();
        }
        SelectColor("図形色", "青");
        SelectColor("文字色", "赤");
        check(DiagramTestSession.Save(e), "図形と接続線に共通のツールバーから色を設定して保存");
        var colored = DiagramDocument.FromJson(fixture.Store.GetDiagram(e.DiagramId)!.Json);
        check(colored.Shapes.All(node => node is { StrokeColor: "#1D4ED8", TextColor: "#9E1B32" }) &&
            colored.Connectors.Single() is { Color: "#1D4ED8", LabelColor: "#9E1B32" },
            "図形と接続線の輪郭・文字の色をそれぞれJSONに保持");
    }
}
