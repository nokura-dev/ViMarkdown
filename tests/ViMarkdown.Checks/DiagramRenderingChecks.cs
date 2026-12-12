using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using ViMarkdown;

internal static class DiagramRenderingChecks
{
    public static void Run(Action<bool, string> check)
    {
        var doc = DiagramTestSession.Example("日本語\nメモ");
        var png = DiagramRenderer.RenderPng(doc);
        check(png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "有効なPNGを生成");
        using var bitmap = new Bitmap(new MemoryStream(png));
        check(bitmap.PixelSize == new PixelSize(132, 132), "図形境界と16px余白でトリミング");
        var bytes = Pixels(bitmap);
        var dark = 0; var blue = 0;
        for (var i = 0; i < bytes.Length; i += 4)
        {
            if (bytes[i] < 100 && bytes[i + 1] < 100 && bytes[i + 2] < 100) dark++;
            if (bytes[i] > bytes[i + 2] + 50 && bytes[i + 1] > bytes[i + 2] + 25) blue++;
        }
        check(dark > 200, "PNGに輪郭と文字を描画し空白画像にしない");
        check(blue == 0, "選択枠の青をPNGへ含めない");
        check(bytes[0] == 255 && bytes[1] == 255 && bytes[2] == 255 && bytes[3] == 255, "余白を白で描画");
        doc.Shapes[0].X = -200; doc.Shapes[0].Y = -500;
        using var negative = new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(doc)));
        check(negative.PixelSize == bitmap.PixelSize, "負の座標でも余白付きで描画");
        var large = DiagramTestSession.Example(); large.Shapes.Add(new() { X = 100000 });
        check(DiagramTestSession.Rejects(() => DiagramRenderer.RenderPng(large)), "過大なPNGの確保を拒否");
        using var empty = new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(new())));
        check(empty.PixelSize == new PixelSize(160, 100), "空の図面も表示可能");
        foreach (var (stroke, red, green, blueChannel) in new[]
        {
            ("#1D4ED8", 224, 242, 254), ("#2563EB", 246, 251, 255), ("#555555", 252, 252, 252)
        })
        {
            var colored = new DiagramDocument { Shapes = [new() { StrokeColor = stroke, Text = "" }] };
            using var pixels = SkiaSharp.SKBitmap.Decode(DiagramRenderer.RenderPng(colored));
            var fill = pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);
            check(fill.Red == red && fill.Green == green && fill.Blue == blueChannel && fill.Alpha == 255,
                $"現行色と保存済み旧色の塗りを正しく描画: {stroke} [{fill}]");
        }
        foreach(var size in new[]{new Size(320,60),new Size(60,320),new Size(100,100)})
        {
            var resized=new DiagramDocument{Shapes=[new(){X=0,Y=0,Width=size.Width,Height=size.Height,Text=""}]};
            using var rendered=new Bitmap(new MemoryStream(DiagramRenderer.RenderPng(resized)));
            var pixels=Pixels(rendered);var pw=rendered.PixelSize.Width;
            bool Dark(int x,int y){var index=(y*pw+x)*4;return pixels[index]<128 && pixels[index+1]<128 && pixels[index+2]<128;}
            var vertical=Enumerable.Range(10,14).Count(x=>Dark(x,rendered.PixelSize.Height/2));
            var horizontal=Enumerable.Range(10,14).Count(y=>Dark(pw/2,y));
            check(vertical is >=1 and <=3 && horizontal is >=1 and <=3 && Math.Abs(vertical-horizontal)<=1,"縦横比を変更しても縦・横の線幅を一定に描画: "+size);
        }
        var id = Guid.NewGuid().ToString("N");
        var plain = $"![ダイアグラム](diagram://{id})";
        var memo = $"![ダイアグラム](diagram://{id} \"申請フロー\\\"補足\")";
        var p = Projection.Build(plain).Single(u => u.ImageUrl is not null);
        var m = Projection.Build(memo).Single(u => u.ImageUrl is not null);
        check(p.ImageUrl == m.ImageUrl && !Projection.Build(memo).Any(u => u.Text.Contains("申請フロー")), "任意名称メモを表示せずURLだけで参照");
        check(m.End == memo.Length && DiagramRenderer.IdFromUrl(m.ImageUrl) == id, "名称メモを含む原文全体を画像へ対応づける");
        check(DiagramRenderer.IdFromUrl("asset://" + id) is null && DiagramRenderer.IdFromUrl("diagram://invalid") is null,
            "他の画像参照・不正図面IDを区別");
    }
    private static byte[] Pixels(Bitmap bitmap)
    {
        var stride = bitmap.PixelSize.Width * 4;
        var bytes = new byte[stride * bitmap.PixelSize.Height];
        var memory = Marshal.AllocHGlobal(bytes.Length);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), memory, bytes.Length, stride); Marshal.Copy(memory, bytes, 0, bytes.Length); }
        finally { Marshal.FreeHGlobal(memory); }
        return bytes;
    }
}
