using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private static readonly DataFormat<string> DiagramClipboardFormat=DataFormat.CreateStringApplicationFormat("ViMarkdown.DiagramSelection");
    private bool _clipboardBusy;

    private MenuItem CommandItem(string label,Action action,Func<bool>? enabled=null)
    {
        var item=new MenuItem {Header=label};
        item.Click += (_,_)=>action();
        void Refresh()=>item.IsEnabled=enabled?.Invoke() ?? true;
        Refresh();_canvas.SelectionChanged += _=>Refresh();_canvas.HistoryChanged += Refresh;
        return item;
    }
    private Control[] ArrangeItems() =>
    [
        CommandItem("左揃え",()=>_canvas.Align("left"),()=>_canvas.SelectedShapes.Count>=2),
        CommandItem("左右中央揃え",()=>_canvas.Align("center-x"),()=>_canvas.SelectedShapes.Count>=2),
        CommandItem("右揃え",()=>_canvas.Align("right"),()=>_canvas.SelectedShapes.Count>=2),
        new Separator(),
        CommandItem("上揃え",()=>_canvas.Align("top"),()=>_canvas.SelectedShapes.Count>=2),
        CommandItem("上下中央揃え",()=>_canvas.Align("center-y"),()=>_canvas.SelectedShapes.Count>=2),
        CommandItem("下揃え",()=>_canvas.Align("bottom"),()=>_canvas.SelectedShapes.Count>=2),
        new Separator(),
        CommandItem("水平均等配置",()=>_canvas.Distribute(true),()=>_canvas.SelectedShapes.Count>=3),
        CommandItem("垂直均等配置",()=>_canvas.Distribute(false),()=>_canvas.SelectedShapes.Count>=3)
    ];
    private MenuItem[] OrderItems() =>
    [
        CommandItem("最前面へ",()=>_canvas.Reorder("front"),()=>_canvas.SelectionCount>0),
        CommandItem("前面へ",()=>_canvas.Reorder("forward"),()=>_canvas.SelectionCount>0),
        CommandItem("背面へ",()=>_canvas.Reorder("backward"),()=>_canvas.SelectionCount>0),
        CommandItem("最背面へ",()=>_canvas.Reorder("back"),()=>_canvas.SelectionCount>0)
    ];
    private void ConfigureEditingCommands()
    {
        AddHandler(KeyDownEvent, (_,e)=>
        {
            if(e.Key==Key.Escape && _canvas.ConnectionMode && !IsDialogActive)
            {
                e.Handled=true;
                _canvas.SetConnectionMode(false);
                _canvas.Focus();
                return;
            }
            if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.D0 or Key.NumPad0 &&
                !IsDialogActive && !IsPaletteDragActive)
            {
                _canvas.SetZoom(1);
                e.Handled = true;
                return;
            }
            if(!(e.KeyModifiers==KeyModifiers.Control ||
                OperatingSystem.IsMacOS() && e.KeyModifiers==KeyModifiers.Meta)) return;
            if(e.Key==Key.I)
            {
                e.Handled=true;
                if(!IsDialogActive && !IsPaletteDragActive)
                {
                    _canvas.SetConnectionMode(true);
                    _canvas.Focus();
                }
            }
            else if(e.Key==Key.W)
            {
                e.Handled=true;
                if(!IsDialogActive && !IsPaletteDragActive) Close();
            }
        },RoutingStrategies.Tunnel);
        var changeShape = new MenuItem { Header = "図形変更", Icon = ToolbarButtons.CreateIcon("change-shape") };
        var menu=new ContextMenu();
        menu.Opening += (_, _) => PopulateShapeChangeMenu(changeShape);
        menu.ItemsSource=new MenuItem[]
        {
            changeShape,
            new() {Header="グループ",Icon=ToolbarButtons.CreateIcon("group"),ItemsSource=new[]
            {
                CommandItem("グループ化",_canvas.GroupSelected,()=>_canvas.SelectedShapes.Count>=2),
                CommandItem("グループ解除",_canvas.UngroupSelected,()=>_canvas.SelectedShapes.Any(s=>s.Kind=="group"))
            }},
            new() {Header="反転",Icon=ToolbarButtons.CreateIcon("flip-horizontal"),ItemsSource=new[]
            {
                CommandItem("上下",()=>_canvas.EditSelected(s=>s.FlipVertical=!s.FlipVertical),()=>_canvas.SelectedShapes.Count>0),
                CommandItem("水平",()=>_canvas.EditSelected(s=>s.FlipHorizontal=!s.FlipHorizontal),()=>_canvas.SelectedShapes.Count>0)
            }},
            new() {Header="回転",Icon=ToolbarButtons.CreateIcon("rotate-clockwise"),ItemsSource=new[] {45,90,180}.Select(degrees=>
                CommandItem($"時計回り{degrees}°",()=>_canvas.EditSelected(s=>s.Rotation=((s.Rotation+degrees)%360+360)%360),
                    ()=>_canvas.SelectedShapes.Count>0)).ToArray()},
            new() {Header="重なり順",Icon=ToolbarButtons.CreateIcon("layers"),ItemsSource=OrderItems()},
            new() {Header="整列",Icon=ToolbarButtons.CreateIcon("align"),ItemsSource=ArrangeItems()}
        };
        _canvas.ContextMenu=menu;
        AddHandler(KeyDownEvent,async (_,e)=>
        {
            // Native input fields retain their own editing and clipboard shortcuts.
            if(e.Handled || (e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v=>v is TextBox or NumericUpDown or ComboBox)==true || IsDialogActive) return;
            var command=(e.KeyModifiers & (KeyModifiers.Control|KeyModifiers.Meta))!=0;
            if(!command) return;
            var shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            switch(e.Key)
            {
                case Key.Z: if(shift)_canvas.Redo();else _canvas.Undo();break;
                case Key.Y: _canvas.Redo();break;
                case Key.A: _canvas.SelectAll();break;
                case Key.C: e.Handled=true;await CopyShapesAsync(false);return;
                case Key.X: e.Handled=true;await CopyShapesAsync(true);return;
                case Key.V: e.Handled=true;await PasteShapesAsync();return;
                case Key.G: if(shift)_canvas.UngroupSelected();else _canvas.GroupSelected();break;
                case Key.D: _canvas.DuplicateSelected();break;
                default:return;
            }
            e.Handled=true;
        },RoutingStrategies.Bubble);
    }
    private void PopulateShapeChangeMenu(MenuItem menu)
    {
        var shape = _canvas.ContextShape;
        menu.IsVisible = shape is not null && DiagramShapeLibrary.Find(shape.Kind) is not null;
        if (!menu.IsVisible || shape is null) return;

        menu.ItemsSource = PaletteCategories().Select(category => new MenuItem
        {
            Header = category.Key,
            ItemsSource = category.Select(definition =>
            {
                var item = new MenuItem { Header = definition.Name, IsEnabled = definition.Kind != shape.Kind };
                item.Click += (_, _) => _canvas.ChangeShapeKind(shape.Id, definition.Kind);
                return item;
            }).ToArray()
        }).ToArray();
    }

    private async Task CopyShapesAsync(bool cut)
    {
        if (_clipboardBusy) return;
        _clipboardBusy = true;
        try
        {
            var json = _canvas.CopySelection();
            if (json is null) return;
            if (Clipboard is not { } clipboard)
                throw new InvalidOperationException("クリップボードを利用できません。");

            var copied = DiagramDocument.FromJson(json);
            var before = cut ? _document.ToJson() : null;
            var item = new DataTransferItem();
            item.Set(DiagramClipboardFormat, json);
            string? imageError = null;
            IAsyncDataTransfer? transfer = null;
            if (cut)
            {
                item.SetText("ViMarkdownの図形");
            }
            else
            {
                try
                {
                    var png = DiagramRenderer.RenderPng(copied, scale: 2);
                    if (OperatingSystem.IsMacOS())
                        item.Set(DataFormat.CreateBytesPlatformFormat("public.png"), png);
                    else
                        transfer = new ClipboardImageData(png, item);
                }
                catch (Exception ex)
                {
                    imageError = ex.Message;
                }
            }

            if (transfer is null)
            {
                var data = new DataTransfer();
                data.Add(item);
                transfer = data;
            }
            try
            {
                await clipboard.SetDataAsync(transfer);
            }
            catch
            {
                transfer.Dispose();
                throw;
            }

            if (imageError is not null)
                _status.Text = "編集用データをコピーしました。画像の作成に失敗しました: " + imageError;

            // Never remove a different selection, or edits made while the OS clipboard was busy.
            if (cut && !_closingApproved && !_editorClosed && _document.ToJson() == before)
                _canvas.DeleteIds(copied.Shapes.Select(s => s.Id).Concat(copied.Connectors.Select(c => c.Id)));
        }
        catch (Exception ex) { _status.Text = "図形のコピーに失敗しました: " + ex.Message; }
        finally { _clipboardBusy = false; }
    }
    private async Task PasteShapesAsync()
    {
        if(_clipboardBusy) return;
        _clipboardBusy=true;
        try
        {
            if(Clipboard is not {} clipboard) throw new InvalidOperationException("クリップボードを利用できません。");
            var json=await clipboard.TryGetValueAsync(DiagramClipboardFormat);
            if(_closingApproved || _editorClosed) return;
            if (json is not null)
            {
                _canvas.PasteContents(json);
                return;
            }

            var pngFormat = OperatingSystem.IsMacOS() ? "public.png" :
                OperatingSystem.IsWindows() ? "PNG" : "image/png";
            var png = await clipboard.TryGetValueAsync(DataFormat.CreateBytesPlatformFormat(pngFormat));
            if (_closingApproved || _editorClosed) return;
            using var bitmap = png is not null && png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                ? new Bitmap(new MemoryStream(png))
                : await clipboard.TryGetBitmapAsync();
            if (_closingApproved || _editorClosed) return;
            if (bitmap is null)
            {
                _status.Text = "貼り付け可能なViMarkdownの図形または画像がありません";
                return;
            }
            _canvas.PasteImage(bitmap);
        }
        catch(Exception ex){_status.Text="図形の貼り付けに失敗しました: "+ex.Message;}
        finally{_clipboardBusy=false;}
    }
}
