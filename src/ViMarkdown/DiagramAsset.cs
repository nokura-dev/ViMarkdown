using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Svg.Skia;

namespace ViMarkdown;

public sealed class DiagramAsset
{
    public string Mime { get; set; } = "image/png";
    public string Data { get; set; } = "";
    private string? _loadedData,_loadedMime;
    private Bitmap? _bitmap;
    [JsonIgnore] public Bitmap Bitmap { get { Load();return _bitmap!; } }
    private string? _idData,_idMime,_id;
    public string Id()
    {
        if(_idData!=Data || _idMime!=Mime){_id=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Mime+":"+Data)));_idData=Data;_idMime=Mime;}
        return _id!;
    }
    public bool IsValid(string id)
    {
        try {if(Data.Length>24_000_000 || Id()!=id)return false;Load();return true;}
        catch(Exception ex) when(ex is not OutOfMemoryException){return false;}
    }
    private void Load()
    {
        if(_loadedData==Data && _loadedMime==Mime && _bitmap is not null)return;
        if(Data.Length>24_000_000)throw new FormatException("画像は16MBまでです。");
        var bytes=Convert.FromBase64String(Data);
        if(bytes.Length>16_000_000)throw new FormatException("画像は16MBまでです。");
        Bitmap bitmap;
        if(Mime=="image/svg+xml")
        {
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16_000_000};
            using var reader=XmlReader.Create(new MemoryStream(bytes),settings);var doc=XDocument.Load(reader);
            if(doc.Root?.Name.LocalName!="svg")throw new FormatException("SVG形式ではありません。");
            foreach(var e in doc.Descendants())
            {
                if(e.Name.LocalName is "script" or "foreignObject")throw new FormatException("スクリプトや外部HTMLを含むSVGには対応していません。");
                foreach(var a in e.Attributes().Where(a=>a.Name.LocalName is "href" or "src"))
                    if(!a.Value.StartsWith('#') && !a.Value.StartsWith("data:image/png;base64,",StringComparison.OrdinalIgnoreCase) && !a.Value.StartsWith("data:image/jpeg;base64,",StringComparison.OrdinalIgnoreCase))throw new FormatException("SVGの外部参照には対応していません。画像を埋め込んでください。");
            }
            var source=doc.ToString();
            if(source.Contains("@import",StringComparison.OrdinalIgnoreCase) || source.Contains('\\') || Regex.Matches(source,@"url\s*\(\s*['"" ]*([^)'"" ]+)",RegexOptions.IgnoreCase).Any(m=>!m.Groups[1].Value.StartsWith('#')))throw new FormatException("SVGの外部スタイル参照には対応していません。");
            using var svg=new SKSvg();using var stream=new MemoryStream(Encoding.UTF8.GetBytes(source));
            var picture=svg.Load(stream) ?? throw new FormatException("SVGを描画できません。");
            var bounds=picture.CullRect;
            if(!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) || bounds.Width<=0 || bounds.Height<=0 || bounds.Width>8192 || bounds.Height>8192 || bounds.Width*bounds.Height>32_000_000)throw new FormatException("画像の寸法が大きすぎます。");
            using var image=new SKBitmap((int)Math.Ceiling(bounds.Width),(int)Math.Ceiling(bounds.Height));
            using(var canvas=new SKCanvas(image)){canvas.Clear(SKColors.Transparent);canvas.Translate(-bounds.Left,-bounds.Top);canvas.DrawPicture(picture);}
            using var encoded=image.Encode(SKEncodedImageFormat.Png,100);using var png=encoded.AsStream();bitmap=new Bitmap(png);
        }
        else
        {
            if(Mime is not ("image/png" or "image/jpeg"))throw new FormatException("PNG・JPEG・SVGを選択してください。");
            using var stream=new MemoryStream(bytes);using var codec=SKCodec.Create(stream);
            if(codec is null || codec.Info.Width>8192 || codec.Info.Height>8192 || (long)codec.Info.Width*codec.Info.Height>32_000_000)throw new FormatException("画像を読み込めないか、寸法が大きすぎます。");
            bitmap=new Bitmap(new MemoryStream(bytes));
        }
        // Keep the bitmap alive with the model; drawing commands may outlive this render call.
        _bitmap=bitmap;_loadedData=Data;_loadedMime=Mime;
    }
    public static DiagramAsset Read(byte[] bytes,string mime)
    {
        var asset=new DiagramAsset{Mime=mime,Data=Convert.ToBase64String(bytes)};
        asset.Load();return asset;
    }
}
