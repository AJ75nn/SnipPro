using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace SnipPro;

/// <summary>Records a screen area to MP4 or the lossless project stream. The sound is recorded beside it, see <see cref="SoundCapture"/>.</summary>
/// <param name="time">Runs and stands still for picture, sound and clicks alike.</param>
sealed class Recorder(Int32Rect area, string path, RecordClock? time = null, TimeSpan? limit = null, RecordingProfile? profile = null)
{
    internal RecordingPlan Plan { get; private set; } = (profile ?? RecordingProfile.Current).For(area.Width, area.Height);
    int Fps => Plan.Fps;
    /// <summary>The Windows encoder refuses pictures smaller than this.</summary>
    public const int MinSide = 64;

    // Keep odd edges in RGB projects. MP4 4:2:0 needs even sizes.
    int width => Plan.Codec == VideoCodec.Rgb ? area.Width : area.Width & ~1;
    int height => Plan.Codec == VideoCodec.Rgb ? area.Height : area.Height & ~1;
    readonly RecordClock clock = time ?? new();
    /// <summary>Frame buffers the encoder is done with. A new one per frame would pile up hundreds of megabytes.</summary>
    readonly ConcurrentBag<byte[]> spare = [];
    volatile bool stopping;
    int frame;

    internal Webcam? Camera { get; set; }
    internal Func<Task>? BeforeStart { get; set; }
    internal bool Stopping => stopping;
    /// <inheritdoc cref="ScreenCopy.Pictures"/>
    internal (int New, int Missed)? Pictures { get; private set; }
    public TimeSpan Elapsed => TimeSpan.FromSeconds(clock.Now);

    /// <summary>Where a point of the screen is in the video, or null when it is beside it.</summary>
    public Point? ToVideo(int x, int y) => x >= area.X && y >= area.Y && x < area.X + width && y < area.Y + height ? new Point((x - area.X) * (double)Plan.Width / width, (y - area.Y) * (double)Plan.Height / height) : null;

    /// <summary>Why it stopped by itself, for the user. What was recorded until then is kept.</summary>
    internal string? Notice { get; private set; }

    public void Stop() => Stop(null);

    internal void Stop(string? why)
    {
        if (!stopping) Notice = why;
        stopping = true;
        clock.Pause();
    }

    /// <summary>What an encoder of Windows can do on this computer: nothing, only encode, or also with the settings of <see cref="Mf.Tuning"/>.</summary>
    internal enum Support { None, Plain, Tuned }

    /// <summary>Encoders that were seen to work, so that only the first recording of a kind waits for the test.</summary>
    static readonly ConcurrentDictionary<(VideoCodec, int, int, int, bool), Support> works = [];

    /// <summary>
    /// Writes a few blank frames and reads them back, without a look at the screen. A graphics card can offer an encoder that then fails or writes files nobody can read.
    /// </summary>
    internal async Task<Support> Check()
    {
        var kind = (Plan.Codec, width, height, Plan.Fps, Plan.Cpu);
        if (works.TryGetValue(kind, out var known)) return known;
        foreach (var way in new[] { Support.Tuned, Support.Plain })
        {
            string sample = Path.Combine(Path.GetTempPath(), $"SnipPro-{Guid.NewGuid():N}.mp4");
            try
            {
                await Encode(sample, probe: true, way);
                if (stopping) return Support.None;
                using var reader = new VideoReader(sample);
                reader.FrameAt(0);
                if (reader.Width == Plan.Width && reader.Height == Plan.Height) return works[kind] = way;
            }
            catch (Exception e) when (e is COMException or InvalidDataException or NotSupportedException or ArgumentException) { }
            finally { File.Delete(sample); }
        }
        return Support.None;
    }

    /// <summary>Whether an encoder of Windows works here at all.</summary>
    internal static async Task<bool> Works(VideoCodec codec) =>
        await new Recorder(new Int32Rect(0, 0, 640, 360), "", profile: new RecordingProfile(0, 30, 1000, codec)).Check() != Support.None;

    internal void UseH264() => Plan = Plan with { Codec = VideoCodec.H264 };

    /// <summary>Records until <see cref="Stop"/> is called and the file is complete.</summary>
    public async Task Run()
    {
        // Otherwise Windows rounds every wait up to 16 milliseconds, and every few pictures one is missing.
        ScreenCopy.FineTimer(true);
        try { await Record(); }
        finally { ScreenCopy.FineTimer(false); }
    }

    async Task Record()
    {
        if (Plan.Codec == VideoCodec.X264) { await RecordX264(); return; }
        if (Plan.Codec == VideoCodec.Rgb) { await RecordLossless(); return; }
        // Before the countdown, so that nothing is lost when it does not work.
        var support = await Check();
        if (stopping) return;
        // H.264 is there on every Windows. Should it fail, the user gets to read why.
        if (support == Support.None && Plan.Codec != VideoCodec.H264) throw new NotSupportedException(T("{0} is unavailable. Choose H.264.", Plan.CodecName));
        await Encode(path, probe: false, support);
    }

    async Task RecordX264()
    {
        using var writer = X264.Video(path, Plan);
        using var screen = new ScreenCopy(area.X, area.Y, width, height);
        using var scaled = width == Plan.Width && height == Plan.Height ? null :
            new Gdi.Bitmap(Plan.Width, Plan.Height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        if (BeforeStart != null) await BeforeStart();
        if (stopping) return;
        clock.Run();
        byte[]? last = null;
        long sent = 0;
        // Raw video has no timestamps. Fill missed slots from the previous picture, excluding pauses.
        while (!stopping)
        {
            if (!clock.Running) { Thread.Sleep(15); continue; }
            double now = clock.Now;
            if (limit is TimeSpan end && now >= end.TotalSeconds) { Stop(); break; }
            long due = (long)(now * Fps);
            if (sent > due) { Thread.Sleep(Math.Clamp((int)((sent / (double)Fps - now) * 1000), 1, 12)); continue; }
            // Also after the computer slept. What was recorded so far is worth more than an error.
            if (due - sent > Fps * 3) { Stop(T("The recording was stopped because encoding is too slow. Lower the resolution or frame rate.")); break; }
            while (last != null && sent < due) { writer.Write(last); sent++; }
            if (last != null) spare.Add(last);
            last = Grab(screen, scaled);
            writer.Write(last);
            sent++;
        }
        if (last == null) return;
        long total = (long)Math.Round(clock.Now * Fps);
        while (sent++ < total) writer.Write(last);
        writer.Finish();
    }

    async Task RecordLossless()
    {
        using var writer = new LosslessWriter(path, width, height);
        using var screen = new ScreenCopy(area.X, area.Y, width, height);
        if (BeforeStart != null) await BeforeStart();
        if (stopping) return;
        clock.Run();
        double next = 0;
        while (!stopping)
        {
            while (!clock.Running && !stopping) Thread.Sleep(15);
            if (stopping) break;
            double now = clock.Now;
            if (limit is TimeSpan end && now >= end.TotalSeconds) { Stop(); break; }
            if (next > now) { Thread.Sleep(Math.Clamp((int)((next - now) * 1000), 1, 15)); continue; }
            var bytes = Grab(screen);
            writer.Add(bytes, next == 0 ? 0 : now);
            spare.Add(bytes);
            next = Math.Max(next + 1d / Fps, now);
        }
        writer.Finish(clock.Now);
    }

    async Task Encode(string destination, bool probe, Support support)
    {
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        input.FrameRate.Numerator = (uint)Fps;
        input.FrameRate.Denominator = 1;
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero };
        // MediaTranscoder expects the bottom row first.
        using var screen = probe ? null : new ScreenCopy(area.X, area.Y, width, height, upsideDown: true);
        int sampleFrame = 0;
        byte[]? blank = probe ? new byte[checked(width * height * 4)] : null;
        source.Starting += (_, e) => { e.Request.SetActualStartPosition(TimeSpan.Zero); if (!probe && !stopping) clock.Run(); };
        source.SampleRequested += (_, e) =>
        {
            if (blank != null)
            {
                if (stopping || sampleFrame == 8) return;
                var picture = MediaStreamSample.CreateFromBuffer(blank.AsBuffer(), TimeSpan.FromSeconds(sampleFrame++ / (double)Fps));
                picture.Duration = TimeSpan.FromSeconds(1.0 / Fps);
                e.Request.Sample = picture;
                return;
            }
            var wait = TimeSpan.FromSeconds((double)frame++ / Fps) - Elapsed;
            if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            while (!clock.Running && !stopping) Thread.Sleep(20);
            if (stopping) return; // No sample means the end of the video.
            // A slow grab drops frames instead of slowing the video down, because the time stamp is the real time.
            frame = Math.Max(frame, (int)(clock.Now * Fps));
            var at = Elapsed;
            if (limit is TimeSpan end && at >= end)
            {
                Stop();
                return;
            }
            var bytes = Grab(screen!);
            var sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), at);
            sample.Processed += (_, _) => spare.Add(bytes);
            sample.Duration = TimeSpan.FromSeconds(1.0 / Fps);
            e.Request.Sample = sample;
        };

        var profile = Plan.Codec == VideoCodec.Hevc ? MediaEncodingProfile.CreateHevc(VideoEncodingQuality.HD1080p)
            : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        if (Plan.Codec == VideoCodec.Av1) profile.Video.Subtype = "AV1";
        profile.Audio = null;
        profile.Video.Width = (uint)Plan.Width;
        profile.Video.Height = (uint)Plan.Height;
        profile.Video.FrameRate.Numerator = (uint)Fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.Bitrate = (uint)Plan.Kbps * 1000;
        if (support == Support.Tuned)
        {
            int? quality = VideoAcceleration.KeepsBitrate(Plan) ? null : Mf.QualityFor(Plan.Kbps * 1000, Plan.Width, Plan.Height, Fps);
            foreach (var (key, value) in Mf.Tuning(Fps, quality)) profile.Video.Properties[key] = (uint)value;
        }

        using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = !Plan.Cpu };
        var job = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile);
        if (!job.CanTranscode) throw new NotSupportedException(T("Windows can't encode this video ({0}).", job.FailureReason));
        if (!probe && BeforeStart != null) await BeforeStart();
        if (!stopping) await job.TranscodeAsync();
    }

    byte[] Grab(ScreenCopy screen, Gdi.Bitmap? scaled = null)
    {
        screen.Take();
        Pictures = screen.Pictures;
        Native.DrawPointer(screen.Canvas, area.X, area.Y);
        Camera?.Draw(screen.Canvas, width, height);
        screen.Canvas.Flush(Gdi.Drawing2D.FlushIntention.Sync);
        ScreenCopy.GdiFlush();
        if (scaled == null)
        {
            var whole = spare.TryTake(out var old) ? old : new byte[screen.Length];
            Marshal.Copy(screen.Pixels, whole, 0, whole.Length);
            Hurry();
            return whole;
        }
        using (var graphics = Gdi.Graphics.FromImage(scaled))
        {
            graphics.CompositingMode = Gdi.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = Gdi.Drawing2D.InterpolationMode.Bilinear;
            graphics.PixelOffsetMode = Gdi.Drawing2D.PixelOffsetMode.Half;
            using var picture = new Gdi.Bitmap(width, height, width * 4, Gdi.Imaging.PixelFormat.Format32bppRgb, screen.Pixels);
            graphics.DrawImage(picture, 0, 0, scaled.Width, scaled.Height);
        }
        Hurry();
        var data = scaled.LockBits(new Gdi.Rectangle(0, 0, scaled.Width, scaled.Height), Gdi.Imaging.ImageLockMode.ReadOnly, scaled.PixelFormat);
        try
        {
            var bytes = spare.TryTake(out var used) ? used : new byte[data.Stride * scaled.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { scaled.UnlockBits(data); }

        // With fewer pictures there is time enough to copy each one at its moment.
        void Hurry() { if (Fps >= 25) screen.TakeAhead(); }
    }
}

/// <summary>
/// Copies an area of the screen into the same memory again and again, from the graphics cards when they can (<see cref="ScreenDuplication"/>), and through GDI otherwise.
/// A copy through GDI lasts until the monitor shows its next picture, or the one after that.
/// So with many pictures per second the next one begins as soon as the one before was read, and not only when it is time for it.
/// </summary>
sealed class ScreenCopy : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, Length, X, Y, Used, Important, Colors; }

    [DllImport("user32.dll")] static extern nint GetDC(nint window);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", SetLastError = true)] static extern nint CreateDIBSection(nint dc, in Header header, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] internal static extern bool GdiFlush();
    [DllImport("winmm.dll")] static extern int timeBeginPeriod(int milliseconds);
    [DllImport("winmm.dll")] static extern int timeEndPeriod(int milliseconds);
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(nint process, int kind, int[] state, int size);

    /// <summary>Lets waits end within a millisecond, or leaves them to Windows again.</summary>
    internal static void FineTimer(bool on)
    {
        const int thisProcess = -1, powerThrottling = 4, ignoreTimer = 4;
        // Windows 11 would not keep to it while all windows of SnipPro are covered. Windows 10 does not know this switch and always keeps to it.
        if (on) SetProcessInformation(thisProcess, powerThrottling, [1, ignoreTimer, 0], 12);
        _ = on ? timeBeginPeriod(1) : timeEndPeriod(1);
    }

    /// <summary>A copy that was made longer ago than this shows what was there before a pause.</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(60);
    /// <summary>How long to wait before asking the graphics cards again, and how often. They need a moment after the resolution changed.</summary>
    static readonly TimeSpan Again = TimeSpan.FromSeconds(0.5);
    const int Tries = 10;

    readonly int x, y, width, height;
    readonly bool upsideDown;
    readonly nint memory, section, before;
    readonly Thread copier;
    readonly SemaphoreSlim wanted = new(0), ready = new(0);
    volatile bool ended;
    bool copied, ahead;
    long when, lost;
    int tries;
    ScreenDuplication? cards;

    /// <summary>For drawing on top of the copy.</summary>
    public Gdi.Graphics Canvas { get; }
    /// <summary>The copy as rows of BGRA pixels, and how many bytes that are.</summary>
    public nint Pixels { get; }
    public int Length => width * height * 4;
    /// <summary>How many new pictures came from the graphics cards, and how many were missed. Null when the last copy came through GDI.</summary>
    internal (int New, int Missed)? Pictures { get; private set; }

    /// <param name="upsideDown">The bottom row comes first in <see cref="Pixels"/>.</param>
    public ScreenCopy(int x, int y, int width, int height, bool upsideDown = false)
    {
        (this.x, this.y, this.width, this.height, this.upsideDown) = (x, y, width, height, upsideDown);
        nint screen = GetDC(0);
        memory = CreateCompatibleDC(screen);
        section = CreateDIBSection(screen, new Header { Size = 40, Width = width, Height = upsideDown ? height : -height, Planes = 1, Bits = 32 }, 0, out nint pixels, 0, 0);
        var why = new System.ComponentModel.Win32Exception();
        ReleaseDC(0, screen);
        if (section == 0)
        {
            DeleteDC(memory);
            throw new IOException(why.Message, why);
        }
        Pixels = pixels;
        before = SelectObject(memory, section);
        Canvas = Gdi.Graphics.FromHdc(memory);
        copier = new Thread(Copy) { IsBackground = true, Name = "Screen" };
        copier.Start();
    }

    /// <summary>Gets what the screen shows. It can't be read while Windows asks for a password or is locked. The picture from before stays then, and the result is false.</summary>
    public bool Take()
    {
        if (ahead) ready.Wait();
        if (!ahead || Stopwatch.GetElapsedTime(when) > Fresh)
        {
            wanted.Release();
            ready.Wait();
        }
        ahead = false;
        return copied;
    }

    /// <summary>Begins with the next copy while the recording waits for its time. <see cref="Pixels"/> must be left alone from then on until <see cref="Take"/>.</summary>
    public void TakeAhead()
    {
        // Those of the graphics cards are quick enough to be made at their moment.
        if (Pictures != null) return;
        ahead = true;
        wanted.Release();
    }

    /// <summary>
    /// What Windows gives for reading the screen is gone when the thread that asked for it ends, and a recording moves from thread to thread. So one thread does it all.
    /// </summary>
    void Copy()
    {
        nint screen = GetDC(0);
        cards = ScreenDuplication.Open(new(x, y, width, height));
        // Cards that can't do it now won't be able to later either, and asking them takes long enough to lose pictures.
        tries = cards == null ? 0 : Tries;
        for (wanted.Wait(); !ended; wanted.Wait())
        {
            bool quick = CopyFromCards();
            Pictures = quick ? cards!.Pictures : null;
            copied = quick || BitBlt(memory, 0, 0, width, height, screen, x, y, 0x00CC0020);
            GdiFlush();
            when = Stopwatch.GetTimestamp();
            if (!copied)
            {
                ReleaseDC(0, screen);
                screen = GetDC(0);
            }
            ready.Release();
        }
        cards?.Dispose();
        ReleaseDC(0, screen);
    }

    unsafe bool CopyFromCards()
    {
        // While Windows asks for a password GDI can't read the screen either. Only after that it is worth another try.
        if (cards == null && copied && tries > 0 && Stopwatch.GetElapsedTime(lost) > Again)
        {
            tries--;
            lost = Stopwatch.GetTimestamp();
            cards = ScreenDuplication.Open(new(x, y, width, height));
        }
        try { return cards != null && cards.Read((byte*)Pixels, upsideDown); }
        catch (COMException)
        {
            cards!.Dispose();
            cards = null;
            lost = Stopwatch.GetTimestamp();
            if (Pictures != null) tries = Tries;
            return false;
        }
    }

    public void Dispose()
    {
        ended = true;
        wanted.Release();
        copier.Join();
        wanted.Dispose();
        ready.Dispose();
        Canvas.Dispose();
        SelectObject(memory, before);
        DeleteObject(section);
        DeleteDC(memory);
    }
}

/// <summary>What is recorded besides the picture. The choices are kept for the next start.</summary>
static class RecordChoice
{
    static bool Get(string name, bool usual) => Registry.GetValue(Lang.SettingsKey, name, null) is int on ? on != 0 : usual;
    static void Set(string name, bool on) => Registry.SetValue(Lang.SettingsKey, name, on ? 1 : 0);

    public static bool Hardware { get => Get("Hardware", true); set => Set("Hardware", value); }
    // Camera consent lasts for this session only.
    public static bool Camera { get; set; }
    public static bool Sound { get => Get("RecordSound", true); set => Set("RecordSound", value); }
    /// <summary>Off until the user wants it, because it can record more than they think of.</summary>
    public static bool Microphone { get => Get("RecordMicrophone", false); set => Set("RecordMicrophone", value); }
    public static bool Clicks { get => Get("RecordClicks", false); set => Set("RecordClicks", value); }
    public static bool Keys { get => Get("RecordKeys", false); set => Set("RecordKeys", value); }
}

/// <summary>Notes the clicks and shortcuts during a recording. It only looks at them, all go on to the program they are meant for.</summary>
sealed class InputLog : IDisposable
{
    readonly RecordClock clock;
    readonly Func<int, int, Point?> place;
    readonly bool keys;
    readonly List<Click> clicks = [];
    readonly List<KeyPress> presses = [];
    // Windows only holds pointers to them, so they must not be collected.
    readonly Native.KeyProc mouseHook, keyHook;
    readonly Dispatcher loop;
    uint held;

    public Click[] Clicks { get { lock (clicks) return [.. clicks]; } }
    public KeyPress[] Presses { get { lock (clicks) return [.. presses]; } }

    /// <param name="place">Where a point of the screen is in the video, or null when it is beside it.</param>
    public InputLog(RecordClock clock, Func<int, int, Point?> place, bool keys)
    {
        (this.clock, this.place, this.keys) = (clock, place, keys);
        (mouseHook, keyHook) = (OnMouse, OnKey);
        // A thread of its own, because every click on the computer waits for the answer.
        using var ready = new ManualResetEventSlim();
        Dispatcher? own = null;
        new Thread(() =>
        {
            own = Dispatcher.CurrentDispatcher;
            nint module = Native.GetModuleHandle(null), first = Native.SetWindowsHookEx(Native.WhMouseLowLevel, mouseHook, module, 0), second = keys ? Native.SetWindowsHookEx(Native.WhKeyboardLowLevel, keyHook, module, 0) : 0;
            ready.Set();
            Dispatcher.Run();
            Native.UnhookWindowsHookEx(first);
            if (second != 0) Native.UnhookWindowsHookEx(second);
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Clicks" }.Start();
        ready.Wait();
        loop = own!;
    }

    public void Dispose() => loop.BeginInvokeShutdown(DispatcherPriority.Send);

    nint OnMouse(int code, nint message, nint data)
    {
        const int left = 0x201, right = 0x204;
        if (code >= 0 && message is left or right && clock.Running && place(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4)) is { } at)
            lock (clicks) clicks.Add(new Click(clock.Now, at));
        return Native.CallNextHookEx(0, code, message, data);
    }

    nint OnKey(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var e = Marshal.PtrToStructure<Native.KeyEvent>(data);
            if ((e.Flags & Native.KeyUp) != 0) { if (e.Key == held) held = 0; }
            // A key that is held down repeats.
            else if (e.Key != held && clock.Running)
            {
                held = e.Key;
                if (Native.HeldKeys is var down && NameOf(e.Key, down, () => Native.Types(e.Key, e.Scan)) is { } name) lock (clicks) presses.Add(new KeyPress(clock.Now, name));
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    /// <summary>
    /// The name of a shortcut, or null for everything else. Only what can't be a letter of a text is ever noted, so that no password gets into a video.
    /// </summary>
    /// <param name="types">Whether the keys that are down type a letter together, as Ctrl+Alt does on some keyboards.</param>
    internal static string? NameOf(uint key, (bool Ctrl, bool Alt, bool Shift, bool Win, bool AltGr) down, Func<bool> types)
    {
        var known = KeyInterop.KeyFromVirtualKey((int)key);
        string? name = Shortcut.NameOf(known) ?? known switch
        {
            Key.Enter => "Enter", Key.Tab => "Tab", Key.Escape => "Esc", Key.Delete => "Del", Key.Space => "Space", Key.Back => "Backspace", Key.Home => "Home", Key.End => "End",
            Key.PageUp => "PgUp", Key.PageDown => "PgDn", Key.Insert => "Ins", Key.Left => "\u2190", Key.Up => "\u2191", Key.Right => "\u2192", Key.Down => "\u2193",
            Key.OemPlus or Key.Add => "+", Key.OemMinus or Key.Subtract => "-", Key.OemComma => ",", Key.OemPeriod => ".", _ => null,
        };
        if (name == null) return null;
        bool function = known is >= Key.F1 and <= Key.F24;
        if (!function)
        {
            // The right Alt key types the third sign of a key on many keyboards.
            if (down.AltGr || !(down.Ctrl || down.Alt || down.Win)) return null;
            // Alt with digits types any sign by its number.
            if (down.Alt && !down.Ctrl && !down.Win && known is (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9)) return null;
            if (down.Ctrl && down.Alt && types()) return null;
        }
        return string.Concat(down.Win ? "Win+" : "", down.Ctrl ? "Ctrl+" : "", down.Alt ? "Alt+" : "", down.Shift ? "Shift+" : "") + name;
    }
}

/// <summary>Small bar with the running time, Pause and Stop, plus a red frame around the recorded area.</summary>
sealed class RecordingWindow : Window
{
    /// <summary>All files of the recording. SnipPro looks after it at the next start, should it not get to the end.</summary>
    readonly string folder = Path.Combine(ImageActions.TempFolder, Guid.NewGuid().ToString("N"));
    readonly RecordClock clock = new();
    readonly Recorder recorder;
    readonly Window frame;
    readonly TextBlock time = new() { Foreground = Brushes.White, FontSize = 14, Width = 72, VerticalAlignment = VerticalAlignment.Center, Text = "00:00:00" };
    readonly System.Windows.Shapes.Ellipse light = new() { Width = 10, Height = 10, Fill = Brushes.Red, Margin = new Thickness(0, 0, 10, 0) };
    readonly Button pause = new() { MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
    readonly TextBlock space = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Width = 170 };
    readonly Button snapshot = new() { Content = "\uE722", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), ToolTip = T("Copy snapshot"), Margin = new Thickness(8, 0, 0, 0) };
    readonly Button stop = new() { Content = T("Cancel"), MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
    internal TimeSpan Elapsed => recorder.Elapsed;
    internal string StorageText => space.Text;
    readonly Int32Rect target;
    bool done, polling, started;

    /// <summary>The video is complete. Whoever takes it also looks after its files.</summary>
    public event Action<Reel>? Finished;

    readonly TimeSpan? limit;

    public RecordingWindow(Int32Rect area, TimeSpan? limit = null)
    {
        this.limit = limit;
        target = area;

        var profile = RecordingProfile.Current;
        var file = profile.Codec == VideoCodec.Rgb ? Reel.VideoStem + LosslessWriter.Extension : Reel.VideoName;
        recorder = new Recorder(area, Path.Combine(folder, file), clock, limit, profile);
        Title = "SnipPro";
        ThemeMode = ThemeMode.Dark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x26));
        pause.IsEnabled = snapshot.IsEnabled = false;
        recorder.BeforeStart = () => Dispatcher.InvokeAsync(Countdown).Task.Unwrap();
        snapshot.Click += (_, _) =>
        {
            try
            {
                if (ImageActions.Copy(Native.GrabScreen(target))) Motion.Run(snapshot, OpacityProperty, 1, 500, from: 0.25);
            }
            catch (System.ComponentModel.Win32Exception ex) { Message.Show(ex.Message, MessageBoxImage.Warning, this); }
        };
        stop.SetResourceReference(StyleProperty, "AccentButtonStyle");
        stop.Click += (_, _) => Stop();
        pause.Click += (_, _) => Hold(clock.Running);
        ShowState(running: true);
        var grip = new Border { Width = 34, Height = 34, Background = Brushes.Transparent, Child = light, ToolTip = T("Collapse") };
        light.Margin = new Thickness(0);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0), FlowDirection = Lang.Current.Flow, Language = Lang.Current.Script,
            Children = { time, space, pause, snapshot, stop },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { grip, controls } };
        AllowsTransparency = true;
        Content = new Border { CornerRadius = new CornerRadius(24), Background = Background, Padding = new Thickness(6), Child = row };
        Background = Brushes.Transparent;
        FloatingTools.Track(this, grip, () => controls.Visibility = controls.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        MouseEnter += (_, _) => controls.Visibility = Visibility.Visible;
        KeyDown += (_, e) => { if (!started && e.Key == Key.Escape) Stop(); };
        // The clock goes on while the computer sleeps, but there is nothing to record then.
        PowerModeChangedEventHandler sleep = (_, e) => { if (e.Mode == PowerModes.Suspend) Dispatcher.Invoke(() => { if (clock.Running) Hold(true); }); };
        SystemEvents.PowerModeChanged += sleep;
        Closed += (_, _) => SystemEvents.PowerModeChanged -= sleep;
        space.ToolTip = folder;

        // The frame lies just outside the area, so it never shows up in the video.
        frame = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = null, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Title = "SnipPro", Content = new Border { BorderBrush = Brushes.Red, BorderThickness = new Thickness(2) },
        };
        frame.SourceInitialized += (_, _) =>
        {
            Native.MakeClickThrough(frame);
            int edge = (int)Math.Ceiling(2 * Native.ScaleAt(area.X, area.Y));
            Native.Place(frame, new Int32Rect(area.X - edge, area.Y - edge, area.Width + 2 * edge, area.Height + 2 * edge));
        };

        // The bar itself may cover the area; Windows leaves it out of the recording.
        // FloatingTools.Track sets the display affinity on source initialization.
        Loaded += async (_, _) =>
        {
            PlaceUnder(this, area);
            frame.Show();
            await Record();
            if (recorder.Notice is { } why) Message.Show(why, MessageBoxImage.Warning);
        };
    }

    /// <summary>Puts a small window below an area, but always on its monitor.</summary>
    public static void PlaceUnder(Window window, Int32Rect area)
    {
        var screen = Forms.Screen.FromRectangle(new Gdi.Rectangle(area.X, area.Y, area.Width, area.Height)).WorkingArea;
        double dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
        int w = (int)(window.ActualWidth * dpi), h = (int)(window.ActualHeight * dpi);
        Native.Place(window, new Int32Rect(
            Math.Clamp(area.X + (area.Width - w) / 2, screen.Left, Math.Max(screen.Left, screen.Right - w)),
            Math.Clamp(area.Y + area.Height + 12, screen.Top, Math.Max(screen.Top, screen.Bottom - h)), w, h));
    }

    /// <summary>Pauses the recording or goes on. Picture, sound and clicks all stand still meanwhile.</summary>
    void Hold(bool on)
    {
        if (on) clock.Pause(); else clock.Run();
        ShowState(!on);
    }

    void ShowState(bool running)
    {
        pause.Content = T(running ? "Pause" : "Go on");
        light.Opacity = running ? 1 : 0.3;
    }

    public void Stop()
    {
        recorder.Stop();
        IsEnabled = false;
    }

    /// <summary>Starts to listen, or gives null when there is nothing to listen with.</summary>
    (SoundTrack Track, SoundCapture Capture)? Listen(bool microphone)
    {
        var track = SoundTrack.Create(Path.Combine(folder, microphone ? Reel.VoiceName : Reel.SoundName));
        try { return (track, new SoundCapture(microphone, track, clock)); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            track.Dispose();
            File.Delete(track.Path);
            return null;
        }
    }

    async Task Countdown()
    {
        if (recorder.Stopping) return;
        var label = new TextBlock { Foreground = Brushes.White, FontSize = 56, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var counter = new Window
        {
            Title = "SnipPro", Width = 116, Height = 116, WindowStyle = WindowStyle.None, AllowsTransparency = true,
            ResizeMode = ResizeMode.NoResize, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
            Content = new Border { Background = new SolidColorBrush(Color.FromRgb(36, 39, 64)), CornerRadius = new CornerRadius(58), Child = label }
        };
        counter.SourceInitialized += (_, _) =>
        {
            int side = (int)(116 * Native.ScaleAt(target.X, target.Y));
            Native.SetWindowDisplayAffinity(new WindowInteropHelper(counter).Handle, Native.ExcludeFromCapture);
            Native.Place(counter, new Int32Rect(target.X + (target.Width - side) / 2, target.Y + (target.Height - side) / 2, side, side));
        };
        counter.KeyDown += (_, e) => { if (e.Key == Key.Escape) Stop(); };
        bool finished = false;
        counter.Closed += (_, _) => { if (!finished) Stop(); };
        counter.Show();
        try
        {
            for (int left = 3; left > 0 && !recorder.Stopping; left--)
            {
                label.Text = left.ToString();
                Motion.Run(label, OpacityProperty, 1, 260, Motion.Quick, 0.2);
                await Task.Delay(1000);
            }
        }
        finally { finished = true; if (counter.IsVisible) counter.Close(); }
    }

    async void PollStorage()
    {
        if (polling || done) return;
        polling = true;
        var (written, free) = await Task.Run(() => RecordingStorage.Read(folder));
        polling = false;
        if (done) return;
        string size = written switch
        {
            null => "—",
            0 => "0 B …",
            < 100000 => $"{written / 1000.0:N1} kB",
            _ => $"{written / 1e6:N2} MB"
        };
        string available = free is ulong room ? $"{room / 1e9:N2} GB" : "—";
        space.Text = T("Staged: {0}", size) + "\n" + T("Free: {0}", available);
        if (recorder.Camera?.Unavailable == true) space.Text += "\n" + T("Webcam unavailable");
        space.Foreground = free < RecordingStorage.Low ? Brushes.Orange : Brushes.White;
        // A full disk would cost the whole recording, because its end could not be written.
        if (free < RecordingStorage.Least) recorder.Stop(T("The disk is almost full, so the recording was stopped."));
    }

    async Task Record()
    {
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) =>
        {
            if (!started && clock.Running)
            {
                started = pause.IsEnabled = snapshot.IsEnabled = true;
                stop.Content = T("Stop");
            }
            var elapsed = recorder.Elapsed;
            var display = limit is TimeSpan end ? end - elapsed : elapsed;
            time.Text = (display < TimeSpan.Zero ? TimeSpan.Zero : display).ToString(@"hh\:mm\:ss");
        }, Dispatcher);
        var storage = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => PollStorage(), Dispatcher);
        var sounds = new List<(SoundTrack Track, SoundCapture Capture)>();
        InputLog? log = null;
        Reel? reel = null;
        try
        {
            Directory.CreateDirectory(folder);
            PollStorage();
            if (recorder.Plan.Codec is VideoCodec.Hevc or VideoCodec.Av1 && await Task.Run(recorder.Check) == Recorder.Support.None)
            {
                if (recorder.Stopping || Message.Ask(this, T("{0} is unavailable. Choose H.264.", recorder.Plan.CodecName), MessageBoxImage.Warning, T("Record with H.264"), T("Cancel")) != 0) return;
                recorder.UseH264();
                RecordingProfile.Current = RecordingProfile.Current with { Codec = VideoCodec.H264 };
            }
            if (RecordChoice.Camera)
            {
                try
                {
                    recorder.Camera = new Webcam();
                    await recorder.Camera.Start();
                }
                catch (Exception e) when (e is COMException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or ArgumentException or IOException)
                {
                    if (recorder.Camera != null) await recorder.Camera.DisposeAsync();
                    recorder.Camera = null;
                    RecordChoice.Camera = false;
                    if (recorder.Stopping || Message.Ask(this, T("Webcam unavailable"), MessageBoxImage.Warning, T("Record without it"), T("Cancel")) != 0) return;
                }
            }
            if (recorder.Stopping) return;
            if (RecordChoice.Sound)
            {
                if (Listen(microphone: false) is { } sound) sounds.Add(sound);
                else if (Message.Ask(this, T("System sound unavailable"), MessageBoxImage.Warning, T("Record without it"), T("Cancel")) != 0) return;
            }
            if (RecordChoice.Microphone)
            {
                if (Listen(microphone: true) is { } voice) sounds.Add(voice);
                else if (Message.Ask(this, T("The microphone can't be used. Check that it is connected, and that desktop apps may use it: Windows Settings, Privacy & security, Microphone."), MessageBoxImage.Warning, T("Record without it"), T("Cancel")) != 0) return;
            }
            log = new InputLog(clock, recorder.ToVideo, RecordChoice.Keys);
            await Task.Run(recorder.Run);
            if (clock.Now <= 0) return;
            timer.Stop();
            Hide();
            frame.Hide();
            double length = clock.Now;
            foreach (var (track, capture) in sounds)
            {
                capture.Dispose();
                track.FillTo(length);
                track.Finish();
                track.Dispose();
            }
            sounds.Clear();
            log.Dispose();
            var (clicks, keys) = (log.Clicks, log.Presses);
            log = null;
            reel = await Task.Run(() => Reel.Recorded(folder, clicks, keys, recorder.Plan));
        }
        catch (Exception e) when (e is COMException or NotSupportedException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Hide();
            frame.Hide();
            Message.Show($"{T("The recording failed.")}\n\n{e.Message}", MessageBoxImage.Error);
        }
        finally
        {
            timer.Stop();
            storage.Stop();
            if (recorder.Camera != null) await recorder.Camera.DisposeAsync();
            log?.Dispose();
            foreach (var (track, capture) in sounds)
            {
                capture.Dispose();
                track.Dispose();
            }
            done = true;
            if (reel == null) ImageActions.DeleteTemp(folder);
            Close();
        }
        if (reel != null) Finished?.Invoke(reel);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        // Closing the bar any other way, such as Alt+F4, still saves what was recorded.
        if (!done) { e.Cancel = true; Stop(); }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        frame.Close();
    }
}
