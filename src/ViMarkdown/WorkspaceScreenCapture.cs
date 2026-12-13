using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private bool _selectingScreenCapture;
    private int _captureWindowSequence;
    private static readonly TimeSpan ShutterPreviewDelay = TimeSpan.FromMilliseconds(200);

    private async void StartScreenCapture()
    {
        if (_selectingScreenCapture || PlatformImpl is null || _closingWorkspace || _switchingWorkspace || _waitingForCaptureClose) return;
        var store = _store;
        _selectingScreenCapture = true;
        try
        {
            using var cancellation = new CancellationTokenSource();
            void CancelOnClose(object? sender, EventArgs args) => cancellation.Cancel();
            bool CanShowEditor() => !cancellation.IsCancellationRequested && !_closingWorkspace &&
                !_switchingWorkspace && !_waitingForCaptureClose && ReferenceEquals(store, _store);
            Closed += CancelOnClose;
            try
            {
                var mac = OperatingSystem.IsMacOS();
                if (mac && !MacScreenCapture.EnsurePermission())
                {
                    ShowCaptureMessage("システム設定の「プライバシーとセキュリティ」→「画面収録とシステムオーディオ録音」で ViMarkdown を許可してから、もう一度お試しください。");
                    return;
                }

                var picker = new ScreenCapturePicker();
                var target = await picker.SelectAsync(Screens.All, cancellation.Token);
                if (target is null) return;
                var capturedAt = DateTimeOffset.Now;

                // Let the desktop compositor remove the selection overlay before sampling the screen.
                await Task.Delay(150, cancellation.Token);
                var png = mac
                    ? await MacScreenCapture.CaptureAsync(target, cancellation.Token)
                    : await Task.Run(() => WindowsScreenCapture.Capture(target.Area, target.WindowId), cancellation.Token);
                if (!CanShowEditor()) return;
                if (PlayCaptureShutter())
                    await Task.Delay(ShutterPreviewDelay, cancellation.Token);
                if (CanShowEditor()) ShowScreenCaptureEditor(png, capturedAt, target.Display);
            }
            finally { Closed -= CancelOnClose; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (PlatformImpl is not null)
                ShowCaptureMessage("画面を撮影できませんでした。\n" + ex.Message);
        }
        finally { _selectingScreenCapture = false; }
    }

    private static bool PlayCaptureShutter()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "ScreenCaptureShutter.wav");
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var start = new ProcessStartInfo("/usr/bin/afplay") { UseShellExecute = false };
                start.ArgumentList.Add(path);
                using var player = Process.Start(start);
                return player is not null;
            }
            else if (OperatingSystem.IsWindows())
            {
                const uint asyncPlayback = 0x0001;
                const uint noDefaultSound = 0x0002;
                const uint fileName = 0x00020000;
                if (PlaySound(path, IntPtr.Zero, asyncPlayback | noDefaultSound | fileName)) return true;
                Trace.TraceWarning("画面キャプチャのシャッター音を再生できませんでした。");
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("画面キャプチャのシャッター音を再生できませんでした。 " + ex.Message);
        }
        return false;
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);

    private ScreenCaptureEditorWindow ShowScreenCaptureEditor(byte[] data, DateTimeOffset capturedAt, Screen? display,
        Func<byte[], string>? overwrite = null)
    {
        using var stream = new MemoryStream(data);
        var bitmap = new Bitmap(stream);
        try
        {
            var png = ImageContent.IsPng(data) ? data : ImageContent.EncodePng(bitmap);
            Vector? captureDensity = overwrite is null
                ? ImageContent.ClipboardDpi(data, OperatingSystem.IsMacOS()) ??
                    new Vector(96, 96) * (display?.Scaling ?? 1)
                : null;
            var editor = new ScreenCaptureEditorWindow(bitmap, png, capturedAt,
                overwrite is null ? ++_captureWindowSequence : 0,
                overwrite ?? (edited => $"未分類の「{SaveCaptureToPage(edited, capturedAt, captureDensity)}」に保存しました。"),
                overwriteImage: overwrite is not null);
            ConfigureScreenCapturePlacement(editor, bitmap.PixelSize,
                display is null ? null : Screens.All.FirstOrDefault(screen => screen.Bounds == display.Bounds));
            editor.Show();
            ScheduleEditorActivation(editor);
            return editor;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void ShowCaptureMessage(string message)
    {
        var close = new Button { Content = "閉じる" };
        var window = new Window
        {
            Title = "画面キャプチャ",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 12,
                Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, close }
            }
        };
        close.Click += (_, _) => window.Close();
        window.Show();
    }
}
