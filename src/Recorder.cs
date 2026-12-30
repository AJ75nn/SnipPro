using System.Collections.Concurrent;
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

/// <summary>Records a screen area to an H.264 .mp4 with the encoder built into Windows. The sound is recorded beside it, see <see cref="SoundCapture"/>.</summary>
/// <param name="time">Runs and stands still for picture, sound and clicks alike.</param>
sealed class Recorder(Int32Rect area, string path, RecordClock? time = null, TimeSpan? limit = null)
{
    const int Fps = 30;
    /// <summary>The Windows encoder refuses pictures smaller than this.</summary>
    public const int MinSide = 64;
    // shortcut: areas over 4096 x 2304 are scaled down because that is the encoder's limit; use HEVC if full size is ever needed.
    const int MaxWidth = 4096, MaxHeight = 2304;

    // The encoder needs even sizes.
    readonly int width = area.Width & ~1, height = area.Height & ~1;
    readonly RecordClock clock = time ?? new();
    /// <summary>Frame buffers the encoder is done with. A new one per frame would pile up hundreds of megabytes.</summary>
    readonly ConcurrentBag<byte[]> spare = [];
    volatile bool stopping;
    int frame;

    public TimeSpan Elapsed => TimeSpan.FromSeconds(clock.Now);

    /// <summary>How much smaller the video is than the area.</summary>
    double Scale => Math.Min(1, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));

    /// <summary>Where a point of the screen is in the video, or null when it is beside it.</summary>
    public Point? ToVideo(int x, int y) => x >= area.X && y >= area.Y && x < area.X + width && y < area.Y + height ? new Point((x - area.X) * Scale, (y - area.Y) * Scale) : null;

    public void Stop()
    {
        stopping = true;
        clock.Pause();
    }

    /// <summary>Records until <see cref="Stop"/> is called and the file is complete.</summary>
    public async Task Run()
    {
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        input.FrameRate.Numerator = Fps;
        input.FrameRate.Denominator = 1;
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero };
        using var bitmap = new Gdi.Bitmap(width, height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        source.Starting += (_, e) => { e.Request.SetActualStartPosition(TimeSpan.Zero); clock.Run(); };
        source.SampleRequested += (_, e) =>
        {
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
            var bytes = Grab(bitmap);
            var sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), at);
            sample.Processed += (_, _) => spare.Add(bytes);
            sample.Duration = TimeSpan.FromSeconds(1.0 / Fps);
            e.Request.Sample = sample;
        };

        double scale = Scale;
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Audio = null;
        profile.Video.Width = (uint)(width * scale) & ~1u;
        profile.Video.Height = (uint)(height * scale) & ~1u;
        profile.Video.FrameRate.Numerator = Fps;
        profile.Video.FrameRate.Denominator = 1;
        // Enough for sharp text: about 9 Mbit/s for a 1080p screen.
        profile.Video.Bitrate = (uint)Math.Clamp(width * height * scale * scale * Fps * 0.15, 1_000_000, 40_000_000);

        using var file = File.Create(path);
        var job = await new MediaTranscoder().PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile);
        if (!job.CanTranscode) throw new NotSupportedException(T("Windows can't encode this video ({0}).", job.FailureReason));
        await job.TranscodeAsync();
    }

    byte[] Grab(Gdi.Bitmap bitmap)
    {
        using (var g = Gdi.Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(area.X, area.Y, 0, 0, bitmap.Size);
            Native.DrawPointer(g, area.X, area.Y);
        }
        var data = bitmap.LockBits(new Gdi.Rectangle(0, 0, width, height), Gdi.Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var bytes = spare.TryTake(out var used) ? used : new byte[data.Stride * height];
            // The encoder expects raw RGB frames with the bottom row first.
            for (int y = 0; y < height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, (height - 1 - y) * data.Stride, data.Stride);
            return bytes;
        }
        finally { bitmap.UnlockBits(data); }
    }

}

/// <summary>What is recorded besides the picture. The choices are kept for the next start.</summary>
static class RecordChoice
{
    static bool Get(string name, bool usual) => Registry.GetValue(Lang.SettingsKey, name, null) is int on ? on != 0 : usual;
    static void Set(string name, bool on) => Registry.SetValue(Lang.SettingsKey, name, on ? 1 : 0);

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
    bool done;

    /// <summary>The video is complete. Whoever takes it also looks after its files.</summary>
    public event Action<Reel>? Finished;

    readonly TimeSpan? limit;

    public RecordingWindow(Int32Rect area, TimeSpan? limit = null)
    {
        this.limit = limit;
        recorder = new Recorder(area, Path.Combine(folder, Reel.VideoName), clock, limit);
        Title = "SnipPro";
        ThemeMode = ThemeMode.Dark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x26));
        var stop = new Button { Content = T("Stop"), MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        stop.SetResourceReference(StyleProperty, "AccentButtonStyle");
        stop.Click += (_, _) => Stop();
        pause.Click += (_, _) => Hold(clock.Running);
        ShowState(running: true);
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 10, 10), FlowDirection = Lang.Current.Flow, Language = Lang.Current.Script,
            Children = { light, time, pause, stop },
        };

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
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, Native.ExcludeFromCapture);
        Loaded += async (_, _) =>
        {
            PlaceUnder(this, area);
            frame.Show();
            await Record();
        };
    }

    /// <summary>Puts a small window below an area, but always on its monitor.</summary>
    public static void PlaceUnder(Window window, Int32Rect area)
    {
        var screen = Forms.Screen.FromRectangle(new Gdi.Rectangle(area.X, area.Y, area.Width, area.Height)).WorkingArea;
        double dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
        int w = (int)(window.ActualWidth * dpi), h = (int)(window.ActualHeight * dpi);
        Native.Place(window, new Int32Rect(
            Math.Clamp(area.X + (area.Width - w) / 2, screen.Left, screen.Right - w),
            Math.Clamp(area.Y + area.Height + 12, screen.Top, screen.Bottom - h), w, h));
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

    async Task Record()
    {
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) =>
        {
            var elapsed = recorder.Elapsed;
            var display = limit is TimeSpan end ? end - elapsed : elapsed;
            time.Text = (display < TimeSpan.Zero ? TimeSpan.Zero : display).ToString(@"hh\:mm\:ss");
        }, Dispatcher);
        var sounds = new List<(SoundTrack Track, SoundCapture Capture)>();
        InputLog? log = null;
        Reel? reel = null;
        try
        {
            Directory.CreateDirectory(folder);
            if (RecordChoice.Sound && Listen(microphone: false) is { } sound) sounds.Add(sound);
            if (RecordChoice.Microphone)
            {
                if (Listen(microphone: true) is { } voice) sounds.Add(voice);
                else if (Message.Ask(this, T("The microphone can't be used. Check that it is connected, and that desktop apps may use it: Windows Settings, Privacy & security, Microphone."), MessageBoxImage.Warning, T("Record without it"), T("Cancel")) != 0) return;
            }
            log = new InputLog(clock, recorder.ToVideo, RecordChoice.Keys);
            await Task.Run(recorder.Run);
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
            reel = await Task.Run(() => Reel.Recorded(folder, clicks, keys));
        }
        catch (Exception e) when (e is COMException or NotSupportedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Hide();
            frame.Hide();
            Message.Show($"{T("The recording failed.")}\n\n{e.Message}", MessageBoxImage.Error);
        }
        finally
        {
            timer.Stop();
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
