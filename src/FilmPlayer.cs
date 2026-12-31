using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SnipPro;

/// <summary>Plays the finished video in the editor, or shows single frames of it. It works on a thread of its own and tells on the thread that made it.</summary>
sealed class FilmPlayer : IDisposable
{
    readonly Reel reel;
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly AutoResetEvent wake = new(false);
    readonly Lock gate = new();
    readonly Thread thread;
    readonly CancellationTokenSource quit = new();
    Film film;
    SoundPlayer? sound;
    double position, started;
    bool wanted = true;
    volatile bool showing;

    /// <summary>A frame, its time in the recording, and the time in the finished video.</summary>
    public event Action<BitmapSource, double, double>? Shown;
    /// <summary>It came to the end by itself.</summary>
    public event Action? Ended;
    /// <summary>The file can't be read any more.</summary>
    public event Action<string>? Failed;

    public FilmPlayer(Reel reel, Film film)
    {
        (this.reel, this.film) = (reel, film);
        thread = new Thread(Run) { IsBackground = true, Name = "Video" };
        thread.Start();
    }

    public bool Playing => sound != null;

    /// <summary>Where the finished video is, in seconds.</summary>
    public double Position { get { lock (gate) return Now(); } }

    double Now() => sound == null ? position : Math.Min(film.Duration, started + sound.Position);

    /// <summary>Shows the frame at a time. While it plays, it goes on from there.</summary>
    public void Seek(double played)
    {
        bool playing = Playing;
        Pause();
        lock (gate) (position, wanted) = (Math.Clamp(played, 0, film.Duration), true);
        if (playing) Play(); else wake.Set();
    }

    public void Play()
    {
        if (Playing) return;
        lock (gate)
        {
            // At the end it starts over.
            if (position >= film.Duration - 0.05) position = 0;
            started = position;
            sound = new SoundPlayer(new SoundFlow(reel, film, position).Read);
        }
        wake.Set();
    }

    public void Pause()
    {
        SoundPlayer? playing;
        lock (gate)
        {
            position = Now();
            (playing, sound) = (sound, null);
        }
        playing?.Dispose();
    }

    /// <summary>The video was edited. The same moment of the recording stays in view.</summary>
    public void Change(Film changed)
    {
        double recorded;
        lock (gate)
        {
            if (changed == film) return;
            recorded = film.ToRecorded(Now());
        }
        bool playing = Playing;
        Pause();
        lock (gate) (film, position, wanted) = (changed, Math.Min(changed.ToPlayed(recorded), changed.Duration), true);
        if (playing) Play(); else wake.Set();
    }

    void Run()
    {
        try
        {
            using var reader = new VideoReader(reel.Path, reel.Length, quit.Token);
            BitmapSource? last = null;
            while (true)
            {
                Film now;
                double at;
                bool playing, ended;
                lock (gate)
                {
                    if (quit.IsCancellationRequested) return;
                    (now, at, playing) = (film, Now(), sound != null);
                    ended = playing && at >= film.Duration;
                    if (!wanted && !playing) at = -1;
                    // The window may still be busy with the frame before. Then this one waits, so that none pile up.
                    else if (!showing) wanted = false;
                }
                if (at < 0) { wake.WaitOne(); continue; }
                if (showing) { Thread.Sleep(2); continue; }
                // Exactly at the end the last frame shows, not the first one after it.
                double recorded = now.ToRecorded(Math.Min(at, now.Duration - 0.001));
                var frame = reader.FrameAt(recorded);
                if (frame != last || !playing)
                {
                    showing = true;
                    ui.BeginInvoke(DispatcherPriority.Render, () => { showing = false; if (!quit.IsCancellationRequested) Shown?.Invoke(frame, recorded, at); });
                    last = frame;
                }
                if (ended) { ui.BeginInvoke(() => { if (Playing && Position >= film.Duration) { Pause(); Ended?.Invoke(); } }); Thread.Sleep(30); }
                else if (playing) Thread.Sleep(4);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is COMException or IOException or InvalidDataException) { ui.BeginInvoke(() => { if (!quit.IsCancellationRequested) Failed?.Invoke(e.Message); }); }
    }

    public void Dispose()
    {
        Pause();
        // Not only between two frames, or closing the window could wait for a long search.
        quit.Cancel();
        wake.Set();
        thread.Join();
    }
}

/// <summary>Draws a moment of the finished video. The editor and the export share it, so that both look the same.</summary>
static class FilmPainter
{
    /// <summary>How long a click and a shortcut can be seen.</summary>
    const double ClickTime = 0.5, KeyTime = 1.6;

    public static void Draw(DrawingContext dc, PaintDocument doc, IReadOnlyList<Layer> seen, double time)
    {
        var area = doc.Area;
        var view = Film.Camera(area, seen, time);
        dc.PushClip(new RectangleGeometry(area));
        double scale = area.Width / view.Width;
        if (view != area) dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -view.X * scale, -view.Y * scale));
        PaintDocument.Draw(dc, area, seen);
        DrawClicks(dc, doc, time);
        if (view != area) dc.Pop();
        DrawKeys(dc, doc, time);
        dc.Pop();
    }

    /// <summary>Whether a moment shows nothing but the frame itself.</summary>
    public static bool IsPlain(PaintDocument doc, IReadOnlyList<Layer> seen, double time) => seen.All(l => l.Paper ? l is { Visible: true, Opacity: 1 } : !l.Visible) && !ClicksAt(doc.Film!, time).Any() && KeyAt(doc.Film!, time) == null;

    static IEnumerable<Click> ClicksAt(Film film, double time) => film.ShowClicks ? film.Clicks.Where(c => time >= c.Time && time < c.Time + ClickTime) : [];

    static KeyPress? KeyAt(Film film, double time) => film.ShowKeys ? film.Keys.LastOrDefault(k => time >= k.Time && time < k.Time + KeyTime) : null;

    /// <summary>Marks on a video are as large in relation to it as on a screen with 1080 rows.</summary>
    static double Unit(Film film) => Math.Max(1, film.View.Height / 1080.0);

    public static void DrawClicks(DrawingContext dc, PaintDocument doc, double time)
    {
        var film = doc.Film!;
        foreach (var click in ClicksAt(film, time))
        {
            double part = (time - click.Time) / ClickTime, size = (10 + 22 * (1 - (1 - part) * (1 - part))) * Unit(film);
            byte alpha = (byte)(230 * (1 - part));
            var at = click.At - new Vector(film.View.X, film.View.Y);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(alpha / 3), 0xFF, 0xD6, 0x0A)), new Pen(new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xD6, 0x0A)), 4 * Unit(film)), at, size, size);
        }
    }

    public static void DrawKeys(DrawingContext dc, PaintDocument doc, double time)
    {
        var film = doc.Film!;
        if (KeyAt(film, time) is not { } press) return;
        // Small videos get smaller letters.
        double unit = Math.Min(Unit(film), doc.Width / 300.0);
        var text = new FormattedText(Lang.Keys(press.Keys), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 26 * unit, Brushes.White, 1);
        double width = text.Width + 36 * unit, height = text.Height + 16 * unit;
        double left = Math.Clamp((KeyTime - (time - press.Time)) / 0.3, 0, 1);
        dc.PushOpacity(left);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0x20, 0x20, 0x22)), null, new Rect((doc.Width - width) / 2, doc.Height - height - 24 * unit, width, height), 10 * unit, 10 * unit);
        dc.DrawText(text, new Point((doc.Width - text.Width) / 2, doc.Height - height - 16 * unit));
        dc.Pop();
    }
}
