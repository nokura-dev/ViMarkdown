using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;

namespace ViMarkdown;

internal sealed record DiagramPickerResult(bool CreateNew, StoredDiagram? Diagram);

internal static class DiagramPicker
{
    public static MenuItem[] CreateMenuItems(Action create, Action choose)
    {
        var newDiagram = new MenuItem { Header = "新しい図面を作成" };
        newDiagram.Click += (_, _) => create();
        var existingDiagram = new MenuItem { Header = "既存の図面を選択" };
        existingDiagram.Click += (_, _) => choose();
        return [newDiagram, existingDiagram];
    }

    private sealed record Management(Func<IReadOnlyList<StoredDiagram>> Reload,
        Func<Window, IReadOnlyCollection<string>, Task<int?>> Delete);

    public static Task<DiagramPickerResult?> ShowAsync(Window owner, IReadOnlyList<StoredDiagram> diagrams,
        string title, string selectLabel, bool allowCreate = false) =>
        ShowCoreAsync(owner, diagrams, title, selectLabel, allowCreate);

    public static async Task ShowUnusedAsync(Window owner, Func<IReadOnlyList<StoredDiagram>> reload,
        Func<Window, IReadOnlyCollection<string>, Task<int?>> delete) =>
        await ShowCoreAsync(owner, reload(), "未使用図面の一覧", "ごみ箱へ移す", false, new Management(reload, delete));

    private static async Task<DiagramPickerResult?> ShowCoreAsync(Window owner, IReadOnlyList<StoredDiagram> diagrams,
        string title, string selectLabel, bool allowCreate, Management? management = null)
    {
        var dialog = new Window
        {
            Title=title, Width=940, Height=580, MinWidth=800, MinHeight=360,
            Background=WorkspaceColors.Editor, Foreground=WorkspaceColors.Text,
            FontFamily=Typography.JapaneseUiFont, ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        DiagramDialogs.ApplyControlAppearance(dialog);
        var checkedIds = new HashSet<string>(StringComparer.Ordinal);
        var status = new TextBlock { Foreground = WorkspaceColors.Muted, TextWrapping = TextWrapping.Wrap };
        var primary = new Button { Content = selectLabel, Padding = new Thickness(10, 5) };
        var busy = false;
        var list = new ListBox
        {
            ItemsSource=diagrams, SelectedIndex=diagrams.Count>0 ? 0 : -1,
            // Keep rows at their measured height when the list has spare vertical space.
            ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid
            {
                Columns = 4,
                VerticalAlignment = VerticalAlignment.Top
            }),
            ItemTemplate=new FuncDataTemplate<StoredDiagram>((diagram,_)=>
            {
                if(diagram is null)return new TextBlock();
                var name=new TextBlock { Text=diagram.Name, FontWeight=FontWeight.SemiBold,
                    TextTrimming=TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(name,diagram.Name);
                var id=new TextBlock { Text=diagram.Id, FontSize=9, Foreground=WorkspaceColors.Muted,
                    TextTrimming=TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(id,diagram.Id);
                var preview = new Border
                {
                    Height = 118, Background = Brushes.White, BorderBrush = WorkspaceColors.Divider,
                    BorderThickness = new Thickness(1), Child = new DiagramPreview(diagram.Json)
                };
                Control footer = id;
                if (management is not null)
                {
                    var check = new CheckBox { IsChecked = checkedIds.Contains(diagram.Id), Padding = new Thickness(0), MinWidth = 0 };
                    Avalonia.Automation.AutomationProperties.SetName(check, diagram.Name + " " + diagram.Id);
                    check.IsCheckedChanged += (_, _) =>
                    {
                        if (check.IsChecked == true) checkedIds.Add(diagram.Id);
                        else checkedIds.Remove(diagram.Id);
                        primary.IsEnabled = !busy && checkedIds.Count > 0;
                    };
                    id.VerticalAlignment = VerticalAlignment.Center;
                    var idRow = new DockPanel();
                    DockPanel.SetDock(check, Dock.Left);
                    idRow.Children.Add(check);
                    idRow.Children.Add(id);
                    footer = idRow;

                    var export = new MenuItem { Header = "JSONを書き出す", Icon = ToolbarButtons.CreateIcon("export-md") };
                    export.Click += async (_, _) =>
                    {
                        if (busy) return;
                        busy = true;
                        primary.IsEnabled = false;
                        try
                        {
                            if (await DiagramFileOutput.ExportJsonAsync(dialog, diagram.Name, diagram.Json))
                                status.Text = "JSONを書き出しました。";
                        }
                        catch (Exception ex) { status.Text = "JSONの書き出し失敗: " + ex.Message; }
                        finally { busy = false; primary.IsEnabled = checkedIds.Count > 0; }
                    };
                    preview.ContextMenu = new ContextMenu { ItemsSource = new[] { export } };
                }
                return new StackPanel { Spacing = 5, Margin = new Thickness(3), Children = { name, preview, footer } };
            })
        };
        var itemStyle=new Style(selector=>selector.OfType<ListBoxItem>());
        itemStyle.Setters.Add(new Setter(ListBoxItem.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        list.Styles.Add(itemStyle);
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        var root=new DockPanel { Margin=new Thickness(16) };
        var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right,
            Spacing=8, Margin=new Thickness(0,12,0,0) };
        var cancel=new Button { Content=management is null ? "キャンセル" : "閉じる", Padding=new Thickness(10,5) };
        cancel.Click+=(_,_)=>dialog.Close();buttons.Children.Add(cancel);
        if(allowCreate)
        {
            var create=new Button { Content="新しい図面を作成", Padding=new Thickness(10,5) };
            create.Click+=(_,_)=>dialog.Close(new DiagramPickerResult(true,null));buttons.Children.Add(create);
        }
        var empty = new TextBlock
        {
            Text = management is null ? "保存済みの図面がありません。" : "未使用の図面がありません。",
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = WorkspaceColors.Muted
        };
        void UpdateEmptyState()
        {
            empty.IsVisible = list.ItemCount == 0;
            list.IsVisible = !empty.IsVisible;
        }
        if (management is null)
        {
            primary.IsEnabled = list.SelectedItem is StoredDiagram;
            list.SelectionChanged += (_, _) => primary.IsEnabled = list.SelectedItem is StoredDiagram;
            primary.Click += (_, _) =>
            {
                if (list.SelectedItem is StoredDiagram selected) dialog.Close(new DiagramPickerResult(false, selected));
            };
        }
        else
        {
            primary.IsEnabled = false;
            primary.Click += async (_, _) =>
            {
                if (busy || checkedIds.Count == 0) return;
                busy = true;
                primary.IsEnabled = false;
                var ids = checkedIds.ToArray();
                try
                {
                    if (await management.Delete(dialog, ids) is not { } moved) return;
                    status.Text = moved == ids.Length ? $"{moved}件の図面をごみ箱へ移しました。" :
                        $"{moved}件をごみ箱へ移しました。参照中など移せない図面は保持しました。";
                    var remaining = management.Reload();
                    checkedIds.Clear();
                    list.ItemsSource = remaining;
                    UpdateEmptyState();
                }
                catch (Exception ex) { status.Text = "ごみ箱への移動または一覧の更新に失敗しました: " + ex.Message; }
                finally { busy = false; primary.IsEnabled = checkedIds.Count > 0; }
            };
        }
        buttons.Children.Add(primary);
        var footerPanel = new StackPanel { Children = { status, buttons } };
        DockPanel.SetDock(footerPanel, Dock.Bottom);
        root.Children.Add(footerPanel);
        root.Children.Add(new Grid { Children = { list, empty } });
        UpdateEmptyState();
        dialog.Content=root;
        return await dialog.ShowDialog<DiagramPickerResult?>(owner);
    }

    private sealed class DiagramPreview(string json) : Control
    {
        private DiagramDocument? _document;
        private bool _failed;
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            using var clip=context.PushClip(new Rect(Bounds.Size));
            context.FillRectangle(Brushes.White,new Rect(Bounds.Size));
            try
            {
                if(_failed)throw new FormatException();
                _document ??= DiagramDocument.FromJson(json);
                var bounds=DiagramRenderer.ContentBounds(_document).Inflate(8);
                var scale=Math.Min(Bounds.Width/Math.Max(1,bounds.Width),Bounds.Height/Math.Max(1,bounds.Height));
                using var transform=context.PushTransform(Matrix.CreateTranslation(-bounds.X,-bounds.Y)*
                    Matrix.CreateScale(scale,scale)*Matrix.CreateTranslation((Bounds.Width-bounds.Width*scale)/2,(Bounds.Height-bounds.Height*scale)/2));
                DiagramRenderer.Draw(context,_document);
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                _failed=true;
                using var text=new TextLayout("プレビューを表示できません",Typography.BodyTypeface,10,WorkspaceColors.Muted,
                    textWrapping:TextWrapping.Wrap,maxWidth:Math.Max(1,Bounds.Width-8));
                text.Draw(context,new Point(4,Math.Max(0,(Bounds.Height-text.Height)/2)));
            }
        }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if(_document is not null)
                foreach(var asset in _document.Assets.Values)asset.Bitmap.Dispose();
            _document=null;
            base.OnDetachedFromVisualTree(e);
        }
    }
}
