using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using AvaloniaEdit.Document;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private DiagramEditorWindow? _diagramEditor;

    private bool _openingDiagramEditor;

    private async void OpenDiagramEditor(string? diagramId = null) => await OpenDiagramEditorAsync(diagramId);

    private async Task OpenDiagramEditorAsync(string? diagramId = null, bool restoreDraft = false,
        DiagramInsertionBinding? insertionOverride = null, bool fromTray = false)
    {
        if (_isSlideshow && !fromTray) return;
        var workspace = _workspaceOwner ?? this;
        if (workspace._openingDiagramEditor || workspace._switchingWorkspace || workspace._closingWorkspace || workspace._waitingForDiagramClose) return;
        workspace._openingDiagramEditor = true;
        try
        {
            if (workspace._diagramEditor is { IsVisible: true } same && diagramId == same.DiagramId)
            {
                ScheduleEditorActivation(same);
                return;
            }
            var store = workspace._store;
            StoredDiagramDraft? recovery = null;
            if (diagramId is not null)
            {
                if (restoreDraft)
                {
                    recovery = store.GetDiagramDraft(diagramId) ?? throw new InvalidOperationException("下書きが見つかりません。");
                    _ = DiagramDocument.FromJson(recovery.Json);
                }
                else if (store.GetDiagramDraft(diagramId) is null)
                {
                    var selected = store.GetDiagram(diagramId) ?? throw new InvalidOperationException("図面が見つかりません。");
                    _ = DiagramDocument.FromJson(selected.Json);
                }
            }
            var insertion = diagramId is null && !fromTray ? insertionOverride ?? CaptureDiagramInsertion() : null;
            if (workspace._diagramEditor is { IsVisible: true } previous)
            {
                ActivateDiagramEditor(previous);
                if (!await previous.RequestCloseAsync()) return;
            }
            if (!ReferenceEquals(store, workspace._store) || workspace._switchingWorkspace || workspace._closingWorkspace ||
                workspace.OwnedWindows.Any(w => w.IsVisible)) return;
            if (!restoreDraft && diagramId is not null && store.GetDiagramDraft(diagramId) is { } pending)
            {
                var choice = await workspace.ChoosePendingDiagramDraftAsync(pending, store.GetDiagram(diagramId) is not null);
                if (choice == 0) return;
                if (choice == 1) recovery = pending;
                else store.DeleteDiagramDraft(diagramId);
            }
            if (recovery is { ReferencePending: true })
            {
                var target = recovery.InsertionTarget ?? throw new InvalidOperationException("下書きの挿入先が不明です。下書きは保持しています。");
                insertion = workspace.CreateDiagramInsertion(target.PageId, target.Offset);
            }
            var window = new DiagramEditorWindow(store, insertion, diagramId, recovery);
            workspace._diagramEditor = window;
            window.Saved += _ => workspace.RefreshPagePreviews();
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(workspace._diagramEditor, window)) workspace._diagramEditor = null;
            };
            if (fromTray)
            {
                if (window.WindowStartupLocation == WindowStartupLocation.CenterOwner)
                    window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                window.Show();
            }
            else
            {
                window.OwnerCloseConfirmed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    // Avalonia can cancel an owner close at the child before raising the owner's Closing event.
                    if (workspace.IsVisible && !workspace._waitingForDiagramClose) workspace.Close();
                });
                window.Show(workspace);
            }
            ScheduleEditorActivation(window);
        }
        catch (Exception ex)
        {
            if (workspace._diagramEditor is not { IsVisible: true }) workspace._diagramEditor = null;
            _saveStatus.Text = "図面エディタの起動失敗: " + ex.Message;
        }
        finally { workspace._openingDiagramEditor = false; }
    }

    private string? DiagramAtOffset(int offset) => Projection.Build(_pageContent.Text)
        .Where(unit => unit.Start <= offset && offset < unit.End)
        .Select(unit => DiagramRenderer.IdFromUrl(unit.ImageUrl))
        .FirstOrDefault(id => id is not null);

    private int DiagramCaretOffset => _mode == EditorMode.Insert ? _editor.CaretOffset : _caret;

    private void OpenDiagramFromToolbar(Button button)
    {
        if (_isSlideshow || _activePageId is null || IsPageDetached) return;
        var offset = DiagramCaretOffset;
        if (DiagramAtOffset(offset) is { } id)
        {
            OpenDiagramEditor(id);
            return;
        }

        var menu = new MenuFlyout
        {
            ItemsSource = DiagramPicker.CreateMenuItems(
                () => CreateDiagramAt(offset), () => ChooseExistingDiagramAt(offset)),
            Placement = PlacementMode.BottomEdgeAlignedLeft
        };
        menu.ShowAt(button);
    }

    private async void CreateDiagramAt(int offset)
    {
        if (_activePageId is not { } pageId || IsPageDetached) return;
        await OpenDiagramEditorAsync(insertionOverride: CreateDiagramInsertion(pageId, offset));
    }

    private async void ChooseExistingDiagramAt(int offset)
    {
        var workspace=_workspaceOwner ?? this;
        if(_isSlideshow || workspace._openingDiagramEditor || workspace._switchingWorkspace ||
            workspace._closingWorkspace || workspace._waitingForDiagramClose || workspace.OwnedWindows.Any(w=>w.IsVisible && w!=workspace._diagramEditor))return;
        var store=workspace._store;
        if (_activePageId is not { } pageId || IsPageDetached) return;
        var insertion = CreateDiagramInsertion(pageId, offset, allowExistingReference: true);
        DiagramPickerResult? selected;
        workspace._openingDiagramEditor=true;
        try
        {
            if(workspace._diagramEditor is { IsVisible:true } previous && !await previous.RequestCloseAsync())return;
            selected=await DiagramPicker.ShowAsync(this,store.Diagrams().Where(d=>!d.IsDraft).ToArray(),
                "図面を選択","既存の図面を選択",allowCreate:true);
            if(!ReferenceEquals(store,workspace._store) || workspace._switchingWorkspace || workspace._closingWorkspace)return;
            if(selected?.Diagram is {} diagram)
            {
                var saved=store.GetDiagram(diagram.Id) ?? throw new InvalidOperationException("図面が見つかりません。");
                _=DiagramDocument.FromJson(saved.Json);
                insertion.Insert(saved.Id);
                workspace.RefreshPagePreviews();
            }
        }
        catch(Exception ex){_saveStatus.Text="図面の選択失敗: "+ex.Message;return;}
        finally{workspace._openingDiagramEditor=false;}
        if(selected?.CreateNew==true)await OpenDiagramEditorAsync(insertionOverride:insertion);
    }

    private DiagramInsertionBinding? CaptureDiagramInsertion(bool allowExistingReference = false)
    {
        if (!IsVisible && _workspaceOwner is { } owner) return owner.CaptureDiagramInsertion(allowExistingReference);
        if (_activePageId is not { } pageId || IsPageDetached) return null;
        var offset = Math.Clamp(_mode == EditorMode.Insert ? _editor.CaretOffset : _caret, 0, _pageContent.TextLength);
        return CreateDiagramInsertion(pageId, offset, allowExistingReference);
    }

    private DiagramInsertionBinding CreateDiagramInsertion(long pageId, int offset, bool allowExistingReference = false)
    {
        var workspace = _workspaceOwner ?? this;
        TextAnchor? anchor = null;
        if (_activePageId == pageId && !IsPageDetached)
        {
            anchor = _pageContent.CreateAnchor(Math.Clamp(offset, 0, _pageContent.TextLength));
            anchor.MovementType = AnchorMovementType.AfterInsertion;
        }
        int Position() => _activePageId == pageId && !IsPageDetached && anchor is { IsDeleted: false } ? anchor.Offset : offset;
        var inserted = false;
        Action<string> insert = diagramId =>
        {
            if (workspace._store.FindItem(pageId) is not { IsNote: false } page)
                throw new InvalidOperationException("挿入先のページが見つかりません。図面データは保存されています。");
            MainWindow? target = IsVisible && _activePageId == pageId && !IsPageDetached ? this
                : workspace._detachedEditors.GetValueOrDefault(pageId)
                    ?? (workspace._activePageId == pageId && !workspace.IsPageDetached ? workspace : null);
            var body = target?._pageContent.Text ?? page.Body;
            // A crash may leave a pending draft after the reference was successfully inserted.
            if (inserted || !allowExistingReference && WorkspaceStore.DiagramReferenceIds(Projection.Build(body)).Contains(diagramId))
            {
                inserted = true;
                if (target is not null && !target.SaveCurrent())
                    throw new InvalidOperationException("図面参照を含む本文を保存できません。再度保存してください。");
                return;
            }
            var position = Math.Clamp(ReferenceEquals(target, this) ? Position() : offset, 0, body.Length);
            var prefix = position == 0 ? "" : body[position - 1] != '\n' ? "\n\n"
                : position >= 2 && body[position - 2] == '\n' ? "" : "\n";
            var markup = prefix + "![ダイアグラム](" + DiagramRenderer.UrlPrefix + diagramId + ")\n\n";
            if (target is not null)
            {
                target.CancelPendingCommand();
                target._pageContent.Insert(position, markup);
                inserted = true;
                target._caret = target._editor.CaretOffset = position + prefix.Length;
                target._anchor = null;
                target.Refresh();
                if (!target.SaveCurrent())
                    throw new InvalidOperationException("図面参照を含む本文を保存できません。内容を保持しています。再度保存してください。");
            }
            else
            {
                workspace._store.Save(pageId, body.Insert(position, markup));
                inserted = true;
                workspace.ReloadLists(openTimelinePage: false);
            }
        };
        return new(insert, () => new(pageId, Math.Max(0, Position())));
    }

    private byte[]? ResolvePageImage(string url)
    {
        if (DiagramRenderer.IdFromUrl(url) is not { } id) return _store.GetImage(url);
        try
        {
            return _store.GetDiagram(id) is { } diagram
                ? DiagramRenderer.RenderPng(DiagramDocument.FromJson(diagram.Json)) : null;
        }
        catch (Exception) { return null; } // The preview displays its existing missing-image diagnostic.
    }

    private void RefreshPagePreviews()
    {
        _rich.InvalidateImages();
        foreach (var window in _detachedEditors.Values) window._rich.InvalidateImages();
    }

    private static void ActivateDiagramEditor(DiagramEditorWindow window)
    {
        if (window.WindowState == Avalonia.Controls.WindowState.Minimized) window.WindowState = Avalonia.Controls.WindowState.Normal;
        window.Activate();
    }

    private bool CloseDiagramEditor()
    {
        if (_diagramEditor is not { IsVisible: true } window) return true;
        window.Close();
        if (!window.IsVisible) return true;
        ActivateDiagramEditor(window);
        return false;
    }
}
