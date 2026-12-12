using System.Text;
using DocumentFormat.OpenXml.Packaging;
using ViMarkdown;

internal static class DiagramExportChecks
{
    public static void Run(Action<bool,string> check)
    {
        var root=Path.Combine(Path.GetTempPath(),"ViMarkdown-diagram-export-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var doc=DiagramConnectorChecks.Example();
            var normal=DiagramRenderer.RenderPng(doc);
            var file=Path.Combine(root,"diagram.json");DiagramFileOutput.Write(file,new UTF8Encoding(false).GetBytes(doc.ToJson()));
            var read=DiagramFileOutput.ReadJsonAsync(file);DiagramTestSession.Complete(read);
            check(read.Result.Connectors.Single().Start.ShapeId==read.Result.Shapes[0].Id,"外部JSONで接続参照を保持");
            DiagramFileOutput.Write(file,new UTF8Encoding(false).GetBytes(new DiagramDocument().ToJson()));
            var replacement=DiagramFileOutput.ReadJsonAsync(file);DiagramTestSession.Complete(replacement);
            check(replacement.Result.Shapes.Count==0,"既存JSONの置換書き出し");
            var occupied=Path.Combine(root,"folder.json");Directory.CreateDirectory(occupied);
            var failed=false;try{DiagramFileOutput.Write(occupied,normal);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){failed=true;}
            check(failed,"出力先がフォルダなら失敗");
            check(Directory.Exists(occupied) && !Directory.GetFiles(root,".vimarkdown-*.tmp").Any(),"出力失敗でも既存先を保持して一時ファイルを整理");
            using var fixture=new DiagramTestSession();var id=Guid.NewGuid().ToString("N");fixture.Store.SaveDiagram(id,"export",doc,true);
            var missing=Guid.NewGuid().ToString("N");var url="diagram://"+id;
            byte[]? Resolve(string source)=>DiagramTestSession.Call(fixture.Main,"ResolveExportImage",source) as byte[];
            var page=new WorkspaceItem(301,null,"図面",false,$"本文\n\n![ダイアグラム]({url} \"名称メモ\")\n\n![欠落](diagram://{missing})\n");
            var md=MarkdownExport.Write(Path.Combine(root,"md"),[page],Resolve);
            var text=File.ReadAllText(Path.Combine(md.Directory,md.PageFiles[page.Id]));
            check(!text.Contains("diagram://") && text.Contains("名称メモ") && md.Images==2,"MarkdownはPNG相対参照へ変換し原文メモを保持");
            check(md.DiagramErrors.Count==1 && md.ErrorReports.Count==1 && File.ReadAllText(Path.Combine(md.Directory,md.ErrorReports[page.Id])).Contains(missing),"欠落図面は代替画像と原因レポートへ出力");
            var one=page with {Body=$"![ダイアグラム]({url})"};
            var docx=DocxExport.WriteAsync(Path.Combine(root,"docx"),[one],Resolve);DiagramTestSession.Complete(docx);
            var xlsx=XlsxExport.WriteAsync(Path.Combine(root,"xlsx"),[one],Resolve);DiagramTestSession.Complete(xlsx);
            using var word = WordprocessingDocument.Open(Path.Combine(docx.Result.Directory, docx.Result.PageFiles[one.Id]), false);
            using var excel = SpreadsheetDocument.Open(Path.Combine(xlsx.Result.Directory, xlsx.Result.PageFiles[one.Id]), false);
            var wordImage = word.MainDocumentPart!.ImageParts.SingleOrDefault();
            var excelImage = excel.WorkbookPart!.WorksheetParts.Single().DrawingsPart?.ImageParts.SingleOrDefault();
            check(IsDiagramImage(wordImage, normal), "docxに生成した図面PNGを埋め込む");
            check(IsDiagramImage(excelImage, normal), "xlsxに生成した図面PNGを埋め込む");
        }
        finally{Directory.Delete(root,true);}
    }

    private static bool IsDiagramImage(ImagePart? part, byte[] expectedPng)
    {
        if (part?.ContentType != "image/png") return false;
        using var stream = part.GetStream();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray().AsSpan().SequenceEqual(expectedPng);
    }
}
