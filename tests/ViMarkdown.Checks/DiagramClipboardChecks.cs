using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramClipboardChecks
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
        var clipboard = e.Clipboard!;
        var selection = clipboard.TryGetValueAsync(DataFormat.CreateStringApplicationFormat("ViMarkdown.DiagramSelection"));
        DiagramTestSession.Complete(selection);
        check(selection.Result is { } copied && DiagramDocument.FromJson(copied).Shapes.Count == 1,
            "コピーは選択した図形の編集用データを提供する");
        var pngFormat = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsMacOS() ? "public.png" :
            OperatingSystem.IsWindows() ? "PNG" : "image/png");
        if (OperatingSystem.IsMacOS())
        {
            var png = clipboard.TryGetValueAsync(pngFormat);
            DiagramTestSession.Complete(png);
            using var bitmap = new Bitmap(new MemoryStream(png.Result!));
            check(bitmap.PixelSize == new PixelSize(264, 144), "編集用データと同時に2倍のPNGを提供する");
        }
        else
        {
            var bitmap = clipboard.TryGetBitmapAsync();
            DiagramTestSession.Complete(bitmap);
            check(bitmap.Result?.PixelSize == new PixelSize(264, 144), "編集用データと同時に2倍の画像を提供する");
        }
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e,"PasteShapesAsync")!);
        check(doc.Shapes.Count==3,"OSクリップボードの専用形式で貼り付け");
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e,"CopyShapesAsync",true)!);
        check(doc.Shapes.Count==2,"OSコピー成功後のカット");
        DiagramInteraction.Tool(e,"元に戻す");DiagramInteraction.Tool(e,"元に戻す");
        check(doc.Shapes.Count==2,"クリップボード操作も履歴で戻せる");
        check(canvas.ContextMenu!.Items.Cast<MenuItem>().Select(m => m.Header)
            .SequenceEqual(new[] { "図形変更", "グループ", "反転", "回転", "重なり順", "整列" }),
            "図形変更を含む右クリックメニューを指定順で表示");
        check(!e.GetVisualDescendants().OfType<Button>().Any(b=>AutomationProperties.GetName(b) is "図形を複製" or "図形を削除"),"複製・削除ツールバーボタンは非表示");
        DiagramInteraction.Do(canvas, "SelectAll");
        DiagramInteraction.MenuCommand(canvas, "整列", "左揃え");
        check(doc.Shapes[0].X==doc.Shapes[1].X,"選択図形を左揃え");
        check(DiagramTestSession.Save(e) && e.DiagramId==id,"履歴・整列後も固定IDで保存");
        check(fixture.Session.Editor.Text.Split("diagram://"+id).Length==2,"本文参照の重複なし");

        using var source = new RenderTargetBitmap(new PixelSize(1600, 800));
        using var stream = new MemoryStream();
        source.Save(stream);
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(pngFormat, stream.ToArray()));
        DiagramTestSession.Complete(clipboard.SetDataAsync(transfer));
        DiagramTestSession.Complete((Task)DiagramTestSession.Call(e, "PasteShapesAsync")!);
        var image = doc.Shapes.SingleOrDefault(shape => shape.Kind == "image");
        check(image is { Width: 1280, Height: 640, AssetId: { } assetId } &&
            doc.Assets[assetId].Bitmap.PixelSize == new PixelSize(1280, 640),
            "外部PNGを図面画像として貼り付け、縦横比を保って幅1280pxへ縮小する");
        check(!DiagramTestSession.Field<TextBox>(e, "_shapeText").IsEnabled, "貼り付けた画像では文字入力欄を無効にする");
        DiagramInteraction.Tool(e, "元に戻す");
        check(doc.Shapes.All(shape => shape.Kind != "image"), "外部画像の貼り付けを1回で取り消す");
    }
}
