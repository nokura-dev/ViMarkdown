using System.Runtime.InteropServices;

namespace ViMarkdown;

internal static class MacLoginLaunch
{
    private const uint OpenApplication = 0x6F617070; // 'oapp'
    private const uint PropertyData = 0x70726474; // 'prdt'
    private const uint LoginItem = 0x6C676974; // 'lgit'
    private static readonly LaunchObserver ObserverCallback = OnDidFinishLaunching;
    private static Action<bool>? _onLaunch;

    internal static bool TryObserve(Action<bool> onLaunch)
    {
        // A bundled app receives Cocoa launch events. CLI and development runs use normal startup.
        var executableDirectory = new DirectoryInfo(AppContext.BaseDirectory);
        if (!OperatingSystem.IsMacOS() || executableDirectory.Name != "MacOS" ||
            executableDirectory.Parent?.Parent?.Extension != ".app") return false;

        var name = SendString(GetClass("NSString"), Selector("stringWithUTF8String:"),
            "NSApplicationDidFinishLaunchingNotification");
        var observerClass = AllocateClass(GetClass("NSObject"), "ViMarkdownLaunchObserver", 0);
        if (observerClass == IntPtr.Zero) return false;
        var callback = Selector("applicationDidFinishLaunching:");
        if (!AddMethod(observerClass, callback, Marshal.GetFunctionPointerForDelegate(ObserverCallback), "v@:@"))
        {
            DisposeClass(observerClass);
            return false;
        }
        RegisterClass(observerClass);

        var observer = Send(Send(observerClass, Selector("alloc")), Selector("init"));
        if (observer == IntPtr.Zero) return false;
        _onLaunch = onLaunch;
        AddObserver(NotificationCenter(), Selector("addObserver:selector:name:object:"), observer, callback, name, IntPtr.Zero);
        return true;
    }

    private static void OnDidFinishLaunching(IntPtr observer, IntPtr selector, IntPtr notification)
    {
        // AppKit's current Apple event is available during this notification, before returning to the run loop.
        var manager = Send(GetClass("NSAppleEventManager"), Selector("sharedAppleEventManager"));
        var appleEvent = Send(manager, Selector("currentAppleEvent"));
        var login = ReadCode(appleEvent, Selector("eventID")) == OpenApplication &&
            ReadCode(SendCode(appleEvent, Selector("paramDescriptorForKeyword:"), PropertyData),
                Selector("enumCodeValue")) == LoginItem;

        SendObject(NotificationCenter(), Selector("removeObserver:"), observer);
        Send(observer, Selector("release"));
        var onLaunch = _onLaunch;
        _onLaunch = null;
        onLaunch?.Invoke(login);
    }

    private static IntPtr NotificationCenter() => Send(GetClass("NSNotificationCenter"), Selector("defaultCenter"));

    internal static void RequestActivation()
    {
        var app = Send(GetClass("NSApplication"), Selector("sharedApplication"));
        if (OperatingSystem.IsMacOSVersionAtLeast(14))
            SendVoid(app, Selector("activate"));
        else
            SendBool(app, Selector("activateIgnoringOtherApps:"), true);
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LaunchObserver(IntPtr observer, IntPtr selector, IntPtr notification);
    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern IntPtr GetClass(string name);
    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern IntPtr Selector(string name);
    [DllImport(ObjC, EntryPoint = "objc_allocateClassPair")]
    private static extern IntPtr AllocateClass(IntPtr superclass, string name, nuint extraBytes);
    [DllImport(ObjC, EntryPoint = "objc_registerClassPair")]
    private static extern void RegisterClass(IntPtr type);
    [DllImport(ObjC, EntryPoint = "objc_disposeClassPair")]
    private static extern void DisposeClass(IntPtr type);
    [DllImport(ObjC, EntryPoint = "class_addMethod")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool AddMethod(IntPtr type, IntPtr selector, IntPtr implementation, string encoding);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendString(IntPtr receiver, IntPtr selector, string value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendCode(IntPtr receiver, IntPtr selector, uint code);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern uint ReadCode(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendObject(IntPtr receiver, IntPtr selector, IntPtr argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void AddObserver(IntPtr receiver, IntPtr selector, IntPtr observer,
        IntPtr callback, IntPtr name, IntPtr sender);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);
}
