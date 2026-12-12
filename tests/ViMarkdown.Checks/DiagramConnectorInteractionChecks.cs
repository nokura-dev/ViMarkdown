using Avalonia;
using Avalonia.Input;
using ViMarkdown;

internal static class DiagramConnectorInteractionChecks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var editor=fixture.Editor;var canvas=DiagramInteraction.Canvas(editor);
        DiagramInteraction.Do(canvas, "SetZoom", 1d, default(Point));
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(80,100));
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(380,180));
        var doc=DiagramTestSession.Document(editor);var a=doc.Shapes[0];var b=doc.Shapes[1];
        DiagramInteraction.Tool(editor,"接続線");
        DiagramInteraction.Drag(editor,new Point(a.X+a.Width,a.Y+a.Height/2),new Point(b.X,b.Y+b.Height/2));
        check(doc.Connectors.Count==1,"接続ツールの実ドラッグで接続線を作成");
        var line=doc.Connectors[0];
        DiagramStructureChecks.Select(editor, line.Id);
        var properties = DiagramTestSession.Field<Avalonia.Controls.StackPanel>(editor, "_connectorProperties");
        var propertyLabels = properties.Children.OfType<Avalonia.Controls.TextBlock>().Select(label => label.Text);
        check(properties.IsVisible && propertyLabels.SequenceEqual(new[]
        {
            "接続線の種類", "始点の矢印", "終点の矢印", "線の太さ", "線種"
        }), "接続線には現在の属性欄だけを表示し、経路や色を旧欄から編集しない");
        check(line.Start.ShapeId==a.Id && line.End.ShapeId==b.Id && line.Start.Port=="right" && line.End.Port=="left","実操作で固定ポートへ接続");
        check(DiagramInteraction.Get<bool>(canvas,"ConnectionMode"),"作成後も接続線モードを維持");
        DiagramInteraction.Tool(editor,"選択・移動");
        DiagramTestSession.Text(editor,"申請→承認");check(line.Text=="申請→承認" && line.FontSize==12,"線のラベルを既定の12ptで編集");
        var path=DiagramConnectorGeometry.Route(doc,line);
        var mid=path[1]+(path[2]-path[1])*.5;
        DiagramInteraction.Drag(editor,mid,mid+new Vector(20,30),RawInputModifiers.Alt);
        var adjusted=DiagramConnectorGeometry.Route(doc,line);
        check(adjusted.Count==4 && Math.Abs(adjusted[1].X-path[1].X-20)<.01 &&
            Math.Abs(adjusted[1].Y-path[1].Y)<.01,"中央ハンドルは中央線分を直角方向に移動");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];
        var ends=DiagramConnectorGeometry.Endpoints(doc,line);
        DiagramInteraction.Drag(editor,ends.End,new Point(520,320),RawInputModifiers.Alt);
        check(line.End.ShapeId is null && Math.Abs(line.End.X-520)<.01,"端点のAltドラッグで自由端点へ付け替え");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];check(line.End.ShapeId==b.Id,"端点変更を1回のUndoで戻す");
        DiagramInteraction.Do(canvas,"Redo");check(doc.Connectors[0].End.ShapeId is null,"端点変更をRedo");
        DiagramInteraction.Drag(editor,new Point(520,320),new Point(b.X,b.Y+b.Height/2));
        check(doc.Connectors[0].End.ShapeId==b.Id,"自由端点を別の図形へ再接続");
        line=doc.Connectors[0];
        DiagramInteraction.Do(canvas,"EditConnector",(Action<DiagramConnector>)(c=>
        {
            c.Start.Port="top";
            c.End.Port="top";
            c.Waypoints=
            [
                new(){X=a.X+a.Width/2,Y=a.Y-40},
                new(){X=b.X+b.Width/2,Y=a.Y-40}
            ];
        }));
        var start=DiagramConnectorGeometry.Endpoints(doc,line).Start;
        DiagramInteraction.Drag(editor,start,new Point(a.X+a.Width,a.Y+a.Height/2));
        var reconnected=DiagramConnectorGeometry.Route(doc,line);
        check(line.Start.ShapeId==a.Id && line.Start.Port=="right" && line.End.Port=="top",
            "同じ図形の上辺から右辺へ始点を付け替え");
        check(line.Waypoints.Count==0 && reconnected[1].X>reconnected[0].X &&
            reconnected[1].Y==reconnected[0].Y,"旧中継点を解除し右辺から外向きに接続");
        DiagramInteraction.Do(canvas,"Undo");line=doc.Connectors[0];
        check(line.Start.Port=="top" && line.Waypoints.Count==2,"付け替えのUndoで元の接続点と中継点を復元");
        DiagramInteraction.Do(canvas,"Undo");
        line=doc.Connectors[0];
        path=DiagramConnectorGeometry.Route(doc,line);
        var body=path[0]+(path[1]-path[0])*.5;
        var offset=new Vector(20,-40);
        bool Translated(DiagramConnector c)
        {
            var moved=DiagramConnectorGeometry.Route(doc,c);
            return moved.Count==path.Count && moved.Zip(path,(actual,original)=>
                (actual-(original+offset)).Magnitude()<.01).All(matches=>matches);
        }
        DiagramInteraction.Drag(editor,body,body+offset);
        check(line.Start.ShapeId is null && line.End.ShapeId is null && Translated(line),
            "線本体のドラッグは接続を外して全線分を平行移動");
        DiagramInteraction.Do(canvas,"Undo");
        line=doc.Connectors[0];
        DiagramInteraction.Drag(editor,body,body+offset,RawInputModifiers.Control);
        check(doc.Connectors.Count==2 && line.Start.ShapeId==a.Id && line.End.ShapeId==b.Id,
            "Ctrlドラッグで元の線の両端の接続を保持する");
        check(doc.Connectors[^1].Start.ShapeId is null && doc.Connectors[^1].End.ShapeId is null &&
            Translated(doc.Connectors[^1]), "Ctrlドラッグで線だけを複製すると自由端点で同じ経路を平行移動する");
        DiagramInteraction.Do(canvas,"Undo");
        check(doc.Connectors.Count==1,"線の複製と移動を一度のUndoで戻す");

        foreach (var kind in new[]{"rectangle","text"})
        {
            DiagramInteraction.Do(canvas,"AddShape",kind,(Point?)new Point(200,280));
            var original=doc.Shapes[^1];
            var center=DiagramRenderer.VisualBounds(original).Center;
            var shapeCount=doc.Shapes.Count;
            foreach (var pressModifiers in new[]{RawInputModifiers.Control,RawInputModifiers.None})
            {
                if (pressModifiers == RawInputModifiers.None)
                    DiagramInteraction.Drag(editor,center,center);
                DiagramInteraction.Drag(editor,center,center+offset,RawInputModifiers.Control|RawInputModifiers.Alt,
                    pressModifiers|RawInputModifiers.Alt);
                var duplicate=doc.Shapes[^1];
                check(doc.Shapes.Count==shapeCount+1 && duplicate.Id!=original.Id && duplicate.Kind==kind &&
                    Math.Abs(duplicate.X-original.X-offset.X)<.01 && Math.Abs(duplicate.Y-original.Y-offset.Y)<.01,
                    $"押下時の修飾キーが {pressModifiers} でもドラッグ開始時にCtrlがあれば複製: {kind}");
                DiagramInteraction.Do(canvas,"Undo");
                check(doc.Shapes.Count==shapeCount,"図形の複製と移動を一度のUndoで戻す: "+kind);
            }
            DiagramInteraction.Do(canvas,"Undo");
        }
        check(DiagramTestSession.Save(editor),"線入り図面をDBへ保存・本文へ挿入");
        var saved=fixture.Store.GetDiagram(editor.DiagramId)!;check(DiagramDocument.FromJson(saved.Json).Connectors.Count==1,"保存したJSONに線を保持");
        check(DiagramTestSession.Call(fixture.Main,"ResolvePageImage","diagram://"+editor.DiagramId) is byte[]{Length:>100},"線入りの本文PNGを解決");
        var id=editor.DiagramId;DiagramTestSession.Complete(editor.RequestCloseAsync());fixture.Open(id);
        check(DiagramTestSession.Document(fixture.Editor).Connectors[0].Text=="申請→承認","再編集で線とラベルを復元");
    }
}
