using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using ViMarkdown;

internal static class WindowPlacementChecks
{
    public static void Run(Action<bool, string> check)
    {
        CheckCaptureMagnifier(check);
        var directory = Path.Combine(Path.GetTempPath(), "ViMarkdown-placement-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "workspace.db");
        try
        {
            using (var session = new EditorSession(path))
            {
                session.Window.Width = 1200;
                session.Window.Height = 600;
                session.Window.Position = new PixelPoint(40, 50);
                Dispatcher.UIThread.RunJobs();
            }
            using (var session = new EditorSession(path))
            {
                check(session.Window.Width == 1200 && session.Window.Height == 600, "再起動時にサイズを復元する");
                check(session.Window.Position == new PixelPoint(40, 50), "再起動時に位置を復元する");
                session.Window.WindowState = WindowState.Maximized;
            }
            using (var session = new EditorSession(path))
            {
                check(session.Window.WindowState == WindowState.Maximized, "最大化状態を復元する");
            }
            using (var store = new WorkspaceStore(path))
                store.SetSetting("window-placement", "invalid json");
            using (var session = new EditorSession(path))
                check(session.Window.Width == 1400 && session.Window.Height == 760, "設定破損時は初期サイズで起動する");
            using (var store = new WorkspaceStore(path))
                store.SetSetting("window-placement", "{\"X\":0,\"Y\":0,\"Width\":500,\"Height\":200,\"Maximized\":false}");
            using (var session = new EditorSession(path))
                check(session.Window.Width >= session.Window.MinWidth && session.Window.Height >= session.Window.MinHeight,
                    "以前保存した小さいウィンドウも現在の最小幅・高さ以上で復元する");
            CheckDetachedPlacement(path, check);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    private static void CheckDetachedPlacement(string path, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var openEditor = typeof(MainWindow).GetMethod("OpenDetachedEditor", flags)!;
        var createTrayPage = typeof(MainWindow).GetMethod("CreateTrayPage", flags)!;
        var activate = typeof(MainWindow).GetMethod("RememberDetachedEditorActivation", flags)!;
        var editors = typeof(MainWindow).GetField("_detachedEditors", flags)!;
        var recentPosition = new PixelPoint(30, 0);
        var olderPosition = new PixelPoint(70, 0);
        var recentSize = new Size(840, 520);
        var olderSize = new Size(930, 610);
        Dictionary<long, MainWindow> OpenEditors(MainWindow workspace) => (Dictionary<long, MainWindow>)editors.GetValue(workspace)!;
        MainWindow Open(MainWindow workspace, long id)
        {
            openEditor.Invoke(workspace, [id]);
            Dispatcher.UIThread.RunJobs();
            return OpenEditors(workspace)[id];
        }

        KeyValuePair<long, MainWindow> CreateFromTray(MainWindow workspace)
        {
            var windows = OpenEditors(workspace);
            var previousIds = windows.Keys.ToHashSet();
            createTrayPage.Invoke(workspace, null);
            Dispatcher.UIThread.RunJobs();
            return windows.Single(pair => !previousIds.Contains(pair.Key));
        }

        long olderId, unopenedId;
        using (var session = new EditorSession(path))
        {
            using var store = new WorkspaceStore(path);
            var recentId = store.Create("直近の別ウィンドウ", false, null);
            olderId = store.Create("以前の別ウィンドウ", false, null);
            unopenedId = store.Create("再起動後の初回表示", false, null);

            var recent = Open(session.Window, recentId);
            recent.Position = recentPosition;
            recent.Width = recentSize.Width;
            recent.Height = recentSize.Height;
            var older = Open(session.Window, olderId);
            older.Position = olderPosition;
            older.Width = olderSize.Width;
            older.Height = olderSize.Height;
            Dispatcher.UIThread.RunJobs();
            session.Window.Hide();
            activate.Invoke(recent, [recent, EventArgs.Empty]);
            var (firstId, first) = CreateFromTray(session.Window);
            var (secondId, second) = CreateFromTray(session.Window);
            check(first.IsVisible && second.IsVisible && first.Position == recentPosition && second.Position == recentPosition &&
                first.ClientSize == recentSize && second.ClientSize == recentSize,
                "常駐メニューから連続作成すると閉じる前でも直近の位置とサイズを引き継ぐ");

            string? SavedPlacement(long id) => store.GetSetting("editor-window-placement:" + id.ToString(CultureInfo.InvariantCulture));
            var json = SavedPlacement(secondId);
            check(json is not null && json == SavedPlacement(firstId) && json == store.GetSetting("last-editor-window-placement"),
                "開いた時点でページ固有と直近の配置を保存する");
            using (var saved = JsonDocument.Parse(json!))
                check(saved.RootElement.GetProperty("X").GetInt32() == recentPosition.X &&
                    saved.RootElement.GetProperty("Y").GetInt32() == recentPosition.Y &&
                    saved.RootElement.GetProperty("Width").GetDouble() == recentSize.Width &&
                    saved.RootElement.GetProperty("Height").GetDouble() == recentSize.Height,
                    "開いた時点の保存データに位置とサイズが含まれる");

            // Workspace shutdown closes the editors in opening order, not activation order.
            activate.Invoke(recent, [recent, EventArgs.Empty]);
        }

        using (var session = new EditorSession(path))
        {
            var fresh = Open(session.Window, unopenedId);
            check(fresh.Position == recentPosition && fresh.ClientSize == recentSize,
                "再起動後も最終アクティブだった別ウィンドウの位置とサイズを使う");
            var older = Open(session.Window, olderId);
            check(older.Position == olderPosition && older.ClientSize == olderSize,
                "同じページを開き直す場合はページ固有の位置とサイズを優先する");
        }
    }

    private static void CheckCaptureMagnifier(Action<bool, string> check)
    {
        var picker = typeof(MainWindow).Assembly.GetType("ViMarkdown.ScreenCapturePicker", throwOnError: true)!;
        var method = picker.GetMethod("MagnifierImageRects", BindingFlags.Static | BindingFlags.NonPublic)!;
        var lens = new Rect(120, 90, 132, 132);
        (Rect Source, Rect Destination) Sample(Point pointer, PixelRect area, PixelSize bitmap, double unitsPerDip) =>
            ((Rect, Rect))method.Invoke(null, [pointer, area, bitmap, unitsPerDip, lens])!;

        var retina = new PixelRect(0, 0, 1512, 982);
        var retinaPixels = new PixelSize(3024, 1964);
        var first = Sample(new Point(240, 100), retina, retinaPixels, 1);
        var second = Sample(new Point(1300, 700), retina, retinaPixels, 1);
        check(first.Source == new Rect(436, 156, 88, 88) && first.Destination == lens &&
            second.Source == new Rect(2556, 1356, 88, 88) && second.Destination == lens,
            "Retinaの異なる位置でカーソルを実画素に変換する");

        var external = new PixelRect(-1920, -1080, 1920, 1080);
        var externalPixels = new PixelSize(1920, 1080);
        var offset = Sample(new Point(-1220, -480), external, externalPixels, 1.5);
        check(offset.Source == new Rect(667, 567, 66, 66) && offset.Destination == lens,
            "負の原点と異なる倍率のモニターでもカーソル位置を中心にする");

        var corner = Sample(new Point(-1920, -1080), external, externalPixels, 1);
        check(corner.Source == new Rect(0, 0, 22, 22) &&
            corner.Destination == new Rect(lens.Center.X, lens.Center.Y, 66, 66),
            "左上端で拡大範囲を切り詰めてもカーソルの中心をずらさない");
        var farCorner = Sample(new Point(-1, -1), external, externalPixels, 1);
        check(farCorner.Source == new Rect(1897, 1057, 23, 23) &&
            farCorner.Destination == new Rect(lens.X, lens.Y, 69, 69),
            "右下端でも拡大範囲を切り詰めてカーソルの中心を維持する");
    }
}
