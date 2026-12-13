using Avalonia.Controls;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private List<(string Label, Func<Task> Run)> BuildWorkspaceActions(bool notes, StackPanel actions)
    {
        var menuActions = new List<(string Label, Func<Task> Run)>();
        void Action(string label, Func<Control, Task> action)
        {
            var icon = label switch { "作成" => notes ? "note" : "page", "名前変更" => "rename", "移動" => "move", _ => "delete" };
            var name = (notes ? "ノートを" : "ページを") + label;
            var button = ToolbarButtons.Create(icon, name, name);
            async Task Run()
            {
                try { if (!OwnedWindows.Any(w => w.IsVisible)) await action(button); }
                catch (Exception ex) { _saveStatus.Text = "操作失敗: " + ex.Message; }
            }
            _workspaceActions[(notes, label)] = Run;
            button.Click += async (_, _) => await Run();
            var menuLabel = label == "作成" ? (notes ? "ノート作成" : "ページ作成")
                : label == "移動" ? "ノート移動" : label;
            menuActions.Add((menuLabel, Run));
            actions.Children.Add(button);
        }
        Action("作成", async anchor =>
        {
            if (notes)
            {
                var name = await AskName(anchor, "ノートを作成", "", "作成");
                if (name is null || !SaveCurrent()) return;
                OpenPage(null);
                _noteId = _store.Create(name, true, null);
                ReloadLists(openTimelinePage: false);
            }
            else
            {
                CreateNewPage(_noteId);
            }
        });
        if (!notes)
        {
            async Task Import()
            {
                try { if (!OwnedWindows.Any(w => w.IsVisible)) await ImportMarkdownPageAsync(); }
                catch (Exception ex) { _saveStatus.Text = "読み込み失敗: " + ex.Message; }
            }
            menuActions.Add(("ページ作成(mdファイルから)", Import));
        }
        long? Selected() => notes ? _noteId : (_pages.SelectedItem as WorkspaceItem)?.Id;
        Action("名前変更", async anchor =>
        {
            if (Selected() is not { } id) return;
            var name = await AskName(anchor, "名前変更", _store.Items().First(i => i.Id == id).Name);
            if (name is null) return; _store.Rename(id, name);
            if (_detachedEditors.TryGetValue(id, out var window)) window._automaticPageNameId = null;
            if (_automaticPageNameId == id) _automaticPageNameId = null;
            if (_activePageId == id) Title = FormatPageWindowTitle(name);
            RefreshDetachedPageMetadata();
        });
        if (!notes) Action("移動", async anchor =>
        {
            var ids = SelectedPageIds();
            if (ids.Length == 0) return;
            var picker = new ComboBox { ItemsSource = NoteChoices(), SelectedIndex = 0, MinWidth = 250 };
            if (!await Confirm(anchor, "移動先を選択", picker, "移動")) return;
            MovePagesToNote(ids, ((NoteChoice)picker.SelectedItem!).Id);
        });
        Action("削除", anchor =>
        {
            var ids = notes ? (_noteId is { } id ? new[] { id } : Array.Empty<long>()) : SelectedPageIds();
            if (ids.Length == 0 || !SaveAllEditors()) return Task.CompletedTask;
            _store.DeleteItems(ids);
            RefreshDetachedPageMetadata();
            var remaining = _store.ItemSummaries();
            if (_activePageId.HasValue && !remaining.Any(i => i.Id == _activePageId)) OpenPage(null);
            if (_noteId.HasValue && !remaining.Any(i => i.Id == _noteId)) _noteId = null;
            ReloadLists();
            if (!notes) FocusPaneList(_pages);
            return Task.CompletedTask;
        });
        return menuActions;
    }

    private void CreateNewPage(long? noteId)
    {
        if (!SaveCurrent()) return;
        var (id, caret) = CreateTimestampedPage(noteId);
        _noteId = noteId;
        _timelinePeriod = 0;
        _updateTimelineSelection?.Invoke();
        OpenPage(id);
        ReloadLists();
        BeginNewPageEditing(id, caret);
    }

    private (long Id, int Caret) CreateTimestampedPage(long? noteId)
    {
        var name = DateTime.Now.ToString(PageNaming.TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);
        var body = name + "\n";
        return (_store.Create(name, false, noteId, body), body.Length);
    }

    private void BeginNewPageEditing(long id, int caret, bool focusEditor = true)
    {
        _automaticPageNameId = id;
        _caret = _editor.CaretOffset = caret;
        SwitchMode(EditorMode.Insert, focusEditor);
        _editor.Select(caret, 0);
        UpdateStatus();
    }
}
