using Avalonia;
using Avalonia.Input;
using ViMarkdown;

internal static class DiagramStep6Checks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var editor=fixture.Editor;var canvas=DiagramInteraction.Canvas(editor);
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(80,100));
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(380,180));
        var doc=DiagramTestSession.Document(editor);var a=doc.Shapes[0];var b=doc.Shapes[1];
        DiagramInteraction.Tool(editor,"接続線");
        DiagramInteraction.Drag(editor,new Point(a.X+a.Width,a.Y+a.Height/2),new Point(b.X,b.Y+b.Height/2));
        check(doc.Connectors.Count==1,"接続ツールの実ドラッグで接続線を作成");
        var line=doc.Connectors[0];
        check(line.Start.ShapeId==a.Id && line.End.ShapeId==b.Id && line.Start.Port=="right" && line.End.Port=="left","実操作で固定ポートへ接続");
        check(DiagramInteraction.Get<bool>(canvas,"ConnectionMode"),"作成後も接続線モードを維持");
        DiagramInteraction.Tool(editor,"選択・移動");
        DiagramTestSession.Text(editor,"申請→承認");check(line.Text=="申請→承認" && line.FontSize==12,"線のラベルを既定の12ptで編集");
        DiagramInteraction.Do(canvas,"AddWaypoint");check(line.Waypoints.Count>0,"中継点を追加");
        var waypoint=line.Waypoints[0];var point=new Point(waypoint.X,waypoint.Y);
        DiagramInteraction.Drag(editor,point,point+new Vector(20,30),RawInputModifiers.Alt);
        check(Math.Abs(line.Waypoints[0].X-point.X-20)<.01 && Math.Abs(line.Waypoints[0].Y-point.Y-30)<.01,"中継点の実ドラッグ編集");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];
        var count=line.Waypoints.Count;DiagramInteraction.Do(canvas,"RemoveWaypoint");check(line.Waypoints.Count==count-1,"中継点を削除");
        var path=DiagramConnectorGeometry.Route(doc,line);
        var handles=new[]{path[0],path[^1]}.Concat(line.Waypoints.Select(DiagramConnectorGeometry.Point)).ToArray();
        var segment=Enumerable.Range(1,path.Count-1).First(n=>(path[n]-path[n-1]).Magnitude()>30 && handles.All(h=>(h-(path[n-1]+(path[n]-path[n-1])*.5)).Magnitude()>10));
        var mid=path[segment-1]+(path[segment]-path[segment-1])*.5;
        var horizontal=Math.Abs(path[segment].Y-path[segment-1].Y)<.01;
        var shift=horizontal ? new Vector(0,20) : new Vector(20,0);
        DiagramInteraction.Drag(editor,mid,mid+shift,RawInputModifiers.Alt);
        check(line.Waypoints.Any(p=>(new Point(p.X,p.Y)-(path[segment-1]+shift)).Magnitude()<.01),"線分ハンドルの実ドラッグで経路を平行移動");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];
        var ends=DiagramConnectorGeometry.Endpoints(doc,line);
        DiagramInteraction.Drag(editor,ends.End,new Point(520,320),RawInputModifiers.Alt);
        check(line.End.ShapeId is null && Math.Abs(line.End.X-520)<.01,"端点のAltドラッグで自由端点へ付け替え");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];check(line.End.ShapeId==b.Id,"端点変更を1回のUndoで戻す");
        DiagramInteraction.Do(canvas,"Redo");check(doc.Connectors[0].End.ShapeId is null,"端点変更をRedo");
        DiagramInteraction.Drag(editor,new Point(520,320),new Point(b.X,b.Y+b.Height/2));
        check(doc.Connectors[0].End.ShapeId==b.Id,"自由端点を別の図形へ再接続");
        DiagramInteraction.Do(canvas,"Undo");
        check(DiagramTestSession.Save(editor),"線入り図面をDBへ保存・本文へ挿入");
        var saved=fixture.Store.GetDiagram(editor.DiagramId)!;check(DiagramDocument.FromJson(saved.Json).Connectors.Count==1,"保存したJSONに線を保持");
        check(DiagramTestSession.Call(fixture.Main,"ResolvePageImage","diagram://"+editor.DiagramId) is byte[]{Length:>100},"線入りの本文PNGを解決");
        var id=editor.DiagramId;DiagramTestSession.Complete(editor.RequestCloseAsync());fixture.Open(id);
        check(DiagramTestSession.Document(fixture.Editor).Connectors[0].Text=="申請→承認","再編集で線とラベルを復元");
    }
}
