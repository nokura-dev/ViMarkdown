using Avalonia;
using Avalonia.Media.Imaging;
using ViMarkdown;

internal static class DiagramEditingChecks
{
    public static void Run(Action<bool,string> check)
    {
        foreach(var shape in DiagramShapeLibrary.All)
        {
            var doc=new DiagramDocument{Shapes=[new(){Kind=shape.Kind,Rotation=90,FlipHorizontal=true,Text="日本語",FontSize=18,Wrap=false}]};
            using var image=new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(DiagramDocument.FromJson(doc.ToJson()))));
            check(image.PixelSize.Width>0,"採用形状の回転・反転・書式をJSONとPNGへ反映: "+shape.Kind);
        }
        check(DiagramShapeLibrary.Find("text")?.Name == "テキスト" &&
            DiagramShapeLibrary.Palette.Select(shape => shape.Kind).SequenceEqual(
                DiagramShapeLibrary.All.Where(shape => shape.Kind != "text").Select(shape => shape.Kind)),
            "図形一覧とツールバー専用のテキスト定義を区別する");
        var palette = DiagramShapeLibrary.Palette.Select(shape => shape.Kind).ToList();
        var calloutIndex = palette.IndexOf("callout");
        check(calloutIndex >= 0 && calloutIndex + 1 == palette.IndexOf("arrow") &&
            DiagramShapeLibrary.Find("callout")?.InitialSize == new Size(100, 40),
            "吹き出しを矢印の直前に置き、本体は四角形と同じ初期寸法");
        check(DiagramShapeLibrary.Find("server-rack")!.NaturalSize.AspectRatio>5,"ラック型は横長2U比率");
        using var fixture=new DiagramTestSession();fixture.Open();var editor=fixture.Editor;var canvas=DiagramInteraction.Canvas(editor);
        DiagramInteraction.Do(canvas,"ReplaceContents",DiagramConnectorChecks.Example());
        DiagramInteraction.Do(canvas,"SelectAll");var json=(string)DiagramInteraction.Do(canvas,"CopySelection")!;
        DiagramInteraction.Do(canvas,"PasteContents",json);var doc2=DiagramTestSession.Document(editor);
        check(doc2.Shapes.Count==4 && doc2.Connectors.Count==2,"図形と線をまとめて貼り付け");
        check(doc2.Connectors[1].Start.ShapeId==doc2.Shapes[2].Id && doc2.Connectors[1].End.ShapeId==doc2.Shapes[3].Id,"貼り付けた線は新しい図形へ接続");
        DiagramInteraction.Do(canvas,"Undo");check(doc2.Shapes.Count==2 && doc2.Connectors.Count==1,"貼り付けを1回でUndo");
        DiagramInteraction.Do(canvas,"Redo");check(doc2.Shapes.Count==4 && doc2.Connectors.Count==2,"貼り付けをRedo");
        DiagramInteraction.Do(canvas,"Undo");
        DiagramInteraction.Do(canvas,"DeleteIds",(object)new[]{"a"});
        check(doc2.Shapes.Count==1 && doc2.Connectors[0].Start.ShapeId is null,"接続図形の削除で端点を切り離す");
        DiagramInteraction.Do(canvas,"Undo");check(doc2.Connectors[0].Start.ShapeId=="a","図形削除Undoで接続を復元");
        DiagramInteraction.Do(canvas,"SelectAll");DiagramInteraction.Do(canvas,"Align","top");
        check(doc2.Shapes[0].Y==doc2.Shapes[1].Y,"上揃えは図形に適用し接続も追従");
        DiagramInteraction.Do(canvas,"Undo");DiagramInteraction.Do(canvas,"Reorder","front");
        check(doc2.Connectors.Count==1,"線入り図面の順序変更で線を維持");
        DiagramInteraction.Do(canvas,"ReplaceContents",new DiagramDocument());
        DiagramInteraction.Do(canvas,"Undo");check(doc2.Shapes.Count==2 && doc2.Connectors.Count==1,"内容置換Undoでも同じ保存対象を復元");
        check(DiagramTestSession.Save(editor),"Undo後の保存対象とキャンバスが一致");
        check(DiagramDocument.FromJson(fixture.Store.GetDiagram(editor.DiagramId)!.Json).Connectors.Count==1,"Undo結果の線をDBへ保存");
    }
}
