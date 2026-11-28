using Avalonia;
using ViMarkdown;

internal static class DiagramStep7Checks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);var id=e.DiagramId;
        DiagramInteraction.Do(canvas,"AddShape","container",(Point?)new Point(40,40));var doc=DiagramTestSession.Document(e);var owner=doc.Shapes.Single();
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(80,100));var node=doc.Shapes[^1];
        DiagramTestSession.Text(e,"仕様");DiagramInteraction.Do(canvas,"AssignContainer",owner.Id,0);
        DiagramInteraction.Do(canvas,"AddImage",DiagramAssetChecks.Svg,"image/svg+xml");var image=doc.Shapes[^1];DiagramInteraction.Do(canvas,"AssignContainer",owner.Id,0);
        DiagramStructureChecks.Select(e,node.Id,image.Id);DiagramInteraction.Do(canvas,"GroupSelected");var group=doc.Shapes.Single(s=>s.Kind=="group");
        check(group.ParentId==owner.Id && doc.Shapes.Count(s=>s.GroupId==group.Id)==2,"コンテナ内の図形・画像をグループ化");
        check(DiagramTestSession.Save(e),"階層・図形・画像を明示保存");
        DiagramStructureChecks.Select(e,owner.Id);DiagramTestSession.Field<Avalonia.Controls.CheckBox>(e,"_collapsed").IsChecked=true;DiagramTestSession.Pump();
        check(owner.Collapsed && !DiagramStructure.Visible(doc,image),"実プロパティ操作で折りたたみ");
        DiagramTestSession.Call(e,"WriteDraft",false,true);var draft=fixture.Store.GetDiagramDraft(id);
        check(draft is not null && DiagramDocument.FromJson(draft.Json).Assets.Count==1,"画像・構造を下書きにも保持");
        check(DiagramTestSession.Save(e) && fixture.Store.GetDiagramDraft(id) is null,"本保存で下書きを確定");
        check(DiagramTestSession.Call(fixture.Main,"ResolvePageImage","diagram://"+id) is byte[]{Length:>100},"折りたたみ表示を本文PNGへ解決");
        DiagramTestSession.Complete(e.RequestCloseAsync());fixture.Open(id);var restored=DiagramTestSession.Document(fixture.Editor);
        check(restored.Assets.Count==1 && restored.Shapes.Single(s=>s.Kind=="container").Collapsed,"再編集で素材と折りたたみを復元");
        check(restored.Shapes.Single(s=>s.Kind=="rectangle").Text=="仕様","再編集で図形の文字を復元");
        DiagramTestSession.Complete(fixture.Editor.RequestCloseAsync());
        foreach(var kind in new[]{"container","horizontal-lanes","vertical-lanes"})
        {
            var offscreen=new DiagramDocument{Shapes=[new(){Id="outside",Kind=kind,X=-132,Y=-1744,Width=556,Height=424}]};
            var diagramId=Guid.NewGuid().ToString("N");fixture.Store.SaveDiagram(diagramId,"画面外の構造図",offscreen,create:true);
            fixture.Open(diagramId);var opened=fixture.Editor;var surface=DiagramInteraction.Canvas(opened);
            var topLeft=(Point)DiagramInteraction.Do(surface,"ToWorld",new Point(0,0))!;
            var bottomRight=(Point)DiagramInteraction.Do(surface,"ToWorld",new Point(Math.Max(1,surface.Bounds.Width-270),surface.Bounds.Height))!;
            check(new Rect(topLeft,bottomRight).Inflate(.01).Contains(DiagramRenderer.ContentBounds(DiagramTestSession.Document(opened))),"Vi側から負座標の構造図を開いて可視範囲へ収める: "+kind);
            check(!DiagramTestSession.Field<bool>(opened,"_dirty") && DiagramTestSession.Document(opened).Shapes[0].Y==-1744,"初期表示の調整で座標・未保存状態を変更しない: "+kind);
            DiagramTestSession.Complete(opened.RequestCloseAsync());
        }
    }
}
