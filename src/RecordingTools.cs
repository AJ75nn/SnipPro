using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Gdi = System.Drawing;
using Forms = System.Windows.Forms;

namespace SnipPro;

static class RecordingStorage
{
    /// <summary>With less free space than this in bytes the recording ends by itself, while there is still room to complete its files. Below the other one the bar warns.</summary>
    internal static ulong Least = 300_000_000, Low = 2_000_000_000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);

    // Query the directory itself: a mounted volume can be different from the drive at its root.
    internal static (long? Written, ulong? Available) Read(string folder)
    {
        try
        {
            // Windows directory entries may still say zero until a writer closes its handle.
            long size = 0;
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                size += RandomAccess.GetLength(file);
            }
            return (size, GetDiskFreeSpaceEx(Path.TrimEndingDirectorySeparator(folder) + "\\", out var available, out _, out _) ? available : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null);
        }
    }
}

sealed class Webcam : IAsyncDisposable
{
    readonly MediaCapture capture = new();
    MediaFrameReader? reader;
    Gdi.Bitmap? picture;
    readonly Lock gate = new();

    public async Task Start()
    {
        await capture.InitializeAsync(new MediaCaptureInitializationSettings
        {
            StreamingCaptureMode = StreamingCaptureMode.Video,
            SharingMode = MediaCaptureSharingMode.SharedReadOnly,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu
        });
        var source = capture.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
        if (source?.CurrentFormat?.VideoFormat is not { Width: > 0, Height: > 0 } format) throw new NotSupportedException();
        reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8,
            new Windows.Graphics.Imaging.BitmapSize { Width = 480, Height = 480 * format.Height / format.Width });
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        if (await reader.StartAsync() != MediaFrameReaderStartStatus.Success) throw new NotSupportedException();
        for (int i = 0; i < 60; i++)
        {
            if (Update()) { lastFrame = Environment.TickCount64; return; }
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    bool Update()
    {
        using var frame = reader!.TryAcquireLatestFrame();
        using var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
        if (bitmap == null) return false;
        picture ??= new Gdi.Bitmap(bitmap.PixelWidth, bitmap.PixelHeight, Gdi.Imaging.PixelFormat.Format32bppRgb);
        buffer ??= new byte[picture.Width * picture.Height * 4];
        bitmap.CopyToBuffer(buffer.AsBuffer());
        var data = picture.LockBits(new Gdi.Rectangle(Gdi.Point.Empty, picture.Size), Gdi.Imaging.ImageLockMode.WriteOnly, picture.PixelFormat);
        try { Marshal.Copy(buffer, 0, data.Scan0, buffer.Length); }
        finally { picture.UnlockBits(data); }
        return true;
    }

    byte[]? buffer;
    long lastFrame = Environment.TickCount64;
    public bool Unavailable { get; private set; }
    public void Draw(Gdi.Graphics graphics, int width, int height)
    {
        lock (gate)
        {
            if (Unavailable) return;
            try
            {
                if (Update()) lastFrame = Environment.TickCount64;
                else if (Environment.TickCount64 - lastFrame > 3000) { Unavailable = true; return; }
                if (picture != null) Composite(graphics, picture, width, height);
            }
            catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
            {
                // Losing the camera must not destroy the rest of the screen recording.
                Unavailable = true;
            }
        }
    }

    internal static void Composite(Gdi.Graphics graphics, Gdi.Bitmap image, int width, int height)
    {
        double scale = Math.Min(width * 0.23 / image.Width, height * 0.28 / image.Height);
        int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale)), pad = Math.Max(2, Math.Min(width, height) / 50);
        int x = width - pad - w, y = height - pad - h;
        graphics.FillRectangle(Gdi.Brushes.White, x - 2, y - 2, w + 4, h + 4);
        graphics.DrawImage(image, x, y, w, h);
    }

    public async ValueTask DisposeAsync()
    {
        try { if (reader != null) await reader.StopAsync(); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
        finally { reader?.Dispose(); capture.Dispose(); picture?.Dispose(); }
    }
}

static class FloatingTools
{
    public static void Constrain(Window window)
    {
        if (!window.IsVisible) return;
        var box = Native.Bounds(window);
        var bounds = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        var x = Math.Clamp(box.X, bounds.Left, Math.Max(bounds.Left, bounds.Right - box.Width));
        var y = Math.Clamp(box.Y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - box.Height));
        if (x != box.X || y != box.Y) Native.Place(window, new Int32Rect(x, y, box.Width, box.Height));
    }

    /// <param name="settle">Brings the window back into view after a move, in place of <see cref="Constrain"/>.</param>
    /// <param name="held">Whether it can't be dragged now.</param>
    public static void Track(Window window, FrameworkElement grip, Action? click = null, Action? settle = null, Func<bool>? held = null)
    {
        Point? down = null;
        settle ??= () => Constrain(window);
        grip.Cursor = Cursors.SizeAll;
        // The previews, because a button keeps the events themselves.
        grip.PreviewMouseLeftButtonDown += (_, e) => { down = e.GetPosition(grip); grip.CaptureMouse(); e.Handled = true; };
        grip.LostMouseCapture += (_, _) => down = null;
        grip.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            var by = e.GetPosition(grip) - start;
            if (Math.Abs(by.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(by.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            // From here on it is no click any more, also when nothing can be dragged.
            grip.ReleaseMouseCapture();
            if (held?.Invoke() == true) return;
            var (mouse, box) = (Forms.Cursor.Position, Native.Bounds(window));
            window.DragMove();
            var now = Native.Bounds(window);
            var meant = box with { X = box.X + Forms.Cursor.Position.X - mouse.X, Y = box.Y + Forms.Cursor.Position.Y - mouse.Y };
            // Windows pushes a window down whose top is out of view, even if nothing shows there.
            if (now == meant with { Y = now.Y } && now.Y > meant.Y) Native.Place(window, meant);
            settle();
        };
        grip.PreviewMouseLeftButtonUp += (_, e) =>
        {
            bool tap = down.HasValue;
            grip.ReleaseMouseCapture();
            if (tap) click?.Invoke();
            e.Handled = true;
        };
        window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(settle);
        window.SizeChanged += (_, _) => window.Dispatcher.BeginInvoke(settle);
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            Native.SetWindowDisplayAffinity(handle, Native.ExcludeFromCapture);
            HwndSource.FromHwnd(handle)?.AddHook((nint hwnd, int msg, nint w, nint l, ref bool handled) =>
            {
                if (msg == 0x007E) window.Dispatcher.BeginInvoke(settle); // WM_DISPLAYCHANGE
                return 0;
            });
        };
    }
}
