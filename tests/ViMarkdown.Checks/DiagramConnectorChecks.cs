using Avalonia;
using Avalonia.Media.Imaging;
using ViMarkdown;

internal static class DiagramConnectorChecks
{
    public static DiagramDocument Example() => new()
    {
        Shapes=[new(){Id="a",X=40,Y=80},new(){Id="b",X=360,Y=200}],
        Connectors=[new(){Id="c",Start=new(){ShapeId="a",Port="right"},End=new(){ShapeId="b",Port="left"},Text="応答"}]
    };
    public static void Run(Action<bool,string> check)
    {
        var doc=Example();var c=doc.Connectors[0];var json=doc.ToJson();
        check(DiagramDocument.FromJson(json).Connectors[0].Text=="応答","接続先・ラベルをJSON往復");
        foreach(var version in new[]{1,2})
        {
            var old=new DiagramDocument{SchemaVersion=version,Shapes=[new()]};var id=old.Shapes[0].Id;
            var restored=DiagramDocument.FromJson(old.ToJson());check(restored.SchemaVersion==4 && restored.Shapes[0].Id==id,"旧版をID保持で移行: "+version);
        }
        foreach(var change in new Action<DiagramConnector>[]
        {
            c=>c.Start.ShapeId="missing",c=>c.Id="a",c=>c.Width=double.NaN,c=>c.Width=0,c=>c.Width=21,c=>c.Color="#GG0000",
            c=>c.Kind="curve",c=>c.LineStyle="unknown",c=>c.EndArrow="bad",c=>c.Start.Port="bad",c=>c.End.X=double.PositiveInfinity,
            c=>c.Waypoints=[new(){X=double.NaN}],c=>c.Waypoints=Enumerable.Range(0,129).Select(_=>new DiagramPoint()).ToList()
        })
        {
            var invalid=DiagramDocument.FromJson(json);change(invalid.Connectors[0]);check(DiagramTestSession.Rejects(()=>invalid.ToJson()),"不正コネクタを拒否");
        }
        var endpoints=DiagramConnectorGeometry.Endpoints(doc,c);
        check(Math.Abs(endpoints.Start.X-140)<.01 && Math.Abs(endpoints.End.X-360)<.01,"固定接続点は図形の辺上");
        doc.Shapes[0].X+=60;doc.Shapes[0].Width=140;doc.Shapes[0].Rotation=90;
        var moved=DiagramConnectorGeometry.Endpoints(doc,c);
        check(Math.Abs(moved.Start.X-170)<.01 && Math.Abs(moved.Start.Y-200)<.01,"移動・寸法・回転に追従");
        c.Start.Port="auto";var auto=DiagramConnectorGeometry.Endpoints(doc,c);doc.Shapes[1].Y=-200;
        check((DiagramConnectorGeometry.Endpoints(doc,c).Start-auto.Start).Magnitude()>20,"動的接続は相手位置で変化");
        c.Waypoints=[new(){X=250,Y=50},new(){X=250,Y=100}];
        var route=DiagramConnectorGeometry.Route(doc,c);
        check(Enumerable.Range(1,route.Count-1).All(i=>Math.Abs(route[i].X-route[i-1].X)<.001 || Math.Abs(route[i].Y-route[i-1].Y)<.001),
            "既存の中継点を持つ直角線も全線分が水平・垂直");
        c.Kind="straight";check(DiagramConnectorGeometry.Route(doc,c).Count==4,"保存済みの直線は中継点を通る");
        var oldPorts = Example();
        oldPorts.Connectors[0].Start.Port = "top-35";
        oldPorts.Connectors[0].End.Port = "bottom-65";
        var restoredPorts = DiagramDocument.FromJson(oldPorts.ToJson());
        var portEndpoints = DiagramConnectorGeometry.Endpoints(restoredPorts, restoredPorts.Connectors[0]);
        check((portEndpoints.Start - new Point(70, 80)).Magnitude() < .01 &&
            (portEndpoints.End - new Point(430, 300)).Magnitude() < .01,
            "旧ポートIDを保持したまま現行の30%・70%の接続位置へ追従する");
        var oldA=doc.Shapes[0].Id;doc.ReassignIds();
        check(doc.Shapes[0].Id!=oldA && c.Start.ShapeId==doc.Shapes[0].Id && c.End.ShapeId==doc.Shapes[1].Id,"内容取込のID再発行で接続先を再対応");
        using var png=new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(doc)));
        check(png.PixelSize.Width>300 && png.PixelSize.Height>300,"線・図形・ラベル全体をPNGに含める");
        var free=new DiagramDocument{Connectors=[new(){Start=new(){X=-50,Y=-20},End=new(){X=200,Y=150},Text="自由線"}]};
        foreach(var style in new[]{"solid","dash","dot"})foreach(var arrow in new[]{"none","arrow","triangle","diamond","circle"})
        {
            free.Connectors[0].LineStyle=style;free.Connectors[0].StartArrow=free.Connectors[0].EndArrow=arrow;
            check(DiagramRenderer.RenderPng(free).Length>100,"自由線のPNG: "+style+"/"+arrow);
        }
        var vertical=Example();
        var source=vertical.Shapes[0];var target=vertical.Shapes[1];var arrowLine=vertical.Connectors[0];
        arrowLine.Start.Port="bottom";arrowLine.End.Port="top";
        target.X=source.X;target.Y=source.Y+source.Height+30;
        check(DiagramConnectorGeometry.Route(vertical,arrowLine).Count==2,"縦に揃った接続線は直線");
        target.X+=120;
        var bent=DiagramConnectorGeometry.Route(vertical,arrowLine);
        check(bent.Count==4 && bent[0].Y<bent[1].Y && bent[1].Y==bent[2].Y && bent[2].Y<bent[3].Y,
            "図形の横移動で短い間隔でも突き出しのない直角線に切り替える");
        target.X=source.X;
        check(DiagramConnectorGeometry.Route(vertical,arrowLine).Count==2,"図形を戻すと直線に復帰");
        var duplicate=Example();duplicate.Connectors.Add(duplicate.Connectors[0]);check(DiagramTestSession.Rejects(()=>duplicate.ToJson()),"線の重複IDを拒否");
    }
}
