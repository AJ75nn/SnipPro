using System.Diagnostics;
using System.Runtime.InteropServices;
using Gdi = System.Drawing;

namespace SnipPro;

/// <summary>
/// Reads an area of the screen from the graphics cards (DXGI Desktop Duplication). They hand over each picture once Windows has put it together, within a few milliseconds.
/// Not every screen can be read this way, see <see cref="ScreenCopy"/> for the other one. One thread has to do it all, from <see cref="Open"/> to <see cref="Dispose"/>.
/// </summary>
sealed unsafe class ScreenDuplication : IDisposable
{
    const int Bgra8 = 87, Hdr = 12, NothingNew = unchecked((int)0x887A0027), Unsupported = unchecked((int)0x887A0004);

    /// <summary>What one monitor shows of the area.</summary>
    /// <param name="Source">Where that is in the picture from the card.</param>
    /// <param name="Copy">Holds it for the processor. It stays as it is while nothing moves.</param>
    sealed record Part(IDXGIOutputDuplication Monitor, ID3D11DeviceContext Card, ID3D11Texture2D Copy, Region Source, Gdi.Rectangle Place, int Turns) { public bool Seen, Moves; }

    /// <summary>Tests set it. It is as if Windows had taken the screen away.</summary>
    internal static volatile bool Away;

    readonly List<Part> parts = [];
    /// <summary>All that Windows wants back.</summary>
    readonly Stack<object> held = [];
    readonly Gdi.Rectangle area;
    IDXGIFactory1? cards;

    ScreenDuplication(Gdi.Rectangle area) => this.area = area;

    /// <summary>Gets ready to read an area, or gives null when the cards can't do that now.</summary>
    public static ScreenDuplication? Open(Gdi.Rectangle area)
    {
        var screen = new ScreenDuplication(area);
        try
        {
            screen.Begin();
            return screen;
        }
        catch (COMException)
        {
            screen.Dispose();
            return null;
        }
    }

    void Begin()
    {
        if (Away) Must(Unsupported);
        Must(CreateDXGIFactory1(typeof(IDXGIFactory1).GUID, out cards));
        held.Push(cards);
        for (int i = 0; cards.EnumAdapters1(i, out var adapter) >= 0; i++)
        {
            held.Push(adapter);
            ID3D11Device? device = null;
            ID3D11DeviceContext? card = null;
            for (int k = 0; adapter.EnumOutputs(k, out var found) >= 0; k++)
            {
                held.Push(found!);
                var output = (IDXGIOutput6)found!;
                Must(output.GetDesc1(out var about));
                var monitor = Gdi.Rectangle.FromLTRB(about.Left, about.Top, about.Right, about.Bottom);
                var part = Gdi.Rectangle.Intersect(area, monitor);
                // Monitors that only touch the area share an edge with it, which is not empty for .NET.
                if (about.Attached == 0 || part.Width == 0 || part.Height == 0) continue;
                // A card sends 8 bits per color, which has no room for the bright ones. This stays with GDI, as before.
                if (about.ColorSpace == Hdr) Must(Unsupported);
                if (device == null)
                {
                    Must(D3D11CreateDevice(adapter, 0, 0, 0, 0, 0, 7, out device, out _, out card));
                    held.Push(device);
                    held.Push(card);
                }
                Must(output.DuplicateOutput(device, out var duplication));
                held.Push(duplication);
                duplication.GetDesc(out var mode);
                int turns = Math.Max(0, mode.Rotation - 1);
                var source = Find(new(part.X - monitor.X, part.Y - monitor.Y, part.Width, part.Height), monitor.Size, turns);
                Must(device.CreateTexture2D(new Texture
                {
                    Width = source.Right - source.Left, Height = source.Bottom - source.Top, Levels = 1, Count = 1, Format = Bgra8, Samples = 1, Usage = 3, Access = 0x20000,
                }, 0, out var copy));
                held.Push(copy);
                part.Offset(-area.X, -area.Y);
                parts.Add(new Part(duplication, card!, copy, source, part, turns));
            }
        }
        if (parts.Count == 0) Must(Unsupported);
        // Each sends a first picture within a few milliseconds, even when nothing moves.
        Wait([.. parts], 100);
    }

    /// <summary>
    /// Writes what the screen shows as rows of BGRA pixels. Gives false as long as a monitor has not sent its first picture, and then nothing is written.
    /// It throws when Windows takes the screen away: for a password, a locked computer, another resolution or a card that starts anew.
    /// </summary>
    public bool Read(byte* pixels, bool upsideDown)
    {
        // A monitor came or went, or Windows moved one.
        if (Away || cards!.IsCurrent() == 0) Must(Unsupported);
        // The recording has a beat of its own. Where it falls together with that of the monitor, one picture comes a moment too late and the next has taken its place already:
        // up to half of a movement is lost. So a monitor where something moves is given a moment. The others are not waited for.
        Wait(parts.FindAll(part => part.Moves & !Ask(part, 0)), 5);
        if (parts.Exists(part => !part.Seen)) return false;
        int stride = area.Width * 4;
        // No monitor covers the rest.
        if (parts.Sum(part => (long)part.Place.Width * part.Place.Height) < (long)area.Width * area.Height) NativeMemory.Clear(pixels, (nuint)stride * (nuint)area.Height);
        foreach (var part in parts)
        {
            Must(part.Card.Map(part.Copy, 0, 1, 0, out var data));
            int row = upsideDown ? area.Height - 1 - part.Place.Y : part.Place.Y;
            Write(data.Pixels, data.Pitch, part.Turns, pixels + (long)row * stride + part.Place.X * 4, upsideDown ? -stride : stride, part.Place.Width, part.Place.Height);
            part.Card.Unmap(part.Copy, 0);
        }
        return true;
    }

    /// <summary>Waits for the next picture of some monitors, for all at the same time.</summary>
    void Wait(List<Part> late, int milliseconds)
    {
        for (long begun = Stopwatch.GetTimestamp(); late.Count > 0 && Stopwatch.GetElapsedTime(begun).TotalMilliseconds < milliseconds;) late.RemoveAll(part => Ask(part, 1));
    }

    /// <summary>Takes over what a monitor shows, and tells whether that is new.</summary>
    bool Ask(Part part, int milliseconds)
    {
        int result = part.Monitor.AcquireNextFrame(milliseconds, out var frame, out var picture);
        part.Moves = false;
        if (result == NothingNew) return false;
        Must(result);
        // Otherwise only the mouse pointer moved, which is not in the picture.
        // shortcut: where Windows has to draw the pointer itself, it is in the picture and will be there twice. Look at frame.Visible once somebody sees that.
        part.Moves = frame.Shown != 0;
        int format = Bgra8;
        if (part.Moves)
        {
            var texture = (ID3D11Texture2D)picture!;
            texture.GetDesc(out var about);
            format = about.Format;
            part.Card.CopySubresourceRegion(part.Copy, 0, 0, 0, 0, texture, 0, part.Source);
            part.Seen = true;
            Pictures = (Pictures.New + 1, Pictures.Missed + Math.Max(0, frame.Count - 1));
        }
        Mf.Free(picture);
        // Windows promises this one for every screen. Another could not be copied.
        if (format != Bgra8) Must(Unsupported);
        Must(part.Monitor.ReleaseFrame());
        return part.Moves;
    }

    /// <summary>How many new pictures were read, and how many others the monitors have shown in between.</summary>
    internal (int New, int Missed) Pictures { get; private set; }

    /// <summary>Where a part of a monitor is in its picture. A monitor that is turned sends the picture as if it was not.</summary>
    /// <param name="turns">Quarter turns clockwise that put the picture upright.</param>
    internal static Region Find(Gdi.Rectangle part, Gdi.Size monitor, int turns)
    {
        int right = monitor.Width - part.Right, bottom = monitor.Height - part.Bottom;
        return turns switch
        {
            1 => new Region(part.Y, right, part.Height, part.Width),
            2 => new Region(right, bottom, part.Width, part.Height),
            3 => new Region(bottom, part.X, part.Height, part.Width),
            _ => new Region(part.X, part.Y, part.Width, part.Height),
        };
    }

    /// <summary>Copies a picture and turns it upright.</summary>
    /// <param name="width">Of the upright picture.</param>
    internal static void Write(byte* from, int pitch, int turns, byte* to, int stride, int width, int height)
    {
        // The first pixel, the way from one to the next on its right, and to the one below.
        var (first, across, down) = turns switch
        {
            1 => ((width - 1L) * pitch, -pitch, 4),
            2 => ((height - 1L) * pitch + (width - 1) * 4, -4, -pitch),
            3 => ((height - 1L) * 4, pitch, -4),
            _ => (0L, 4, pitch),
        };
        from += first;
        for (int y = 0; y < height; y++, from += down, to += stride)
        {
            if (turns == 0) Buffer.MemoryCopy(from, to, width * 4L, width * 4L);
            else for (int x = 0; x < width; x++) ((int*)to)[x] = *(int*)(from + (long)x * across);
        }
    }

    public void Dispose()
    {
        // A monitor can be read only once at a time, so none may be left for the garbage collector.
        while (held.TryPop(out var thing)) Mf.Free(thing);
    }

    static void Must(int result) { if (result < 0) throw new COMException(null, result); }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid kind, out IDXGIFactory1 factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IDXGIAdapter adapter, int driver, nint software, int flags, nint levels, int count, int version, out ID3D11Device device, out int level, out ID3D11DeviceContext context);

    /// <summary>A box of pixels in a texture.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Region(int x, int y, int width, int height)
    {
        public readonly int Left = x, Top = y, Front = 0, Right = x + width, Bottom = y + height, Back = 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Texture { public int Width, Height, Levels, Count, Format, Samples, Quality, Usage, Bind, Access, Other; }

    [StructLayout(LayoutKind.Sequential)]
    struct Mapped { public byte* Pixels; public int Pitch, Depth; }

    [StructLayout(LayoutKind.Sequential)]
    struct Output
    {
        public fixed short Name[32];
        public int Left, Top, Right, Bottom, Attached, Rotation;
        public nint Monitor;
        public int Bits, ColorSpace;
        public fixed float Light[11];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Mode { public int Width, Height, Rate, PerSeconds, Format, Order, Scaling, Rotation, InMemory; }

    [StructLayout(LayoutKind.Sequential)]
    struct Frame
    {
        /// <summary>When the picture went to the monitor, or 0 when it is the one from before.</summary>
        public long Shown;
        public long PointerMoved;
        public int Count, Merged, Masked, X, Y, Visible, Moves, Shape;
    }

    // As in MediaFoundation.cs, Skip stands for the methods that are never called.

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11();
        [PreserveSig] int EnumAdapters1(int index, out IDXGIAdapter adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6();
        [PreserveSig] int EnumOutputs(int index, [MarshalAs(UnmanagedType.IUnknown)] out object? output);
    }

    [ComImport, Guid("068346e8-aaec-4b84-add7-137f513f77a1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput6
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12();
        void Skip13(); void Skip14(); void Skip15(); void Skip16(); void Skip17(); void Skip18(); void Skip19(); void Skip20(); void Skip21();
        [PreserveSig] int DuplicateOutput(ID3D11Device device, out IDXGIOutputDuplication duplication);
        void Skip23(); void Skip24(); void Skip25(); void Skip26();
        [PreserveSig] int GetDesc1(out Output about);
    }

    [ComImport, Guid("191cfac3-a341-470d-b26e-a864f428319c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutputDuplication
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6();
        [PreserveSig] void GetDesc(out Mode mode);
        [PreserveSig] int AcquireNextFrame(int milliseconds, out Frame frame, [MarshalAs(UnmanagedType.IUnknown)] out object? picture);
        void Skip9(); void Skip10(); void Skip11(); void Skip12(); void Skip13();
        [PreserveSig] int ReleaseFrame();
    }

    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Device
    {
        void Skip3(); void Skip4();
        [PreserveSig] int CreateTexture2D(in Texture about, nint data, out ID3D11Texture2D texture);
    }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Texture2D
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9();
        [PreserveSig] void GetDesc(out Texture about);
    }

    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11DeviceContext
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12(); void Skip13();
        [PreserveSig] int Map(ID3D11Texture2D thing, int part, int how, int flags, out Mapped data);
        [PreserveSig] void Unmap(ID3D11Texture2D thing, int part);
        void Skip16(); void Skip17(); void Skip18(); void Skip19(); void Skip20(); void Skip21(); void Skip22(); void Skip23(); void Skip24(); void Skip25();
        void Skip26(); void Skip27(); void Skip28(); void Skip29(); void Skip30(); void Skip31(); void Skip32(); void Skip33(); void Skip34(); void Skip35();
        void Skip36(); void Skip37(); void Skip38(); void Skip39(); void Skip40(); void Skip41(); void Skip42(); void Skip43(); void Skip44(); void Skip45();
        [PreserveSig] void CopySubresourceRegion(ID3D11Texture2D to, int part, int x, int y, int z, ID3D11Texture2D from, int fromPart, in Region region);
    }
}
