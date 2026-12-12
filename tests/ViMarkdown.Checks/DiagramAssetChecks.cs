using System.Text;
using SkiaSharp;
using Avalonia.Media.Imaging;
using ViMarkdown;

internal static class DiagramAssetChecks
{
    public static readonly byte[] Svg=Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='80' height='40'><rect width='80' height='40' fill='red'/></svg>");
    public static void Run(Action<bool,string> check)
    {
        var svg=DiagramAsset.Read(Svg,"image/svg+xml");check(svg.Bitmap.PixelSize.Width==80 && svg.Bitmap.PixelSize.Height==40,"SVGをインメモリ描画");
        using var pngStream=new MemoryStream();svg.Bitmap.Save(pngStream);var png=pngStream.ToArray();
        var raster=DiagramAsset.Read(png,"image/png");check(raster.Bitmap.PixelSize==svg.Bitmap.PixelSize,"PNG読込");
        using var image=SKImage.FromEncodedData(png);using var jpeg=image.Encode(SKEncodedImageFormat.Jpeg,90);
        check(DiagramAsset.Read(jpeg.ToArray(),"image/jpeg").Bitmap.PixelSize==svg.Bitmap.PixelSize,"JPEG読込");
        foreach(var invalid in new[]{"<svg xmlns='http://www.w3.org/2000/svg'><image href='file:///tmp/private.png'/></svg>","<!DOCTYPE svg SYSTEM 'file:///tmp/private'><svg/>","<svg><style>@import url(https://example.com/a);</style></svg>","<svg><script/></svg>"})
            check(DiagramTestSession.Rejects(()=>DiagramAsset.Read(Encoding.UTF8.GetBytes(invalid),"image/svg+xml")),"外部参照・非対応のSVGを拒否");
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);
        DiagramInteraction.Do(canvas,"AddImage",Svg,"image/svg+xml");var doc=DiagramTestSession.Document(e);
        check(doc.Shapes.Single().Kind=="image" && doc.Assets.Count==1,"画像を図面のJSON正本へ埋め込み");
        DiagramInteraction.Do(canvas,"DuplicateSelected");check(doc.Shapes.Count==2 && doc.Assets.Count==1,"同じ素材の複製は画像を重複保存しない");
        var json=doc.ToJson();check(DiagramDocument.FromJson(json).Assets.Single().Value.Mime=="image/svg+xml","元SVGをDB用JSONに保持");
        using var bitmap=new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(doc)));check(bitmap.PixelSize.Width>80,"画像を本文用PNGへ描画");
        DiagramInteraction.Do(canvas,"SelectAll");DiagramInteraction.Do(canvas,"DeleteSelected");check(doc.Assets.Count==0,"未使用画像を本体から整理");
        DiagramInteraction.Do(canvas,"Undo");check(doc.Shapes.Count==2 && doc.Assets.Count==1,"Undoで画像本体も復元");
        check(DiagramTestSession.Save(e),"外部ファイル非依存で本保存");
        var bad=DiagramDocument.FromJson(json);bad.Assets.First().Value.Data="broken";check(DiagramTestSession.Rejects(()=>bad.ToJson()),"破損素材を保存前に拒否");
        bad=DiagramDocument.FromJson(json);bad.Shapes[0].AssetId="missing";check(DiagramTestSession.Rejects(()=>bad.ToJson()),"欠落画像参照を拒否");
    }
}
