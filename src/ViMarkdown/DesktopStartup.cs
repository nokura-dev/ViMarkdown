using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Avalonia;
using Avalonia.Threading;
using Microsoft.Win32.SafeHandles;

namespace ViMarkdown;

internal static class DesktopStartup
{
    private const byte ShowWindow = 1;

    internal static int Run(string[] args)
    {
        var windows = OperatingSystem.IsWindows();
        var name = windows ? WindowsInstanceName() : $"ViMarkdown-{GetEffectiveUserId()}";
        var trayOnly = windows && args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        using var instance = windows
            ? new Mutex(false, $"Local\\{name}")
            // Finder and Terminal launches can belong to different POSIX sessions.
            : new Mutex(false, name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        if (!TryTakeInstance(instance))
        {
            if (trayOnly || NotifyRunningInstance(name)) return 0;
            // The previous process may have exited while the client was connecting.
            if (!TryTakeInstance(instance)) return 1;
        }

        using var shutdown = new CancellationTokenSource();
        Task? listener = null;
        try
        {
            return AppBuilder.Configure(() => new App(window =>
                    listener = ListenAsync(name, window, shutdown.Token)))
                .UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            try
            {
                shutdown.Cancel();
                listener?.GetAwaiter().GetResult();
            }
            finally { instance.ReleaseMutex(); }
        }
    }

    [SupportedOSPlatform("windows")]
    private static string WindowsInstanceName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        return $"ViMarkdown-{identity.User?.Value ?? throw new InvalidOperationException("ユーザーIDを取得できません。")}-{process.SessionId}";
    }

    private static bool TryTakeInstance(Mutex instance)
    {
        try { return instance.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    private static bool NotifyRunningInstance(string name)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            // Let the existing process take foreground focus before telling it to show the window.
            if (OperatingSystem.IsWindows() && GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverId))
                AllowSetForegroundWindow(serverId);
            pipe.WriteByte(ShowWindow);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("起動中のViMarkdownに表示を依頼できませんでした。 " + ex.Message);
            return false;
        }
    }

    private static async Task ListenAsync(string name, MainWindow window, CancellationToken stop)
    {
        var command = new byte[1];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                if (await pipe.ReadAsync(command.AsMemory(), readTimeout.Token).ConfigureAwait(false) == 1 &&
                    command[0] == ShowWindow)
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (stop.IsCancellationRequested || window.TryGetPlatformHandle() is null) return;
                        if (OperatingSystem.IsMacOS()) MacLoginLaunch.RequestActivation();
                        window.ShowFromTray();
                    });
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { }
            catch (IOException ex)
            {
                Trace.TraceWarning("ViMarkdownの再表示要求を受け取れませんでした。 " + ex.Message);
                if (!stop.IsCancellationRequested) await Task.Delay(100).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException ex)
            {
                Trace.TraceWarning("ViMarkdownの再表示用パイプを開けませんでした。 " + ex.Message);
                return;
            }
        }
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
