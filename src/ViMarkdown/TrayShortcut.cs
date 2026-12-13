using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace ViMarkdown;

internal static class TrayShortcut
{
    internal static Action Register(Window window, char key, bool useAltOnWindows, Action pressed) =>
        OperatingSystem.IsMacOS() ? RegisterMac(key, pressed) : RegisterWindows(window, key, useAltOnWindows, pressed);

    private static Action RegisterWindows(Window window, char key, bool useAlt, Action pressed)
    {
        var id = 0x5600 + key;
        const uint hotKeyMessage = 0x0312;
        const uint alt = 0x0001, control = 0x0002, shift = 0x0004, noRepeat = 0x4000;
        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) throw new InvalidOperationException("ウィンドウのハンドルを取得できません。");

        IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == hotKeyMessage && hwnd == handle && wParam == (IntPtr)id)
            {
                handled = true;
                pressed();
            }
            return IntPtr.Zero;
        }

        Win32Properties.AddWndProcHookCallback(window, OnMessage);
        if (!RegisterHotKey(handle, id, (useAlt ? alt : control) | shift | noRepeat, key))
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            Win32Properties.RemoveWndProcHookCallback(window, OnMessage);
            throw error;
        }

        return () =>
        {
            UnregisterHotKey(handle, id);
            if (window.TryGetPlatformHandle() is not null) Win32Properties.RemoveWndProcHookCallback(window, OnMessage);
        };
    }

    private static Action RegisterMac(char key, Action pressed)
    {
        const uint keyClass = 0x6B657962; // 'keyb'
        const uint hotKeyPressed = 5;
        const uint directObject = 0x2D2D2D2D; // '----'
        const uint hotKeyIdType = 0x686B6964; // 'hkid'
        const int eventNotHandled = -9874;
        const uint command = 1 << 8, shift = 1 << 9;
        var virtualKey = key switch // Carbon ANSI virtual key codes
        {
            'D' => 0x02u,
            'M' => 0x2Eu,
            'N' => 0x2Du,
            'Z' => 0x06u,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        var id = new MacHotKeyId(0x56694D44, key); // 'ViMD'
        MacEventHandler handler = (_, eventRef, _) =>
        {
            if (GetEventParameter(eventRef, directObject, hotKeyIdType, IntPtr.Zero, 8, IntPtr.Zero, out var received) != 0 ||
                received != id) return eventNotHandled;
            pressed();
            return 0;
        };
        var target = GetApplicationEventTarget();
        var type = new MacEventType(keyClass, hotKeyPressed);
        var status = InstallEventHandler(target, handler, 1, ref type, IntPtr.Zero, out var listener);
        if (status != 0) throw new InvalidOperationException($"macOS イベントハンドラーを登録できません ({status})。");

        status = RegisterEventHotKey(virtualKey, command | shift, id, target, 0, out var hotKey);
        if (status != 0)
        {
            RemoveEventHandler(listener);
            throw new InvalidOperationException($"macOS のショートカットを登録できません ({status})。");
        }

        return () =>
        {
            UnregisterEventHotKey(hotKey);
            RemoveEventHandler(listener);
            GC.KeepAlive(handler);
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct MacEventType(uint Class, uint Kind);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct MacHotKeyId(uint Signature, uint Id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MacEventHandler(IntPtr next, IntPtr eventRef, IntPtr userData);

    private const string Hitoolbox = "/System/Library/Frameworks/Carbon.framework/Frameworks/HIToolbox.framework/HIToolbox";

    [DllImport(Hitoolbox)]
    private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Hitoolbox)]
    private static extern int InstallEventHandler(IntPtr target, MacEventHandler callback, nuint count,
        ref MacEventType type, IntPtr userData, out IntPtr listener);
    [DllImport(Hitoolbox)]
    private static extern int RemoveEventHandler(IntPtr listener);
    [DllImport(Hitoolbox)]
    private static extern int RegisterEventHotKey(uint key, uint modifiers, MacHotKeyId id, IntPtr target,
        uint options, out IntPtr hotKey);
    [DllImport(Hitoolbox)]
    private static extern int UnregisterEventHotKey(IntPtr hotKey);
    [DllImport(Hitoolbox)]
    private static extern int GetEventParameter(IntPtr eventRef, uint name, uint type, IntPtr actualType,
        nuint bufferSize, IntPtr actualSize, out MacHotKeyId data);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
