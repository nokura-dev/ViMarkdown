using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private bool _closeToTray;

    internal void ConfigureTrayIcon(Application application)
    {
        var mac = OperatingSystem.IsMacOS();
        var shortcuts = new List<(char Key, bool UseAltOnWindows, string Display, Action Run)>();
        NativeMenuItem CreateItem(string label, string iconName, Action run, char? key = null, bool useAltOnWindows = false)
        {
            if (key is { } letter)
            {
                var modifier = mac ? "Cmd" : useAltOnWindows ? "Alt" : "Ctrl";
                var display = $"Shift+{modifier}+{letter}";
                shortcuts.Add((letter, useAltOnWindows, display, run));
                label += $" ({display})";
            }
            var item = new NativeMenuItem(label) { Icon = ToolbarButtons.CreateMenuIcon(iconName) };
            item.Click += (_, _) => Dispatcher.UIThread.Post(run);
            return item;
        }
        var show = CreateItem("ウィンドウを表示", "tray-window", ShowFromTray, 'M');
        var newPage = CreateItem("新しいページを作成", "page", CreateTrayPage, 'N');
        var newDiagram = CreateItem("新しい図面を作成", "tray-diagram", CreateTrayDiagram, 'D');
        var capture = CreateItem("画面キャプチャ", "tray-camera", StartScreenCapture, 'Z', useAltOnWindows: true);
        var exit = CreateItem("終了", "tray-exit", ExitApplication);

        var iconFile = mac ? "ViMarkdownMacTray.png" : "ViMarkdown.ico";
        using var icon = AssetLoader.Open(new Uri("avares://ViMarkdown/Assets/" + iconFile));
        var tray = new TrayIcon
        {
            Icon = new WindowIcon(icon),
            ToolTipText = "ViMarkdown",
            Menu = new NativeMenu { show, newPage, newDiagram, capture, new NativeMenuItemSeparator(), exit }
        };
        if (mac) MacOSProperties.SetIsTemplateIcon(tray, true);
        tray.Clicked += (_, _) => Dispatcher.UIThread.Post(ShowFromTray);
        TrayIcon.SetIcons(application, new TrayIcons { tray });
        var registrations = new Dictionary<char, Action>();
        void UpdateShortcuts()
        {
            if (!tray.IsVisible)
            {
                foreach (var unregister in registrations.Values) unregister();
                registrations.Clear();
                return;
            }
            if (!mac && (TryGetPlatformHandle()?.Handle ?? IntPtr.Zero) == IntPtr.Zero) return;

            var failures = new List<string>();
            foreach (var (key, useAltOnWindows, display, run) in shortcuts)
            {
                if (registrations.ContainsKey(key)) continue;
                try
                {
                    registrations.Add(key, TrayShortcut.Register(this, key, useAltOnWindows, () => Dispatcher.UIThread.Post(() =>
                    {
                        if (tray.IsVisible && registrations.ContainsKey(key)) run();
                    })));
                }
                catch (Exception ex)
                {
                    failures.Add(display);
                    Trace.TraceWarning($"ショートカット {display} を登録できませんでした。 {ex.Message}");
                }
            }
            tray.ToolTipText = failures.Count == 0 ? "ViMarkdown" : $"ViMarkdown — {string.Join(", ", failures)} を登録できませんでした";
        }
        tray.PropertyChanged += (_, e) =>
        {
            if (e.Property == TrayIcon.IsVisibleProperty) UpdateShortcuts();
        };
        Opened += (_, _) => UpdateShortcuts();
        UpdateShortcuts();
        Closed += (_, _) =>
        {
            tray.IsVisible = false;
            foreach (var item in new[] { show, newPage, newDiagram, capture, exit })
            {
                var image = item.Icon;
                item.Icon = null;
                image?.Dispose();
            }
        };

        // The workspace handles its owned editor's save confirmation before hiding or exiting.
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        _closeToTray = true;
    }

    private Window? WorkspaceDialog => OwnedWindows.LastOrDefault(w => w.IsVisible && w != _diagramEditor);

    private static void ActivateWithDialog(Window window)
    {
        while (window.OwnedWindows.LastOrDefault(w => w.IsVisible && w.IsDialog) is { } dialog)
            window = dialog;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private static void ScheduleEditorActivation(Window window)
    {
        // Let popup focus restoration and the editor's initial placement finish first.
        Dispatcher.UIThread.Post(() =>
        {
            if (window.IsVisible) ActivateWithDialog(window);
        }, DispatcherPriority.Background);
    }

    internal void ShowFromTray()
    {
        if (PlatformImpl is null) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ActivateWithDialog(this);
    }

    private bool PrepareTrayCreation()
    {
        if (PlatformImpl is null || _switchingWorkspace || _closingWorkspace || _waitingForDiagramClose ||
            _waitingForCaptureClose || _openingDiagramEditor || _workspaceShortcutRunning || !_vimInputTail.IsCompleted ||
            WorkspaceDialog is not null) return false;
        if (_diagramEditor is { IsVisible: true } editor && editor.OwnedWindows.Any(w => w.IsVisible && w.IsDialog))
        {
            ActivateWithDialog(editor);
            return false;
        }
        return true;
    }

    private void CreateTrayPage()
    {
        if (!PrepareTrayCreation() || !SaveCurrent()) return;
        try
        {
            var (id, caret) = CreateTimestampedPage(noteId: null);
            ReloadLists(openTimelinePage: false);
            ShowDetachedEditor(id, caret);
        }
        catch (Exception ex) { _saveStatus.Text = "ページの作成失敗: " + ex.Message; }
    }

    private async void CreateTrayDiagram()
    {
        if (PrepareTrayCreation()) await OpenDiagramEditorAsync(fromTray: true);
    }

    internal void ExitApplication()
    {
        if (PlatformImpl is null) return;
        Close();
        if (PlatformImpl is not null && !IsVisible && !_waitingForDiagramClose && !_waitingForCaptureClose)
            ShowFromTray();
    }

    internal void CloseFromShortcut()
    {
        if (_closeToTray) HideToTray();
        else if (IsDetachedEditor && !OwnedWindows.Any(w => w.IsVisible)) Close();
    }

    private void HideToTray()
    {
        if (_waitingForDiagramClose || _waitingForCaptureClose || _switchingWorkspace || _openingDiagramEditor) return;
        if (OwnedWindows.LastOrDefault(w => w.IsVisible) is { } child)
        {
            ActivateWithDialog(child);
            return;
        }
        if (SaveCurrent()) Hide();
    }
}
