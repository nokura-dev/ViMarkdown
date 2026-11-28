using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private bool _dialogOpen;
    private bool IsDialogActive => _dialogOpen || _confirming;

    private MenuItem[] BuildFileMenus() =>
    [
        new MenuItem
        {
            Header = "取り込み",
            ItemsSource = new[]
            {
                FileMenuItem("他の図面から内容を取り込む", ImportAsync),
                FileMenuItem("画像挿入（PNG・JPEG・SVG）", InsertDiagramImageAsync),
                FileMenuItem("JSONから内容を取り込む", ImportJsonAsync)
            }
        },
        new MenuItem { Header = "出力", ItemsSource = new[] { FileMenuItem("JSONを書き出す", ExportJsonAsync) } }
    ];

    private static MenuItem FileMenuItem(string label, Func<Task> execute)
    {
        var item = new MenuItem { Header = label };
        item.Click += async (_, _) => await execute();
        return item;
    }

    private Task ImportAsync() => RunDialogOperationAsync("図面の取り込み失敗: ", async () =>
    {
        var diagrams = _store.Diagrams().Where(d => d.Id != _id && !d.IsDraft).ToList();
        if (diagrams.Count == 0)
        {
            _status.Text = "取り込める他の図面がありません";
            return;
        }
        var selected = await DiagramPicker.ShowAsync(this, diagrams, "他の図面から内容を取り込む", "取り込む");
        if (selected?.Diagram is not StoredDiagram choice) return;
        var (name, imported) = ReadDiagram(choice.Id);
        imported.ReassignIds();
        _ = DiagramRenderer.RenderPng(imported);
        if (!await ConfirmReplacementAsync($"「{name}」の内容を取り込みます。\n図面名は変更しません。保存するまで確定しません。")) return;
        _canvas.ReplaceContents(imported);
        MarkDirty();
        _status.Text = $"「{name}」の内容を取り込みました（未保存）";
    });

    private Task ImportJsonAsync() => RunDialogOperationAsync("JSONの取り込み失敗: ", async () =>
    {
        var path = await ChooseLocalFileAsync("JSONから内容を取り込む",
            new FilePickerFileType("ViMarkdownの図面JSON") { Patterns = ["*.json"] },
            "ローカルのJSONを選択してください。");
        if (path is null) return;
        var imported = await DiagramFileOutput.ReadJsonAsync(path);
        // Validate rendering before asking to replace the current content.
        _ = DiagramRenderer.RenderPng(imported);
        if (!await ConfirmReplacementAsync("JSONの図形・接続線・画像を取り込みます。\n図面ID・図面名・本文参照は変更しません。\n保存するまで本文には反映しません。")
            || _editorClosed) return;
        imported.ReassignIds();
        _canvas.ReplaceContents(imported);
        _status.Text = "JSONの内容を取り込みました（未保存）";
    });

    private Task InsertDiagramImageAsync() => RunDialogOperationAsync("画像の挿入失敗: ", async () =>
    {
        var path = await ChooseLocalFileAsync("図面へ画像を挿入",
            new FilePickerFileType("画像") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.svg"] },
            "ローカル画像を選択してください。");
        if (path is null) return;
        if (new FileInfo(path).Length > 16_000_000) throw new InvalidOperationException("画像は16MBまでです。");
        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => throw new FormatException("PNG・JPEG・SVGを選択してください。")
        };
        _canvas.AddImage(await File.ReadAllBytesAsync(path), mime);
    });

    private Task ExportJsonAsync() => RunDialogOperationAsync("JSONの書き出し失敗: ", async () =>
    {
        if (await DiagramFileOutput.ExportJsonAsync(this, _name.Text ?? "", _document.ToJson()))
            _status.Text = "JSONを書き出しました";
    });

    private async Task RunDialogOperationAsync(string failurePrefix, Func<Task> operation)
    {
        if (IsDialogActive) return;
        _dialogOpen = true;
        try { await operation(); }
        catch (Exception ex) { _status.Text = failurePrefix + ex.Message; }
        finally { _dialogOpen = false; }
    }

    private async Task<string?> ChooseLocalFileAsync(string title, FilePickerFileType type, string localPathError)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false, FileTypeFilter = [type]
        });
        if (files.Count == 0 || _editorClosed) return null;
        return files[0].TryGetLocalPath() ?? throw new InvalidOperationException(localPathError);
    }

    private async Task<bool> ConfirmReplacementAsync(string message) =>
        await DiagramDialogs.ShowChoiceAsync(this, "現在の図面の内容を置き換えますか？",
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            [("キャンセル", 0), ("取り込む", 1)]) == 1;
}
