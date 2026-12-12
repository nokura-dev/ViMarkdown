namespace ViMarkdown;

internal static class OfficeExport
{
    public static async Task<MarkdownExportResult> WriteAsync(string destination, IReadOnlyList<WorkspaceItem> pages,
        Func<string, byte[]?> imageResolver, Func<string, D2Result>? d2Resolver, string? noteName,
        string extension, Action<Stream, string, string, string> writeDocument)
    {
        // The Markdown media collector prepares the assets and diagnostic reports
        // used by both Office formats. Only the finished documents reach the destination.
        var stage = Path.Combine(Path.GetTempPath(), "ViMarkdown-" + extension[1..] + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var collected = d2Resolver is null
                ? await MarkdownExport.WriteAsync(stage, pages, imageResolver, pageMediaDirectories: false,
                    noteName: noteName, renderDiagrams: true)
                : MarkdownExport.Write(stage, pages, imageResolver, d2Resolver, pageMediaDirectories: false,
                    noteName: noteName, renderDiagrams: true);
            Directory.CreateDirectory(destination);
            using var output = new ExportOutput(destination);
            var pageFiles = new Dictionary<long, string>();
            var errorReports = new Dictionary<long, string>();
            foreach (var page in pages)
            {
                var fileName = ExportFileNames.Allocate(destination, page, extension,
                    reserveErrorReport: collected.ErrorReports.ContainsKey(page.Id), noteName: noteName);
                pageFiles.Add(page.Id, fileName);
                var markdown = File.ReadAllText(Path.Combine(stage, collected.PageFiles[page.Id]));
                using var stream = output.CreateFile(fileName);
                writeDocument(stream, page.Name, markdown, stage);
            }
            foreach (var (pageId, sourceName) in collected.ErrorReports)
            {
                var text = File.ReadAllText(Path.Combine(stage, sourceName));
                var body = text[(text.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];
                var reportName = Path.GetFileNameWithoutExtension(pageFiles[pageId]) + "_error.txt";
                output.WriteText(reportName, "対象ファイル:\n" + pageFiles[pageId] + "\n\n" + body);
                errorReports.Add(pageId, reportName);
            }
            output.Commit();
            return collected with { Directory = destination, PageFiles = pageFiles, ErrorReports = errorReports };
        }
        finally
        {
            Directory.Delete(stage, true);
        }
    }
}
