using System.Diagnostics;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, ScreenCaptureEditorWindow> _pageImageEditors = new(StringComparer.Ordinal);

    private void OpenPageImageEditor(string url)
    {
        var workspace = _workspaceOwner ?? this;
        if (_activePageId is null || IsPageDetached || _isSlideshow || !WorkspaceStore.IsImageAssetUrl(url) ||
            workspace.PlatformImpl is null || workspace._closingWorkspace || workspace._switchingWorkspace ||
            workspace._waitingForCaptureClose) return;

        if (workspace._pageImageEditors.TryGetValue(url, out var existing))
        {
            ScheduleEditorActivation(existing);
            return;
        }

        try
        {
            var store = workspace._store;
            var original = store.GetImage(url) ?? throw new InvalidOperationException("元の画像が見つかりません。");
            var density = ImageContent.ReadPngDpi(original);
            var editor = workspace.ShowScreenCaptureEditor(original, DateTimeOffset.Now, Screens.ScreenFromWindow(this),
                edited =>
                {
                    if (!ReferenceEquals(store, workspace._store))
                        throw new InvalidOperationException("画像を開いたデータベースが切り替わりました。");
                    var output = LimitCapturePageWidth(edited, density);
                    if (!store.TryOverwriteImage(url, original, output))
                        throw new InvalidOperationException("元の画像が変更されました。最新の画像を開き直してください。");
                    try { workspace.RefreshPagePreviews(); }
                    catch (Exception ex) { Trace.TraceWarning("画像の上書き後に表示を更新できませんでした。 " + ex.Message); }
                    return "画像を上書き保存しました。";
                });
            workspace._pageImageEditors.Add(url, editor);
            editor.Closed += (_, _) => workspace._pageImageEditors.Remove(url);
        }
        catch (Exception ex)
        {
            ShowCaptureMessage("画像を編集できませんでした。\n" + ex.Message);
        }
    }
}
