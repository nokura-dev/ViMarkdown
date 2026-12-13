using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private const int CapturePageMaxWidth = 1600;

    private string SaveCaptureToPage(byte[] png, DateTimeOffset capturedAt, Vector? density)
    {
        if (_closingWorkspace || !SaveAllEditors())
            throw new InvalidOperationException("編集中のページを保存してから、もう一度お試しください。");

        var name = capturedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = capturedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        var store = _store;
        var (id, body, imageOffset) = store.AppendCaptureToPage(name, time, LimitCapturePageWidth(png, density));
        var editor = _detachedEditors.GetValueOrDefault(id) ??
            (_activePageId == id && !IsPageDetached ? this : null);

        // The database commit already succeeded. Updating the view is not a retryable save step.
        try
        {
            if (editor is not null)
            {
                var wasLoading = editor._loading;
                editor._loading = true;
                try
                {
                    var current = editor._pageContent.Text;
                    if (body.StartsWith(current, StringComparison.Ordinal))
                        editor._pageContent.Insert(current.Length, body[current.Length..]);
                    else
                        editor._pageContent.Text = body;
                    editor.Refresh();
                }
                finally { editor._loading = wasLoading; }
            }
        }
        catch (Exception ex) { Trace.TraceWarning("キャプチャ保存後の表示更新失敗: " + ex.Message); }

        // The capture editor closes on success before focus moves to the workspace.
        Dispatcher.UIThread.Post(() => RevealSavedCapture(store, id, imageOffset), DispatcherPriority.Loaded);
        return name;
    }

    private static byte[] LimitCapturePageWidth(byte[] png, Vector? density = null)
    {
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        var size = bitmap.PixelSize;
        if (size.Width <= CapturePageMaxWidth)
            return density is { } dpi && ImageContent.ReadPngDpi(png) != dpi
                ? ImageContent.EncodePng(bitmap, dpi) : png;

        var height = Math.Max(1, (int)Math.Round(size.Height * (double)CapturePageMaxWidth / size.Width));
        using var resized = bitmap.CreateScaledBitmap(new PixelSize(CapturePageMaxWidth, height),
            BitmapInterpolationMode.HighQuality);
        return ImageContent.EncodePng(resized, density ?? bitmap.Dpi);
    }

    private void RevealSavedCapture(WorkspaceStore store, long id, int imageOffset)
    {
        if (_closingWorkspace || _switchingWorkspace || _waitingForCaptureClose || PlatformImpl is null ||
            !ReferenceEquals(store, _store))
            return;

        if (WorkspaceDialog is { IsDialog: true } dialog)
        {
            void OnDialogClosed(object? sender, EventArgs args)
            {
                dialog.Closed -= OnDialogClosed;
                Dispatcher.UIThread.Post(() => RevealSavedCapture(store, id, imageOffset), DispatcherPriority.Loaded);
            }
            dialog.Closed += OnDialogClosed;
            return;
        }

        try
        {
            if (store.FindItem(id, includeBody: false) is not { IsNote: false } page) return;

            ShowFromTray();
            StopSlideshow();
            if (_pagesCollapsed) ToggleWorkspacePane(notes: false);
            _timelinePeriod = 0;
            _updateTimelineSelection?.Invoke();
            _noteId = page.NoteId;
            if (_activePageId != id) OpenPage(id);
            if (_activePageId != id) return;
            ReloadLists(openTimelinePage: false);
            if (_pages.SelectedItem is WorkspaceItem selected && selected.Id == id)
            {
                SelectSinglePage(selected);
                UpdateLayout();
                _pages.ScrollIntoView(_pages.SelectedIndex);
            }

            var editor = _detachedEditors.GetValueOrDefault(id) ?? this;
            editor.StopSlideshow();
            editor._commandPrompt = null;
            editor._promptOpeningText = null;
            editor.SwitchMode(EditorMode.Normal, focusEditor: false);
            editor._anchor = null;
            var caret = Math.Clamp(imageOffset, 0, editor._pageContent.TextLength);
            editor._caret = caret;
            editor._editor.Select(caret, 0);
            editor.Refresh();

            BringEditorToFront(editor);
            var modeSwitch = editor._modeSwitchGeneration;
            Dispatcher.UIThread.Post(() =>
            {
                if (!editor.IsVisible || editor._activePageId != id || editor._modeSwitchGeneration != modeSwitch)
                    return;
                editor.SyncRichContentPadding();
                editor.UpdateLayout();
                editor.FocusEditingSurface();
                editor._preview.ScrollToEnd();
            }, DispatcherPriority.Loaded);
        }
        catch (Exception ex) { Trace.TraceWarning("キャプチャ保存後のページ表示失敗: " + ex.Message); }
    }
}

public sealed partial class WorkspaceStore
{
    internal (long Id, string Body, int ImageOffset) AppendCaptureToPage(string name, string time, byte[] png)
    {
        using var transaction = _connection.BeginTransaction();
        WorkspaceItem? existing = null;
        using (var command = CreateCommand(
            $"SELECT {ItemColumns(includeBody: true)} FROM items " +
            "WHERE is_note=0 AND note_id IS NULL AND deleted_at IS NULL AND name=$name ORDER BY id LIMIT 1",
            ("$name", name)))
        using (var reader = command.ExecuteReader())
            if (reader.Read()) existing = ReadItem(reader);

        var previous = existing?.Body ?? "";
        var separator = previous.Length == 0 || previous.EndsWith("\n\n", StringComparison.Ordinal) ||
            previous.EndsWith("\n\r\n", StringComparison.Ordinal) ? "" : previous.EndsWith('\n') ? "\n" : "\n\n";
        var body = previous + separator + $"![画面キャプチャ]({AddImage(png)})\n{time}\n\n";
        long id;
        if (existing is null)
            id = Create(name, isNote: false, noteId: null, body: body);
        else
        {
            id = existing.Id;
            SavePageBody(id, body);
        }

        transaction.Commit();
        return (id, body, previous.Length + separator.Length);
    }
}
