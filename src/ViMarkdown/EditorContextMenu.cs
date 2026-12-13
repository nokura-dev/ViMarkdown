using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using AvaloniaEdit;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private readonly TextBlock _conversionStatusDisplay = new() { IsVisible = false };
    private int _conversionStatusGeneration;

    private void ShowConversionStatus(string target, bool success)
    {
        _conversionStatusDisplay.Text = target + (success ? "に変換しました" : "に変換できませんでした");
        _saveStatus.IsVisible = false;
        _conversionStatusDisplay.IsVisible = true;
        var generation = ++_conversionStatusGeneration;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (generation != _conversionStatusGeneration) return;
            _conversionStatusDisplay.IsVisible = false;
            _saveStatus.IsVisible = true;
        }, TimeSpan.FromSeconds(5));
    }

    private void ConfigureEditorContextMenu(TextEditor editor)
    {
        MenuItem Conversion(string label, string target, string? icon = null)
        {
            var item = new MenuItem { Header = label, Icon = icon is null ? null : ToolbarButtons.CreateIcon(icon) };
            item.Click += (_, _) =>
            {
                if (_mode != EditorMode.Insert || editor.SelectionLength == 0 || editor.IsReadOnly)
                {
                    ShowConversionStatus(target, false);
                    return;
                }
                try
                {
                    var start = editor.SelectionStart;
                    var length = editor.SelectionLength;
                    var result = SelectionConversion.ConvertTo(editor.SelectedText, target);
                    // Block syntax needs its own lines even for a partial-line selection.
                    if (target is "コードブロック" or "d2フェンス" or "Markdownの表")
                    {
                        if (start > 0 && editor.Document.GetCharAt(start - 1) != '\n') result = "\n" + result;
                        if (start + length < editor.Document.TextLength && editor.Document.GetCharAt(start + length) is not ('\r' or '\n') && !result.EndsWith('\n')) result += "\n";
                    }
                    using (editor.Document.RunUpdate()) editor.Document.Replace(start, length, result);
                    editor.Select(start, result.Length);
                    editor.TextArea.Focus();
                    ShowConversionStatus(target, true);
                }
                catch (FormatException) { ShowConversionStatus(target, false); }
            };
            return item;
        }
        int? contextOffset=null;
        string? contextDiagram=null;
        string? contextImage = null;
        var editImage = new MenuItem { Header = "画像を注釈・編集", Icon = ToolbarButtons.CreateIcon("insert") };
        editImage.Click += (_, _) =>
        {
            if (contextImage is { } url) OpenPageImageEditor(url);
        };
        var diagramItem = new MenuItem { Header = "ダイアグラム", Icon = ToolbarButtons.CreateIcon("diagram") };
        var diagramActions = DiagramPicker.CreateMenuItems(
            () => CreateDiagramAt(contextOffset ?? editor.CaretOffset),
            () => ChooseExistingDiagramAt(contextOffset ?? editor.CaretOffset));
        diagramItem.Click += (_, e) =>
        {
            if (ReferenceEquals(e.Source, diagramItem) && contextDiagram is { } id) OpenDiagramEditor(id);
        };
        editor.AddHandler(Control.ContextRequestedEvent,(_,e)=>
        {
            contextOffset=editor.CaretOffset;
            if(e.TryGetPosition(editor,out var point))
                contextOffset=editor.GetPositionFromPoint(point) is {} position
                    ? editor.Document.GetOffset(position.Location) : editor.Document.TextLength;
        },RoutingStrategies.Tunnel);
        var items = new Control[]
        {
            new MenuItem
            {
                Header = "表",
                Icon = ToolbarButtons.CreateIcon("table"),
                ItemsSource = new[]
                {
                    Conversion("表へ変換", "Markdownの表"),
                    Conversion("csvへ変換", "CSV"),
                    Conversion("tsvへ変換", "TSV")
                }
            },
            new MenuItem
            {
                Header = "リスト",
                Icon = ToolbarButtons.CreateIcon("list"),
                ItemsSource = new[]
                {
                    Conversion("チェックボックスへ変換", "Markdownチェックボックス"),
                    Conversion("箇条書きへ変換", "Markdownリスト(箇条書き)"),
                    Conversion("番号リストへ変換", "Markdownリスト(番号付き)")
                }
            },
            new MenuItem
            {
                Header = "コード",
                Icon = ToolbarButtons.CreateIcon("code"),
                ItemsSource = new[]
                {
                    Conversion("コードブロックへ変換", "コードブロック"),
                    Conversion("d2フェンスへ変換", "d2フェンス")
                }
            },
            new Separator(),
            Conversion("標準テキストに変換", "標準テキスト", "text"),
            new Separator(),
            diagramItem,
            editImage
        };
        var menu = new EditorContextMenu { ItemsSource = items };
        menu.Opening += (_, e) =>
        {
            e.Cancel = _isSlideshow || _activePageId is null;
            var offset=contextOffset ?? editor.CaretOffset;
            contextImage = _mode == EditorMode.Insert ? ImageAssetAtSourceOffset(Projection.Build(_pageContent.Text), offset) : null;
            editImage.IsVisible = contextImage is not null;
            editImage.IsEnabled = !editor.IsReadOnly && !IsPageDetached;
            contextDiagram = DiagramAtOffset(offset);
            diagramItem.Header = contextDiagram is null ? "ダイアグラム" : "ダイアグラムを編集";
            diagramItem.ItemsSource = contextDiagram is null ? diagramActions : null;
            diagramItem.IsEnabled=!editor.IsReadOnly && !IsPageDetached;
            var conversionVisible=_mode==EditorMode.Insert && editor.SelectionLength>0;
            foreach(var item in items.Where(item=>item!=diagramItem && item!=editImage))
            {
                item.IsVisible=conversionVisible;
                if(item is MenuItem command)command.IsEnabled=!editor.IsReadOnly;
            }
        };
        editor.ContextMenu = menu;
    }

    private static string? ImageAssetAtSourceOffset(IEnumerable<DisplayUnit> units, int offset)
    {
        foreach (var unit in units)
        {
            if (offset >= unit.Start && offset < unit.End && RichSurface.EditableImageUrl(unit) is { } url)
                return url;
            if (unit.Table is { } table &&
                ImageAssetAtSourceOffset(table.SelectMany(row => row).SelectMany(cell => cell), offset) is { } cellUrl)
                return cellUrl;
        }
        return null;
    }
}

internal sealed class EditorContextMenu : ContextMenu
{
    protected override Type StyleKeyOverride => typeof(ContextMenu);

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        // A single row can be shorter than the native Win32 popup window.
        if (OperatingSystem.IsWindows() && Parent is Popup popup)
            popup.ShouldUseOverlayLayer = true;
    }
}
