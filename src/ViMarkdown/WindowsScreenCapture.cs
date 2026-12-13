using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using SkiaSharp;

namespace ViMarkdown;

internal static class WindowsScreenCapture
{
    private const uint ExtendedFrameBounds = 9;
    private const uint Cloaked = 14;
    private const uint VisibleFrameBorderThickness = 37;
    private const uint RenderFullContent = 2;

    internal static void CoverFullDisplay(Window overlay, PixelRect display)
    {
        if (overlay.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
        // Use the monitor's physical bounds, including any space reserved for the taskbar.
        const uint noActivate = 0x0010;
        if (!SetWindowPos(handle.Handle, (nint)(-1), display.X, display.Y, display.Width, display.Height, noActivate))
            System.Diagnostics.Trace.TraceWarning("選択ウィンドウを画面全体に配置できませんでした。 " +
                new Win32Exception(Marshal.GetLastPInvokeError()).Message);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    internal static List<CaptureWindowTarget> ListWindows()
    {
        var windows = new List<CaptureWindowTarget>();
        var shell = GetShellWindow();
        var className = new StringBuilder(256);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) ||
                shell == window ||
                (DwmGetWindowAttribute(window, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
                return true;
            // Desktop hosts and taskbars count as screen background for click capture.
            if (GetClassName(window, className, className.Capacity) > 0 &&
                className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                return true;
            if (!TryGetVisibleFrame(window, out var frame) &&
                !GetWindowRect(window, out frame)) return true;
            if (frame.Right > frame.Left && frame.Bottom > frame.Top)
                windows.Add(new CaptureWindowTarget(window, new Rect(frame.Left, frame.Top,
                    frame.Right - frame.Left, frame.Bottom - frame.Top)));
            return true;
        }, 0);
        return windows;
    }

    private static bool TryGetVisibleFrame(nint window, out NativeRect frame) =>
        DwmGetWindowAttribute(window, ExtendedFrameBounds, out frame, (uint)Marshal.SizeOf<NativeRect>()) == 0 &&
        frame.Right > frame.Left && frame.Bottom > frame.Top;

    private static PixelRect GetBounds(nint window)
    {
        if (!GetWindowRect(window, out var frame) || frame.Right <= frame.Left || frame.Bottom <= frame.Top)
            throw new InvalidOperationException("選択したウィンドウが見つかりません。");
        return new PixelRect(frame.Left, frame.Top, frame.Right - frame.Left, frame.Bottom - frame.Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint target, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out NativeRect value, uint size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, uint size);

    private static SKRectI? GetWindowCrop(nint window, PixelRect bounds)
    {
        if (!TryGetVisibleFrame(window, out var visible) ||
            visible.Left < bounds.X || visible.Top < bounds.Y ||
            visible.Right > bounds.Right || visible.Bottom > bounds.Bottom)
            return null;

        var crop = new SKRectI(visible.Left - bounds.X, visible.Top - bounds.Y,
            visible.Right - bounds.X, visible.Bottom - bounds.Y);

        // The visible rectangle includes the DWM-drawn border. PrintWindow can
        // leave that border black along the resize edges, below the caption.
        if (IsZoomed(window) ||
            DwmGetWindowAttribute(window, VisibleFrameBorderThickness, out int border, sizeof(uint)) != 0 ||
            border <= 0)
            return crop;

        var inner = new SKRectI(
            crop.Left > 0 ? crop.Left + border : crop.Left,
            crop.Top,
            crop.Right < bounds.Width ? crop.Right - border : crop.Right,
            crop.Bottom < bounds.Height ? crop.Bottom - border : crop.Bottom);
        return inner.Width > 0 && inner.Height > 0 ? inner : crop;
    }

    internal static byte[] Capture(PixelRect bounds, nint window)
    {
        SKRectI? crop = null;
        if (window != 0)
        {
            // PrintWindow draws relative to the full window rectangle, including resize borders.
            bounds = GetBounds(window);
            crop = GetWindowCrop(window, bounds);
        }
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) throw new Win32Exception();
        IntPtr memory = IntPtr.Zero, dib = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            memory = CreateCompatibleDC(screen);
            if (memory == IntPtr.Zero) throw new Win32Exception();
            var info = new BitmapHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapHeader>(),
                Width = bounds.Width, Height = -bounds.Height, Planes = 1, BitsPerPixel = 32
            };
            dib = CreateDIBSection(screen, ref info, 0, out var data, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new Win32Exception();
            previous = SelectObject(memory, dib);
            if (previous == IntPtr.Zero) throw new Win32Exception();
            const uint copyIncludingLayeredWindows = 0x40CC0020;
            bool captured = window == 0
                ? BitBlt(memory, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, copyIncludingLayeredWindows)
                : (PrintWindow(window, memory, RenderFullContent) || PrintWindow(window, memory, 0));
            if (!captured) throw new InvalidOperationException("選択した対象を撮影できません。");
            GdiFlush();

            using var bitmap = new SKBitmap(bounds.Width, bounds.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var pixels = new int[checked(bounds.Width * bounds.Height)];
            Marshal.Copy(data, pixels, 0, pixels.Length);
            for (var i = 0; i < pixels.Length; i++) pixels[i] |= unchecked((int)0xff000000);
            var destination = bitmap.GetPixels();
            if (destination == IntPtr.Zero) throw new InvalidOperationException("撮影画像をメモリに確保できません。");
            Marshal.Copy(pixels, 0, destination, pixels.Length);
            using var visibleBitmap = crop.HasValue ? new SKBitmap() : null;
            if (crop is { } area && !bitmap.ExtractSubset(visibleBitmap!, area))
                throw new InvalidOperationException("ウィンドウの可視範囲を切り出せません。");
            using var png = (visibleBitmap ?? bitmap).Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("画像をPNGに変換できません。");
            return png.ToArray();
        }
        finally
        {
            if (previous != IntPtr.Zero) SelectObject(memory, previous);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitsPerPixel;
        internal uint Compression, ImageSize;
        internal int XPixelsPerMeter, YPixelsPerMeter;
        internal uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info, uint usage,
        out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr dst, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, uint operation);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);
}
