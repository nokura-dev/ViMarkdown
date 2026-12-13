using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using SkiaSharp;

namespace ViMarkdown;

internal static class MacScreenCapture
{
    private const string Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    internal static bool EnsurePermission() => CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess();

    internal static async Task<byte[]> CaptureAsync(ScreenCaptureTarget target, CancellationToken token)
    {
        if (target.IsRectangle)
        {
            var display = DisplayBounds(target.Display);
            if (display.Width > 0 && display.Height > 0 && target.Area.Y == display.Y && target.Area != display)
            {
                // screencapture can ignore a rectangle at the menu-bar edge. Capture the display and crop it here.
                var image = await CaptureAsync(new ScreenCaptureTarget(display, target.Display), token);
                token.ThrowIfCancellationRequested();
                return CropDisplayImage(image, display, target.Area);
            }
        }

        var temporary = Directory.CreateTempSubdirectory("vimarkdown-capture-");
        try
        {
            var path = Path.Combine(temporary.FullName, "capture.png");
            var area = target.Area;
            var selection = target.WindowId != 0
                ? FormattableString.Invariant($"-l{target.WindowId}")
                : FormattableString.Invariant($"-R{area.X},{area.Y},{area.Width},{area.Height}");
            var start = new ProcessStartInfo("/usr/sbin/screencapture")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                ArgumentList = { "-x", "-o", "-tpng", selection, path }
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException("撮影を開始できません。");
            var errors = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync();
                throw;
            }

            var error = (await errors).Trim();
            if (process.ExitCode != 0 || !File.Exists(path))
                throw new InvalidOperationException(error.Length > 0 ? error : "選択した対象を撮影できません。");
            return await File.ReadAllBytesAsync(path, token);
        }
        finally { temporary.Delete(recursive: true); }
    }

    private static byte[] CropDisplayImage(byte[] png, PixelRect display, PixelRect area)
    {
        using var source = SKBitmap.Decode(png) ?? throw new InvalidOperationException("撮影画像を読み込めません。");
        var scaleX = source.Width / (double)display.Width;
        var scaleY = source.Height / (double)display.Height;
        var bounds = new SKRectI(
            Math.Clamp((int)Math.Floor((area.X - display.X) * scaleX), 0, source.Width),
            Math.Clamp((int)Math.Floor((area.Y - display.Y) * scaleY), 0, source.Height),
            Math.Clamp((int)Math.Ceiling((area.Right - display.X) * scaleX), 0, source.Width),
            Math.Clamp((int)Math.Ceiling((area.Bottom - display.Y) * scaleY), 0, source.Height));
        using var cropped = new SKBitmap();
        if (!source.ExtractSubset(cropped, bounds))
            throw new InvalidOperationException("選択した範囲を切り出せません。");
        using var encoded = cropped.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("選択範囲をPNGに変換できません。");
        return encoded.ToArray();
    }

    internal static Point PointerPosition()
    {
        var input = CGEventCreate(0);
        if (input == 0) throw new InvalidOperationException("ポインターの位置を取得できません。");
        try
        {
            var position = CGEventGetLocation(input);
            return new Point(position.X, position.Y);
        }
        finally { CFRelease(input); }
    }

    internal static bool IsLeftButtonDown() => CGEventSourceButtonState(0, 0);

    internal static PixelRect DisplayAt(Point point)
    {
        if (CGGetDisplaysWithPoint(new NativePoint(point.X, point.Y), 1, out var display, out var count) != 0 || count == 0)
            return default;
        return DisplayBounds(display);
    }

    internal static PixelRect DisplayBounds(Screen screen) =>
        screen.TryGetPlatformHandle() is { HandleDescriptor: "CGDirectDisplayID" } handle
            ? DisplayBounds((uint)handle.Handle) : default;

    private static PixelRect DisplayBounds(uint display)
    {
        var bounds = CGDisplayBounds(display);
        return new PixelRect((int)bounds.Origin.X, (int)bounds.Origin.Y, (int)bounds.Width, (int)bounds.Height);
    }

    internal static void CoverFullDisplay(Window overlay, PixelRect display)
    {
        if (overlay.TryGetPlatformHandle() is not { } handle) return;
        var window = handle.HandleDescriptor switch
        {
            "NSWindow" => handle.Handle,
            "NSView" => Send(handle.Handle, Selector("window")),
            _ => IntPtr.Zero
        };
        if (window == IntPtr.Zero) return;

        // Avalonia's floating level is below the system menu bar.
        const int popupMenuLevelKey = 11;
        SetWindowLevel(window, Selector("setLevel:"), CGWindowLevelForKey(popupMenuLevelKey));
        if (display.Width <= 0 || display.Height <= 0) return;
        // Quartz starts at the top of the primary screen; AppKit starts at its bottom.
        var primary = DisplayBounds(CGMainDisplayID());
        var frame = new NativeRect(new NativePoint(display.X, primary.Bottom - display.Bottom),
            display.Width, display.Height);
        SetWindowFrame(window, Selector("setFrame:display:"), frame, true);
    }

    internal static List<CaptureWindowTarget> ListWindows()
    {
        const uint onScreenExcludingDesktop = (1 << 0) | (1 << 4);
        var array = CGWindowListCopyWindowInfo(onScreenExcludingDesktop, 0);
        if (array == 0) return [];
        nint layerKey = 0, boundsKey = 0, idKey = 0;
        try
        {
            layerKey = CreateKey("kCGWindowLayer");
            boundsKey = CreateKey("kCGWindowBounds");
            idKey = CreateKey("kCGWindowNumber");

            var windows = new List<CaptureWindowTarget>();
            var count = CFArrayGetCount(array);
            for (nint i = 0; i < count; i++)
            {
                var entry = CFArrayGetValueAtIndex(array, i);
                if (!TryReadInt(entry, layerKey, out var layer) || layer != 0 ||
                    !TryReadInt(entry, idKey, out var id) || id <= 0) continue;

                var bounds = CFDictionaryGetValue(entry, boundsKey);
                if (bounds == 0 || !CGRectMakeWithDictionaryRepresentation(bounds, out var rect) ||
                    rect.Width <= 0 || rect.Height <= 0) continue;

                windows.Add(new CaptureWindowTarget(id,
                    new Rect(rect.Origin.X, rect.Origin.Y, rect.Width, rect.Height)));
            }
            return windows;
        }
        finally
        {
            if (idKey != 0) CFRelease(idKey);
            if (boundsKey != 0) CFRelease(boundsKey);
            if (layerKey != 0) CFRelease(layerKey);
            CFRelease(array);
        }
    }

    private static nint CreateKey(string key)
    {
        const uint utf8 = 0x08000100;
        var value = CFStringCreateWithCString(0, key, utf8);
        return value != 0 ? value : throw new InvalidOperationException("ウィンドウ情報の取得を開始できません。");
    }

    private static bool TryReadInt(nint entry, nint key, out int value)
    {
        const nint signedInt32 = 3;
        var number = CFDictionaryGetValue(entry, key);
        value = 0;
        return number != 0 && CFNumberGetValue(number, signedInt32, out value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(double X, double Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(NativePoint Origin, double Width, double Height);

    [DllImport(Graphics)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(Graphics)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGRequestScreenCaptureAccess();

    [DllImport(Graphics)]
    private static extern nint CGEventCreate(nint source);

    [DllImport(Graphics)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGEventSourceButtonState(int state, uint button);

    [DllImport(Graphics)]
    private static extern NativePoint CGEventGetLocation(nint input);

    [DllImport(Graphics)]
    private static extern int CGGetDisplaysWithPoint(NativePoint point, uint maximum, out uint display, out uint count);

    [DllImport(Graphics)]
    private static extern NativeRect CGDisplayBounds(uint display);

    [DllImport(Graphics)]
    private static extern uint CGMainDisplayID();

    [DllImport(Graphics)]
    private static extern int CGWindowLevelForKey(int key);

    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern IntPtr Selector(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetWindowLevel(IntPtr receiver, IntPtr selector, nint level);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetWindowFrame(IntPtr receiver, IntPtr selector, NativeRect frame,
        [MarshalAs(UnmanagedType.I1)] bool display);

    [DllImport(Graphics)]
    private static extern nint CGWindowListCopyWindowInfo(uint options, uint relativeToWindow);

    [DllImport(Foundation)]
    private static extern void CFRelease(nint value);

    [DllImport(Graphics)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGRectMakeWithDictionaryRepresentation(nint dictionary, out NativeRect rect);

    [DllImport(Foundation)]
    private static extern nint CFArrayGetCount(nint array);

    [DllImport(Foundation)]
    private static extern nint CFArrayGetValueAtIndex(nint array, nint index);

    [DllImport(Foundation)]
    private static extern nint CFDictionaryGetValue(nint dictionary, nint key);

    [DllImport(Foundation)]
    private static extern nint CFStringCreateWithCString(nint allocator, string value, uint encoding);

    [DllImport(Foundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFNumberGetValue(nint number, nint type, out int value);
}
