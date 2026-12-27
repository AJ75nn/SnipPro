using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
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

/// <summary>Records a screen area to an H.264 .mp4 with the encoder built into Windows. No sound.</summary>
sealed class Recorder(Int32Rect area, string path)
{
    const int Fps = 30;
    /// <summary>The Windows encoder refuses pictures smaller than this.</summary>
    public const int MinSide = 64;
    // shortcut: areas over 4096 x 2304 are scaled down because that is the encoder's limit; use HEVC if full size is ever needed.
    const int MaxWidth = 4096, MaxHeight = 2304;

    // The encoder needs even sizes.
    readonly int width = area.Width & ~1, height = area.Height & ~1;
    readonly Stopwatch clock = new();
    /// <summary>Frame buffers the encoder is done with. A new one per frame would pile up hundreds of megabytes.</summary>
    readonly ConcurrentBag<byte[]> spare = [];
    volatile bool stopping;
    int frame;

    public TimeSpan Elapsed => clock.Elapsed;

    public void Stop() => stopping = true;

    /// <summary>Records until <see cref="Stop"/> is called and the file is complete.</summary>
    public async Task Run()
    {
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        input.FrameRate.Numerator = Fps;
        input.FrameRate.Denominator = 1;
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero };
        using var bitmap = new Gdi.Bitmap(width, height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        source.Starting += (_, e) => { e.Request.SetActualStartPosition(TimeSpan.Zero); clock.Start(); };
        source.SampleRequested += (_, e) =>
        {
            if (stopping) return; // No sample means the end of the video.
            var wait = TimeSpan.FromSeconds((double)frame++ / Fps) - clock.Elapsed;
            if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            // A slow grab drops frames instead of slowing the video down, because the time stamp is the real time.
            frame = Math.Max(frame, (int)(clock.Elapsed.TotalSeconds * Fps));
            var bytes = Grab(bitmap);
            var sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), clock.Elapsed);
            sample.Processed += (_, _) => spare.Add(bytes);
            sample.Duration = TimeSpan.FromSeconds(1.0 / Fps);
            e.Request.Sample = sample;
        };

        double scale = Math.Min(1, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Audio = null;
        profile.Video.Width = (uint)(width * scale) & ~1u;
        profile.Video.Height = (uint)(height * scale) & ~1u;
        profile.Video.FrameRate.Numerator = Fps;
        profile.Video.FrameRate.Denominator = 1;
        // Enough for sharp text: about 9 Mbit/s for a 1080p screen.
        profile.Video.Bitrate = (uint)Math.Clamp(width * height * scale * scale * Fps * 0.15, 1_000_000, 40_000_000);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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
            DrawCursor(g);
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

    /// <summary>Screen grabs leave the mouse pointer out, so it is added by hand.</summary>
    void DrawCursor(Gdi.Graphics g)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || info.Flags != 1 || info.Handle == 0) return;
        using var cursor = new Forms.Cursor(info.Handle);
        var at = new Gdi.Point(info.X - area.X - cursor.HotSpot.X, info.Y - area.Y - cursor.HotSpot.Y);
        cursor.Draw(g, new Gdi.Rectangle(at, cursor.Size));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public int Size, Flags; public IntPtr Handle; public int X, Y; }

    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
}

/// <summary>Small bar with the running time and a Stop button, plus a red frame around the recorded area.</summary>
sealed class RecordingWindow : Window
{
    /// <summary>In a folder of its own that is cleaned up at the next start, should SnipPro not get to it.</summary>
    internal readonly string Temp = Path.Combine(ImageActions.TempFolder, Guid.NewGuid().ToString("N"), "Recording.mp4");
    readonly Recorder recorder;
    readonly Window frame;
    readonly TextBlock time = new() { Foreground = Brushes.White, FontSize = 14, Width = 48, VerticalAlignment = VerticalAlignment.Center, Text = "00:00" };
    bool done;

    public RecordingWindow(Int32Rect area)
    {
        recorder = new Recorder(area, Temp);
        Title = "SnipPro";
        ThemeMode = ThemeMode.Dark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x26));
        var stop = new Button { Content = T("Stop"), MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        stop.Click += (_, _) => Stop();
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 10, 10), FlowDirection = Lang.Current.Flow, Language = Lang.Current.Script,
            Children = { new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Brushes.Red, Margin = new Thickness(0, 0, 10, 0) }, time, stop },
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

    public void Stop()
    {
        recorder.Stop();
        IsEnabled = false;
    }

    async Task Record()
    {
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => time.Text = recorder.Elapsed.ToString(@"mm\:ss"), Dispatcher);
        try
        {
            await Task.Run(recorder.Run);
            timer.Stop();
            Hide();
            frame.Hide();
            Keep();
        }
        catch (Exception e) when (e is COMException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            Hide();
            frame.Hide();
            Message.Show($"{T("The recording failed.")}\n\n{e.Message}", MessageBoxImage.Error);
        }
        finally
        {
            timer.Stop();
            done = true;
            ImageActions.DeleteTemp(Path.GetDirectoryName(Temp)!);
            Close();
        }
    }

    /// <summary>Asks where to save until the video is stored or the user agrees to throw it away.</summary>
    void Keep()
    {
        while (true)
        {
            var dialog = new SaveFileDialog
            {
                Filter = T("Video") + "|*.mp4", DefaultExt = ".mp4", FileName = Dated("Recording"),
                DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            };
            if (dialog.ShowDialog() == true)
            {
                try { File.Move(Temp, dialog.FileName, overwrite: true); return; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Message.Show($"{T("Could not save the recording there.")}\n\n{e.Message}", MessageBoxImage.Error);
                }
            }
            else if (Message.Ask(null, T("Delete this recording?"), MessageBoxImage.None, T("Keep it"), T("Delete")) == 1) return;
        }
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
