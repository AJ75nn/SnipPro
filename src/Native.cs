using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace SnipPro;

/// <summary>Win32 calls WPF has no wrapper for. All coordinates are physical screen pixels.</summary>
static class Native
{
    public const int WmHotkey = 0x0312;
    public const uint ModNoRepeat = 0x4000;
    public const uint VkSnapshot = 0x2C;
    public const uint ExcludeFromCapture = 0x11;

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] public static extern nint SetWindowsHookEx(int kind, KeyProc callback, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandle(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackagePath(ref int length, char[] path);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] internal static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Gdi.Point point, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    public delegate nint KeyProc(int code, nint message, nint data);

    public const int WhKeyboardLowLevel = 13, WhMouseLowLevel = 14;
    public const uint KeyUp = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyEvent { public uint Key, Scan, Flags, Time; public nuint Extra; }

    /// <summary>Whether Shift, Ctrl, Alt or a Windows key is down right now.</summary>
    public static bool ModifierHeld => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => GetAsyncKeyState(key) < 0);

    /// <summary>Which keys are down that make a shortcut out of another key. AltGr is the right Alt key.</summary>
    public static (bool Ctrl, bool Alt, bool Shift, bool Win, bool AltGr) HeldKeys =>
        (GetAsyncKeyState(0x11) < 0, GetAsyncKeyState(0x12) < 0, GetAsyncKeyState(0x10) < 0, GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0, GetAsyncKeyState(0xA5) < 0);

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, nint process);
    [DllImport("user32.dll")] static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint key, uint scan, byte[] state, StringBuilder text, int size, uint flags, nint layout);

    /// <summary>Whether a key types a sign together with Ctrl+Alt, on the keyboard of the program in front.</summary>
    public static bool Types(uint key, uint scan)
    {
        const byte down = 0x80;
        const uint leaveStateAlone = 4;
        var state = new byte[256];
        foreach (int held in new[] { 0x11, 0x12, 0xA2, 0xA4 }) state[held] = down;
        if (GetAsyncKeyState(0x10) < 0) state[0x10] = down;
        return ToUnicodeEx(key, scan, state, new StringBuilder(8), 8, leaveStateAlone, GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), 0))) != 0;
    }

    /// <summary>Also right when another program has the keyboard.</summary>
    public static bool CtrlHeld => GetAsyncKeyState(0x11) < 0;

    public static void PressKey(uint key)
    {
        const uint up = 2;
        keybd_event((byte)key, 0, 0, 0);
        keybd_event((byte)key, 0, up, 0);
    }

    /// <summary>The folder of the package this program has the identity of, or null without one.</summary>
    public static string? PackageFolder()
    {
        var path = new char[1024];
        int length = path.Length;
        return GetCurrentPackagePath(ref length, path) == 0 ? new string(path, 0, length - 1) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    /// <summary>Places a window in physical pixels, whatever the scaling of the monitors it covers.</summary>
    public static void Place(Window window, Int32Rect r)
    {
        const uint noZOrder = 4, noActivate = 0x10;
        SetWindowPos(new WindowInteropHelper(window).Handle, 0, r.X, r.Y, r.Width, r.Height, noZOrder | noActivate);
    }

    /// <summary>Where a window is, in physical pixels.</summary>
    public static Int32Rect Bounds(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var r);
        return new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Lets mouse clicks fall through a transparent (layered) window to whatever is underneath, or ends that.</summary>
    public static void MakeClickThrough(Window window, bool on = true)
    {
        const int exStyle = -20, transparent = 0x20, noActivate = 0x08000000;
        var hwnd = new WindowInteropHelper(window).Handle;
        int style = GetWindowLong(hwnd, exStyle) & ~(transparent | noActivate);
        SetWindowLong(hwnd, exStyle, on ? style | transparent | noActivate : style);
    }

    /// <summary>For the messages of a window that may become larger than the screen. Windows would cut it off there, and squeeze what is in it.</summary>
    public static nint AllowAnySize(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int getMinMaxInfo = 0x24, maxTrackSize = 32;
        if (message != getMinMaxInfo) return 0;
        Marshal.WriteInt32(l, maxTrackSize, short.MaxValue);
        Marshal.WriteInt32(l, maxTrackSize + 4, short.MaxValue);
        // Not marked as handled, because WPF has to read the limits too.
        return 0;
    }

    /// <summary>For the messages of a window that is narrower than Windows wants windows to be (136 pixels).</summary>
    public static nint AllowNarrow(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int getMinMaxInfo = 0x24, minTrackSize = 24;
        if (message == getMinMaxInfo) Marshal.WriteInt32(l, minTrackSize, 1);
        // As above, WPF has to read it too.
        return 0;
    }

    /// <summary>Keeps a window that stays open out of Alt+Tab.</summary>
    public static void HideFromSwitcher(IntPtr hwnd)
    {
        const int exStyle = -20, toolWindow = 0x80;
        SetWindowLong(hwnd, exStyle, GetWindowLong(hwnd, exStyle) | toolWindow);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public int Size, Flags; public IntPtr Handle; public int X, Y; }

    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);

    /// <summary>Draws the mouse pointer, which screen grabs leave out, into a picture of the screen that begins at a point. Gives its box, or null when it is hidden.</summary>
    public static Gdi.Rectangle? DrawPointer(Gdi.Graphics g, int left, int top)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || info.Flags != 1 || info.Handle == 0) return null;
        using var cursor = new Forms.Cursor(info.Handle);
        var box = new Gdi.Rectangle(new Gdi.Point(info.X - left - cursor.HotSpot.X, info.Y - top - cursor.HotSpot.Y), cursor.Size);
        cursor.Draw(g, box);
        return box;
    }

    /// <summary>The mouse pointer as an element that lies where it is on the screen, or null when it is hidden.</summary>
    public static Mark? GrabPointer(Int32Rect screen)
    {
        const int side = 256;
        var at = Forms.Cursor.Position;
        // Windows does not tell how see-through it is. Drawn on black and on white, the difference shows it.
        Gdi.Rectangle? box = null;
        int[] On(Gdi.Color back)
        {
            using var bmp = new Gdi.Bitmap(side, side, Gdi.Imaging.PixelFormat.Format32bppRgb);
            using (var g = Gdi.Graphics.FromImage(bmp))
            {
                g.Clear(back);
                box = DrawPointer(g, at.X - side / 2, at.Y - side / 2);
            }
            return Imaging.Pixels(ToImage(bmp));
        }
        var (black, white) = (On(Gdi.Color.Black), On(Gdi.Color.White));
        if (box == null) return null;
        var pixels = black.Zip(white).Select(p =>
        {
            int seen = Math.Max(0, (p.Second & 255) - (p.First & 255));
            // Pointers such as the text cursor turn the colors around. They are drawn black.
            return (p.First & 255) > (p.Second & 255) ? unchecked((int)0xFF000000) : 255 - seen << 24 | p.First & 0xFFFFFF;
        }).ToArray();
        return Imaging.Trim(Imaging.FromPixels(pixels, side, side)) is { } part ? Mark.Picture(part.Image, part.At + new Vector(at.X - side / 2 - screen.X, at.Y - side / 2 - screen.Y)) : null;
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr context, int x, int y);

    public static System.Windows.Media.Color? ScreenColor() => ScreenColor(Forms.Cursor.Position);

    internal static System.Windows.Media.Color? ScreenColor(Gdi.Point at)
    {
        var context = GetDC(IntPtr.Zero);
        if (context == IntPtr.Zero) return null;
        try { return FromColorRef(GetPixel(context, at.X, at.Y)); }
        finally { ReleaseDC(IntPtr.Zero, context); }
    }

    internal static System.Windows.Media.Color? FromColorRef(uint value) => value == uint.MaxValue ? null :
        System.Windows.Media.Color.FromRgb((byte)value, (byte)(value >> 8), (byte)(value >> 16));

    /// <summary>The rectangle around all monitors. Its origin is negative when a monitor sits left of or above the main one.</summary>
    public static Int32Rect VirtualScreen
    {
        get { var r = Forms.SystemInformation.VirtualScreen; return new Int32Rect(r.X, r.Y, r.Width, r.Height); }
    }

    /// <summary>Scaling of the monitor at a screen point: 1 is 100%.</summary>
    public static double ScaleAt(int x, int y) =>
        GetDpiForMonitor(MonitorFromPoint(new Gdi.Point(x, y), 2), 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

    public static BitmapSource GrabScreen(Int32Rect r)
    {
        using var bmp = new Gdi.Bitmap(r.Width, r.Height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Gdi.Graphics.FromImage(bmp)) g.CopyFromScreen(r.X, r.Y, 0, 0, bmp.Size);
        return ToImage(bmp);
    }

    static BitmapSource ToImage(Gdi.Bitmap bmp)
    {
        var data = bmp.LockBits(new Gdi.Rectangle(0, 0, bmp.Width, bmp.Height), Gdi.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
        try
        {
            return Imaging.Normalize(BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * bmp.Height, data.Stride));
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>The open windows, topmost first. Frames leave out the invisible resize borders.</summary>
    public static List<WindowInfo> OpenWindows()
    {
        const int cloaked = 14, exStyle = -20, transparent = 0x20;
        var windows = new List<WindowInfo>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || (GetWindowLong(hwnd, exStyle) & transparent) != 0) return true;
            // Windows parked on other virtual desktops count as visible but are cloaked.
            if (DwmGetWindowAttribute(hwnd, cloaked, out int hidden, 4) == 0 && hidden != 0) return true;
            // What does not show in screen pictures, such as SnipPro's cards, can't be snipped either.
            if (GetWindowDisplayAffinity(hwnd, out uint affinity) && affinity == ExcludeFromCapture) return true;
            var text = new StringBuilder(256);
            GetClassName(hwnd, text, 256);
            if (text.ToString() is "Progman" or "WorkerW") return true;
            if (Frame(hwnd) is not { } frame || frame.Width <= 8 || frame.Height <= 8) return true;
            text.Clear();
            GetWindowText(hwnd, text, 256);
            windows.Add(new WindowInfo(hwnd, frame, text.Length > 0 ? text.ToString() : "Window"));
            return true;
        }, 0);
        return windows;
    }

    static Int32Rect? Frame(IntPtr hwnd)
    {
        const int extendedFrame = 9;
        return DwmGetWindowAttribute(hwnd, extendedFrame, out NativeRect r, Marshal.SizeOf<NativeRect>()) == 0 && r.Right > r.Left && r.Bottom > r.Top
            ? new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;
    }

    /// <summary>Picture of a whole window even where others cover it. Null when the window can't draw itself this way.</summary>
    public static BitmapSource? GrabWindow(IntPtr hwnd)
    {
        const uint renderFullContent = 2;
        // Asking a frozen program to draw itself would freeze this one too.
        if (IsHungAppWindow(hwnd) || !GetWindowRect(hwnd, out var outer) || Frame(hwnd) is not { } frame) return null;
        using var bmp = new Gdi.Bitmap(outer.Right - outer.Left, outer.Bottom - outer.Top, Gdi.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Gdi.Graphics.FromImage(bmp))
        {
            var dc = g.GetHdc();
            bool drawn = PrintWindow(hwnd, dc, renderFullContent);
            g.ReleaseHdc(dc);
            if (!drawn) return null;
        }
        var whole = ToImage(bmp);
        var visible = Box.ToPixels(new Rect(frame.X - outer.Left, frame.Y - outer.Top, frame.Width, frame.Height), whole.PixelWidth, whole.PixelHeight);
        if (visible.IsEmpty) return null;
        var image = Imaging.Crop(whole, visible);
        // Some programs hand back one flat colour instead of their content.
        var pixels = Imaging.Pixels(image);
        return Array.TrueForAll(pixels, p => p == pixels[0]) ? null : image;
    }

    /// <summary>Turns the mouse wheel by notches at the pointer; negative scrolls down.</summary>
    public static void Wheel(int notches)
    {
        const uint wheel = 0x0800;
        mouse_event(wheel, 0, 0, unchecked((uint)(notches * 120)), 0);
    }
}

/// <param name="Frame">Physical screen pixels.</param>
sealed record WindowInfo(IntPtr Handle, Int32Rect Frame, string Title);
