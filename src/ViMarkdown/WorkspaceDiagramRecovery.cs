using Avalonia.Controls;
using Avalonia.Media;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private bool _offeringDiagramRecovery;

    private async Task OfferDiagramRecoveryAsync(bool automatic = false)
    {
        if (IsDetachedEditor || _offeringDiagramRecovery || _openingDiagramEditor || _switchingWorkspace ||
            _closingWorkspace || _waitingForDiagramClose || OwnedWindows.Any(w => w.IsVisible)) return;
        _offeringDiagramRecovery = true;
        var store = _store;
        const string title = "未保存の図面を復元";
        var showEmpty = !automatic;
        try
        {
            while (ReferenceEquals(store, _store))
            {
                var drafts = store.DiagramDrafts();
                if (drafts.Count == 0)
                {
                    if (showEmpty)
                        await ChooseDiagramRecoveryAsync(title, new TextBlock
                        {
                            Text = "復元できる未保存の図面がありません。",
                            TextWrapping = TextWrapping.Wrap
                        }, [("閉じる", 0)]);
                    return;
                }
                var list = new ListBox { ItemsSource = drafts, SelectedIndex = 0, MinHeight = 150, MaxHeight = 360 };
                var choice = await ChooseDiagramRecoveryAsync(title, list,
                    [("後で", 0), ("選択した下書きを破棄", 2), ("復元", 1)]);
                if (choice == 0 || list.SelectedItem is not StoredDiagramDraft selected) return;
                if (!ReferenceEquals(store, _store)) return;
                if (choice == 2)
                {
                    var confirm = await ChooseDiagramRecoveryAsync("下書きを破棄しますか？", new TextBlock
                    {
                        Text = "「" + selected.Name + "」の未確定の変更を破棄します。本保存済みの図面は変更しません。",
                        TextWrapping = TextWrapping.Wrap
                    }, [("キャンセル", 0), ("破棄", 1)]);
                    if (confirm == 1) store.DeleteDiagramDraft(selected.Id);
                    showEmpty = true;
                    continue;
                }
                await OpenDiagramEditorAsync(selected.Id, restoreDraft: true);
                return;
            }
        }
        catch (Exception ex) { _saveStatus.Text = "図面の下書き復元失敗（下書きは保持しています）: " + ex.Message; }
        finally { _offeringDiagramRecovery = false; }
    }

    private Task<int> ChoosePendingDiagramDraftAsync(StoredDiagramDraft draft, bool hasPublished) =>
        ChooseDiagramRecoveryAsync("未保存の下書きがあります", new TextBlock
        {
            Text = "「" + draft.Name + "」の下書きを復元しますか？" +
                (hasPublished ? "\n下書きを破棄すると、最後に本保存した図面を開きます。" : ""),
            TextWrapping = TextWrapping.Wrap
        }, hasPublished
            ? [("キャンセル", 0), ("下書きを破棄して開く", 2), ("復元", 1)]
            : [("キャンセル", 0), ("復元", 1)]);

    private async Task ShowUnusedDiagramsAsync()
    {
        var workspace = _workspaceOwner ?? this;
        if (workspace._openingDiagramEditor || workspace._switchingWorkspace ||
            workspace._closingWorkspace || OwnedWindows.Any(window => window.IsVisible)) return;
        var store = workspace._store;

        IEnumerable<string> ProtectedIds()
        {
            if (workspace._diagramEditor is { IsVisible: true } editor) yield return editor.DiagramId;
            foreach (var window in workspace._detachedEditors.Values.Prepend(workspace))
            {
                if (window._activePageId is null || window.IsPageDetached) continue;
                foreach (var id in WorkspaceStore.DiagramReferenceIds(Projection.Build(window._pageContent.Text)))
                    yield return id;
            }
        }

        try
        {
            await DiagramPicker.ShowUnusedAsync(this, () => store.UnusedDiagrams(ProtectedIds()), async (dialog, ids) =>
            {
                var choice = await ChooseDiagramRecoveryAsync("未使用図面をごみ箱へ移しますか？", new TextBlock
                {
                    Text = $"チェックした{ids.Count}件の図面をごみ箱へ移します。30日が経過するまで復元できます。",
                    TextWrapping = TextWrapping.Wrap
                }, [("キャンセル", 0), ("ごみ箱へ移す", 1)], dialog);
                if (choice != 1 || !ReferenceEquals(store, workspace._store)) return null;
                return store.TrashUnusedDiagrams(ids, ProtectedIds());
            });
        }
        catch (Exception ex) { _saveStatus.Text = "未使用図面の一覧を開けません: " + ex.Message; }
    }

    private Task<int> ChooseDiagramRecoveryAsync(string title, Control content, (string Label, int Value)[] choices, Window? owner = null) =>
        DiagramDialogs.ShowChoiceAsync(owner ?? this, title, content, choices, width: 600);
}
