using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace SnipPro;

/// <summary>
/// Catches a key before Windows acts on it. Windows 11 opens its own Snipping Tool with PrtScn, even when another program has registered that key.
/// </summary>
sealed class KeyCatcher
{
    /// <summary>A key code that no keyboard has. SnipPro registers it as a hotkey and sends it to itself, because only a hotkey allows it to come to the front.</summary>
    public const uint Signal = 0xE8;

    readonly uint key;
    readonly Action pressed;
    // Windows only holds a pointer to it, so it must not be collected.
    readonly Native.KeyProc hook;
    Dispatcher? loop;
    bool held;

    public KeyCatcher(uint key, Action pressed)
    {
        (this.key, this.pressed) = (key, pressed);
        hook = Hook;
    }

    /// <summary>Starts to listen, on a thread of its own: every key press on the computer waits for the answer, also while SnipPro is busy.</summary>
    public void Start()
    {
        if (loop != null) return;
        held = false;
        using var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            loop = Dispatcher.CurrentDispatcher;
            nint id = Native.SetWindowsHookEx(Native.WhKeyboardLowLevel, hook, Native.GetModuleHandle(null), 0);
            ready.Set();
            Dispatcher.Run();
            Native.UnhookWindowsHookEx(id);
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Keys" }.Start();
        ready.Wait();
    }

    /// <summary>Gives the key back to Windows.</summary>
    public void Stop()
    {
        loop?.BeginInvokeShutdown(DispatcherPriority.Send);
        loop = null;
    }

    nint Hook(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var e = Marshal.PtrToStructure<Native.KeyEvent>(data);
            if (Takes(e.Key, (e.Flags & Native.KeyUp) == 0, e.Key == key && Native.ModifierHeld)) return 1;
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    /// <summary>Whether SnipPro keeps this key event for itself. Combinations such as Alt+PrtScn still belong to Windows.</summary>
    internal bool Takes(uint code, bool down, bool combined)
    {
        if (code != key) return false;
        if (!down)
        {
            bool mine = held;
            held = false;
            return mine;
        }
        // A held key repeats.
        if (held) return true;
        if (combined) return false;
        held = true;
        pressed();
        return true;
    }
}
