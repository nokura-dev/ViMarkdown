using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private DiagramInsertionBinding? _pendingInsertion;
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private (string Name, string Json, bool IsNew, DiagramInsertionTarget? Target, bool Pending)? _lastDraftSnapshot;
    private bool _persisted;
    private bool _dirty;
    private bool _loading;
    private bool _closingApproved;
    private bool _confirming;
    private bool _editorClosed;
    private string _observedName = "";
    private Task<bool>? _pendingClose;

    private void ConfigureSaveAndClose(bool recovered)
    {
        _observedName = _name.Text ?? "";
        _name.TextChanged += (_, _) =>
        {
            var name = _name.Text ?? "";
            if (_loading || name == _observedName) return;
            _observedName = name;
            MarkDirty();
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.S || !(e.KeyModifiers == KeyModifiers.Control ||
                OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta)) return;
            e.Handled = true;
            SaveFromCommand();
        });
        Closing += async (_, e) =>
        {
            if (_closingApproved) return;
            if (!_dirty && !IsDialogActive && !IsPaletteDragActive) return;
            e.Cancel = true;
            var ownerClosing = e.CloseReason is WindowCloseReason.OwnerWindowClosing or WindowCloseReason.ApplicationShutdown;
            if (await RequestCloseAsync() && ownerClosing) OwnerCloseConfirmed?.Invoke();
        };
        _draftTimer.Tick += (_, _) =>
        {
            if (!_dirty || _loading || _closingApproved || IsPaletteDragActive) return;
            try { WriteDraft(notify: true); }
            catch (Exception ex) { _status.Text = "下書きの自動保存失敗: " + ex.Message; }
        };
        Opened += (_, _) => _draftTimer.Start();
        Closed += (_, _) =>
        {
            _editorClosed = true;
            _draftTimer.Stop();
        };
        UpdateState();
        if (recovered) _status.Text = "下書きを復元しました（未確定）";
    }

    private void SaveFromCommand()
    {
        if (!IsDialogActive) Save();
    }

    private void MarkDirty()
    {
        _dirty = true;
        UpdateState();
    }

    private bool Save()
    {
        try
        {
            // Fail before saving if the diagram cannot produce a display image.
            _ = DiagramRenderer.RenderPng(_document);
            // Preserve the source page and pending insertion across a crash during explicit save.
            WriteDraft(notify: false, force: true);
            _store.SaveDiagram(_id, _name.Text ?? "", _document, create: !_persisted);
            _persisted = true;
            _pendingInsertion?.Insert(_id);
            _pendingInsertion = null;
            ClearDraft();
            Saved?.Invoke(_id);
            _loading = true;
            try
            {
                _name.Text = _name.Text!.Trim();
                _observedName = _name.Text;
            }
            finally { _loading = false; }
            _dirty = false;
            UpdateState();
            return true;
        }
        catch (Exception ex)
        {
            _dirty = true;
            _status.Text = "図面の保存失敗: " + ex.Message;
            return false;
        }
    }

    private void UpdateState()
    {
        var unsaved = _dirty || !_persisted;
        _status.Text = unsaved ? "未保存" : "保存済み";
        Title = "ViMarkdown — ダイアグラム編集 — " + (_name.Text ?? "新しい図面") + (unsaved ? " *" : "");
    }

    public Task<bool> RequestCloseAsync()
    {
        // The native owner-close path may ask the child to close before the owner handler runs.
        // Both callers must await the same confirmation instead of treating it as a cancellation.
        if (_pendingClose is { IsCompleted: false }) return _pendingClose;
        if (_dialogOpen || IsPaletteDragActive) return Task.FromResult(false);
        return _pendingClose = CloseWithConfirmationAsync();
    }

    private async Task<bool> CloseWithConfirmationAsync()
    {
        _confirming = true;
        try
        {
            if (_dirty && !await ConfirmSaveAsync()) return false;
            _closingApproved = true;
            Close();
            if (IsVisible) _closingApproved = false;
            return !IsVisible;
        }
        catch (Exception ex)
        {
            _status.Text = "図面を閉じられません: " + ex.Message;
            return false;
        }
        finally { _confirming = false; }
    }

    private async Task<bool> ConfirmSaveAsync()
    {
        var choice = await DiagramDialogs.ShowChoiceAsync(this, "図面の変更を保存しますか？", new TextBlock
        {
            Text = _name.Text ?? "新しい図面", TextWrapping = TextWrapping.Wrap
        }, [("キャンセル", 0), ("保存しない", 1), ("保存", 2)]);
        if (choice == 1)
        {
            ClearDraft();
            return true;
        }
        return choice == 2 && Save();
    }

    private (string Name, DiagramDocument Document) ReadDiagram(string id)
    {
        var current = _store.GetDiagram(id) ?? throw new InvalidOperationException("図面が見つかりません。");
        return (current.Name, DiagramDocument.FromJson(current.Json));
    }

    private void LoadInitialDiagram()
    {
        var (name, document) = ReadDiagram(_id);
        LoadDocument(name, document, dirty: false);
        UpdateState();
    }

    private void WriteDraft(bool notify, bool force = false)
    {
        var name = _name.Text ?? "";
        var json = _document.ToJson();
        var target = _pendingInsertion?.CaptureTarget();
        var snapshot = (Name: name, Json: json, IsNew: !_persisted, Target: target, Pending: _pendingInsertion is not null);
        if (!force && _lastDraftSnapshot == snapshot) return;
        _store.SaveDiagramDraft(new(_id, snapshot.Name, snapshot.Json, snapshot.IsNew,
            snapshot.Target, snapshot.Pending, DateTimeOffset.UtcNow));
        _lastDraftSnapshot = snapshot;
        if (notify) _status.Text = "下書き保存済み（未確定）";
    }

    private void ClearDraft()
    {
        _store.DeleteDiagramDraft(_id);
        _lastDraftSnapshot = null;
    }

    private void LoadRecovery(StoredDiagramDraft draft)
    {
        if (draft.ReferencePending && _pendingInsertion is null)
            throw new InvalidOperationException("下書きの挿入先を復元できません。下書きは保持しています。");
        LoadDocument(draft.Name, DiagramDocument.FromJson(draft.Json), dirty: true);
    }

    private void LoadDocument(string name, DiagramDocument document, bool dirty)
    {
        _loading = true;
        try
        {
            _document = document;
            _canvas.SetDocument(document);
            _name.Text = name;
            _dirty = dirty;
        }
        finally { _loading = false; }
    }
}
