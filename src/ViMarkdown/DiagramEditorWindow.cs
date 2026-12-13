using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ViMarkdown;

// The editor owns edits; the workspace supplies reference insertion and preview refresh.
public sealed partial class DiagramEditorWindow : Window
{
    private readonly WorkspaceStore _store;
    private readonly TextBox _name = new()
    {
        Text = "新しい図面", Width = 153, MinWidth = 112, Padding = new Thickness(4, 2),
        FontFamily = Typography.JapaneseUiFont, FontSize = Typography.Ui,
        VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _status = new() { Text = "未保存", Foreground = WorkspaceColors.Accent };
    private readonly TextBlock _coordinates = new() { Text = "X: —  Y: —", Foreground = WorkspaceColors.Muted };
    private readonly DiagramCanvas _canvas = new();
    private readonly TextBox _shapeText = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(4, 2.5), MinHeight = 72, MaxLength = 10000, IsEnabled = false };
    private DiagramDocument _document = new();
    private readonly string _id;
    public string DiagramId => _id;
    public event Action<string>? Saved;
    public event Action? OwnerCloseConfirmed;

    public DiagramEditorWindow(WorkspaceStore store, DiagramInsertionBinding? insertion = null, string? diagramId = null, StoredDiagramDraft? recovery = null)
    {
        _store = store;
        _id = diagramId ?? Guid.NewGuid().ToString("N");
        if (recovery is not null && recovery.Id != _id) throw new ArgumentException("復元先の図面IDが一致しません。");
        _persisted = recovery is null ? diagramId is not null : store.GetDiagram(_id) is not null;
        _pendingInsertion = diagramId is null || recovery?.ReferencePending == true ? insertion : null;
        Title = "ViMarkdown — ダイアグラム編集";
        Width = 1120; Height = 740; MinWidth = 800; MinHeight = 480;
        Background = WorkspaceColors.Editor; Foreground = WorkspaceColors.Text;
        FontFamily = Typography.JapaneseUiFont;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // Match the stable Japanese line metrics used by the existing name dialogs.
        using var nameLine = new Avalonia.Media.TextFormatting.TextLayout(
            "図面名Ag", new Typeface(Typography.JapaneseUiFont), Typography.Ui, WorkspaceColors.Text);
        _name.LineHeight = Math.Ceiling(nameLine.Height);
        _name.MinHeight = Math.Max(28, _name.LineHeight + _name.Padding.Top + _name.Padding.Bottom + 2);
        DiagramDialogs.ApplyControlAppearance(this);
        Activated += (_, _) => MacInputMode.SynchronizeMainWindow(this);
        MacInputMode.SynchronizeOnTextFocus(this, _shapeText);
        Content = BuildContent();
        ConfigureEditingCommands();
        ConfigureDiagramWindowPlacement();
        _canvas.SetDocument(_document);
        ConfigureCanvasEditing();
        if (recovery is not null) LoadRecovery(recovery);
        else if (diagramId is not null) LoadInitialDiagram();
        ConfigureSaveAndClose(recovery is not null);
    }

    private void ConfigureCanvasEditing()
    {
        _canvas.OperationRejected += message => _status.Text = message;
        _canvas.Changed += MarkDirty;
        _canvas.SelectionChanged += _ => RefreshShapeProperties();
        _shapeText.TextChanged += (_, _) =>
        {
            if (!_loading) _canvas.ChangeText(_shapeText.Text ?? "");
        };
        _canvas.EditTextRequested += () =>
        {
            _shapeText.Focus();
            _shapeText.SelectAll();
        };
    }
}
