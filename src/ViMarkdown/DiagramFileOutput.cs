using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace ViMarkdown;

public static class DiagramFileOutput
{
    public const int MaxJsonBytes=128*1024*1024;
    public static async Task<DiagramDocument> ReadJsonAsync(string path)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaxJsonBytes)throw new InvalidOperationException("JSONファイルが大きすぎます（上限128MB）。");
        using var buffer=new MemoryStream();var chunk=new byte[65536];int length;
        while((length=await stream.ReadAsync(chunk))>0)
        {
            if(buffer.Length+length>MaxJsonBytes)throw new InvalidOperationException("JSONファイルが大きすぎます（上限128MB）。");
            buffer.Write(chunk,0,length);
        }
        var bytes=buffer.ToArray();var offset=bytes.AsSpan().StartsWith(new byte[]{239,187,191}) ? 3 : 0;
        return DiagramDocument.FromJson(new UTF8Encoding(false,true).GetString(bytes,offset,bytes.Length-offset));
    }
    internal static async Task<bool> ExportJsonAsync(Window owner, string name, string json)
    {
        var safeName = new string(name.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c)
            .Take(80).ToArray()).Trim(' ', '.');
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "JSONを書き出す", SuggestedFileName = (safeName.Length == 0 ? "ダイアグラム" : safeName) + ".json",
            DefaultExtension = "json", ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("ViMarkdownの図面JSON") { Patterns = ["*.json"] }]
        });
        if (file is null || !owner.IsVisible) return false;
        var path = file.TryGetLocalPath() ?? throw new InvalidOperationException("ローカルの出力先を選択してください。");
        Write(path, Encoding.UTF8.GetBytes(json));
        return true;
    }

    // Write beside the target and replace only after success, keeping an existing file on failure.
    public static void Write(string path,byte[] bytes)
    {
        var full=Path.GetFullPath(path);var temporary=Path.Combine(Path.GetDirectoryName(full)!,".vimarkdown-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {stream.Write(bytes);stream.Flush(true);}
            File.Move(temporary,full,true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
