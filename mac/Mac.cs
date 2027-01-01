using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Platform;

namespace SnipPro;

/// <summary>What only macOS itself can do. Screen positions are points, counted from the top left of the main display.</summary>
static class Mac
{
    const string Objc = "/usr/lib/libobjc.dylib", Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics",
        Core = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    // Rect and Point have the layout of CGRect and CGPoint.
    [DllImport(Graphics)] static extern int CGGetActiveDisplayList(uint max, uint[] displays, out uint count);
    [DllImport(Graphics)] static extern Rect CGDisplayBounds(uint display);
    [DllImport(Graphics)] static extern uint CGMainDisplayID();
    [DllImport(Graphics)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGPreflightScreenCaptureAccess();
    [DllImport(Graphics)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRequestScreenCaptureAccess();
    [DllImport(Graphics)] static extern nint CGEventCreate(nint source);
    [DllImport(Graphics)] static extern Point CGEventGetLocation(nint e);
    [DllImport(Graphics)] static extern nint CGWindowListCopyWindowInfo(uint options, uint relativeTo);
    [DllImport(Graphics)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRectMakeWithDictionaryRepresentation(nint dictionary, out Rect rect);

    [DllImport(Core)] static extern nint CFArrayGetCount(nint array);
    [DllImport(Core)] static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(Core)] static extern nint CFDictionaryGetValue(nint dictionary, nint key);
    [DllImport(Core)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFNumberGetValue(nint number, nint type, out double value);
    [DllImport(Core)] static extern nint CFStringCreateWithCString(nint allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);
    [DllImport(Core)] static extern void CFRelease(nint thing);

    [DllImport(Objc)] static extern nint objc_getClass(string name);
    [DllImport(Objc)] static extern nint sel_registerName(string name);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint message);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint message, nint value);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern void Send(nint to, nint message, Rect rect, [MarshalAs(UnmanagedType.I1)] bool display);

    // ---- Displays and windows ----------------------------------------------------------------------------------

    /// <summary>The displays, the main one first.</summary>
    public static Rect[] Displays()
    {
        var ids = new uint[32];
        CGGetActiveDisplayList((uint)ids.Length, ids, out uint count);
        return [.. ids[..(int)count].Select(CGDisplayBounds)];
    }

    public static Point Pointer
    {
        get
        {
            nint e = CGEventCreate(0);
            try { return CGEventGetLocation(e); }
            finally { CFRelease(e); }
        }
    }

    /// <summary>Frames of the open windows, topmost first.</summary>
    public static List<Rect> Windows()
    {
        const uint onScreen = 1, noDesktop = 16;
        const nint numberAsDouble = 13;
        nint list = CGWindowListCopyWindowInfo(onScreen | noDesktop, 0), bounds = Text("kCGWindowBounds"), layer = Text("kCGWindowLayer"), alpha = Text("kCGWindowAlpha");
        var frames = new List<Rect>();
        for (nint i = 0; list != 0 && i < CFArrayGetCount(list); i++)
        {
            nint window = CFArrayGetValueAtIndex(list, i);
            double Number(nint key) => CFDictionaryGetValue(window, key) is not 0 and var number && CFNumberGetValue(number, numberAsDouble, out double value) ? value : 0;
            // Layer 0 has the windows of programs. The menu bar, the Dock and what floats is on others.
            if (Number(layer) == 0 && Number(alpha) > 0 && CGRectMakeWithDictionaryRepresentation(CFDictionaryGetValue(window, bounds), out var frame) && frame is { Width: > 8, Height: > 8 }) frames.Add(frame);
        }
        foreach (nint thing in new[] { list, bounds, layer, alpha }) if (thing != 0) CFRelease(thing);
        return frames;
    }

    static nint Text(string text) => CFStringCreateWithCString(0, text, 0x08000100);

    // ---- Screen pictures ---------------------------------------------------------------------------------------

    /// <summary>Without this permission, macOS gives out pictures of the empty desktop.</summary>
    public static bool MayCapture => CGPreflightScreenCaptureAccess();

    /// <summary>Lets macOS ask the user, which it only does once, and puts SnipPro in the list of its settings.</summary>
    public static void AskToCapture() => CGRequestScreenCaptureAccess();

    public static void OpenCaptureSettings() => Process.Start("/usr/bin/open", ["x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture"]);

    /// <summary>A display in its real pixels.</summary>
    public static async Task<BitmapSource> Grab(Rect display)
    {
        // The tool of macOS, because the calls for this keep changing from one version to the next.
        string path = Path.Combine(Path.GetTempPath(), $"SnipPro {Guid.NewGuid():N}.png");
        try
        {
            var start = new ProcessStartInfo("/usr/sbin/screencapture", ["-x", FormattableString.Invariant($"-R{display.X},{display.Y},{display.Width},{display.Height}"), path]) { RedirectStandardError = true };
            using var tool = Process.Start(start)!;
            string error = await tool.StandardError.ReadToEndAsync();
            await tool.WaitForExitAsync();
            if (!File.Exists(path)) throw new IOException(error.Trim() is { Length: > 0 } reason ? reason : "screencapture");
            return await Task.Run(() => Imaging.Load(path));
        }
        finally { File.Delete(path); }
    }

    // ---- Own windows -------------------------------------------------------------------------------------------

    static nint Handle(Window window) => (window.TryGetPlatformHandle() as IMacOSTopLevelPlatformHandle)?.NSWindow ?? 0;

    static void Set(nint thing, string what, nint value) => Send(thing, sel_registerName(what), value);

    /// <summary>Puts a window over a whole display, with the menu bar and the Dock.</summary>
    public static void Cover(Window window, Rect display)
    {
        if (Handle(window) is not (not 0 and var handle)) return;
        const nint everySpace = 1, stationary = 16, besideFullScreen = 256, noAnimation = 2;
        Set(handle, "setCollectionBehavior:", everySpace | stationary | besideFullScreen);
        Set(handle, "setAnimationBehavior:", noAnimation);
        Set(handle, "setHasShadow:", 0);
        Raise(window, true);
        // Here macOS counts from the bottom of the main display.
        Send(handle, sel_registerName("setFrame:display:"), display with { Y = CGDisplayBounds(CGMainDisplayID()).Height - display.Bottom }, true);
    }

    /// <summary>A window that covers the screen has to go down while a dialog is open, or it could hide the dialog and lock the user out.</summary>
    public static void Raise(Window window, bool up)
    {
        const nint normal = 0, belowPopups = 100;
        if (Handle(window) is not 0 and var handle) Set(handle, "setLevel:", up ? belowPopups : normal);
    }

    /// <summary>Whether SnipPro is in the Dock and has a menu bar, like other programs with windows.</summary>
    public static void ShowInDock(bool show)
    {
        const nint regular = 0, accessory = 1;
        if (OperatingSystem.IsMacOS()) Set(Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication")), "setActivationPolicy:", show ? regular : accessory);
    }

    // ---- Hotkey ------------------------------------------------------------------------------------------------

    struct EventType { public uint Class, Kind; }
    struct HotkeyId { public uint Signature, Id; }
    delegate int EventHandler(nint next, nint e, nint data);

    [DllImport(Carbon)] static extern nint GetApplicationEventTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(nint target, EventHandler handler, nint count, EventType[] types, nint data, out nint reference);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint key, uint modifiers, HotkeyId id, nint target, uint options, out nint reference);

    /// <summary>macOS keeps calling this, so .NET must not collect it.</summary>
    static EventHandler? hotkey;
    static readonly Dictionary<uint,nint> registrations = [];
    static Dictionary<uint,int> actions = [];
    [DllImport(Carbon)] static extern int GetEventParameter(nint e, uint name, uint type, nint actualType, uint size, nint actualSize, out HotkeyId id);
    internal const string Keys = "ASDFHGZXCV BQWERYT123465=97-80]OU[IP LJ'K;\\,/NM.";
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(nint reference);

    /// <summary>Calls back on the configured shortcut, initially Shift, Command and 2, in any program. This needs no permission. False when it can't be had.</summary>
    public static bool Hotkey(Action<int> pressed)
    {
        const uint keyboard = 0x6B657962 /* 'keyb' */, hotkeyPressed = 5;
        hotkey = (_, e, _) =>
        {
            if (GetEventParameter(e,0x2D2D2D2D,0x686B6964,0,8,0,out var id) == 0 &&
                id.Signature == 0x536E6970 && actions.TryGetValue(id.Id,out int action)) pressed(action);
            return 0;
        };
        if (InstallEventHandler(GetApplicationEventTarget(), hotkey, 1, [new() { Class = keyboard, Kind = hotkeyPressed }], 0, out _) != 0)
        {
            hotkey = null;
            return false;
        }
        return Bind(Preferences.Current);
    }

    public static bool Bind(Preferences p)
    {
        int key = Keys.IndexOf(p.Key, StringComparison.Ordinal);
        uint flags = 0x100u | (p.Shift ? 0x200u : 0) | (p.Option ? 0x800u : 0) | (p.Control ? 0x1000u : 0);
        if (hotkey == null || key < 0) return false;
        var desired = new Dictionary<uint,int> { [(uint)key | (flags << 8)] = -1 };
        for (int i=0; i<p.OtherKeys.Length; i++)
        {
            if (p.OtherKeys[i] == '-') continue;
            int code = Keys.IndexOf(p.OtherKeys[i]);
            if (code < 0 || !desired.TryAdd((uint)code | (0x300u << 8),i)) return false;
        }
        // Reserve all new combinations before releasing the old ones.
        var added = new Dictionary<uint,nint>();
        foreach (uint id in desired.Keys.Except(registrations.Keys))
        {
            if (RegisterEventHotKey(id & 255, id >> 8, new() { Signature = 0x536E6970, Id = id }, GetApplicationEventTarget(), 0, out var next) != 0)
            {
                foreach (var handle in added.Values) UnregisterEventHotKey(handle);
                return false;
            }
            added[id] = next;
        }
        foreach (var id in registrations.Keys.Except(desired.Keys).ToArray())
        {
            UnregisterEventHotKey(registrations[id]);
            registrations.Remove(id);
        }
        foreach (var pair in added) registrations.Add(pair.Key,pair.Value);
        actions = desired;
        return true;
    }
}
