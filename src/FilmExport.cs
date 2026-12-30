using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>How a video is saved.</summary>
/// <param name="Scale">1 keeps the size of the picture.</param>
sealed record ExportChoice(bool Gif, double Scale, int Fps, int TargetMbps = 0, int TargetKbps = 0)
{
    public static readonly ExportChoice Whole = new(false, 1, 30);
    /// <summary>A GIF has no sound and hardly any compression, so a long one would be larger than anyone wants.</summary>
    public const double LongestGif = 60;

    public int Bitrate(PaintDocument doc)
    {
        if (TargetKbps > 0) return checked(TargetKbps * 1000);
        if (TargetMbps > 0) return TargetMbps * 1_000_000;
        var (width, height) = SizeOf(doc);
        if (doc.Film?.Recording is { Kbps: >= 64 and <= 40000 } recording)
            return (int)Math.Clamp(recording.Kbps * 1000 * Scale * Scale, 64_000, 40_000_000);
        return (int)Math.Clamp((double)width * height * Fps * 0.15, 1_000_000, 40_000_000);
    }

    /// <summary>The size of the finished video. Encoders only take even sides.</summary>
    public (int Width, int Height) SizeOf(PaintDocument doc)
    {
        int Side(int side) => Gif ? Math.Max(1, (int)Math.Round(side * Scale)) : Math.Max(Recorder.MinSide, (int)Math.Round(side * Scale) & ~1);
        return (Side(doc.Width), Side(doc.Height));
    }
}

/// <summary>Writes the finished video to a file.</summary>
static class FilmExport
{
    /// <summary>Saves the video. The file only appears once it is complete.</summary>
    /// <param name="done">Is told how much is done, from 0 to 1.</param>
    /// <exception cref="OperationCanceledException">The user has changed their mind.</exception>
    public static void Save(PaintDocument doc, Reel reel, string path, ExportChoice choice, Action<double>? done = null, CancellationToken stop = default, double? previewSeconds = null, bool overwrite = true)
    {
        doc = doc.Snapshot();
        string fresh = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"SnipPro {Path.GetRandomFileName()}{Path.GetExtension(path)}");
        try
        {
            if (choice.Gif) SaveGif(doc, reel, fresh, choice, done, stop);
            else if (previewSeconds == null && UsesX264(doc, choice))
                SaveX264(doc, reel, fresh, choice, done, stop);
            else if (previewSeconds == null && CanReuse(doc, reel, choice)) SaveAsRecorded(doc.Film!, reel, fresh);
            else
            {
                var (width, height) = choice.SizeOf(doc);
                var hardware = VideoAcceleration.Select(width, height, choice.Fps, choice.Bitrate(doc), Path.GetExtension(path), stop);
                try { SaveVideo(doc, reel, fresh, choice, done, stop, hardware, previewSeconds); }
                catch (Exception e) when (hardware && e is COMException or ArgumentException)
                {
                    stop.ThrowIfCancellationRequested();
                    File.Delete(fresh);
                    SaveVideo(doc, reel, fresh, choice, done, stop, false, previewSeconds);
                }
            }
            stop.ThrowIfCancellationRequested();
            File.Move(fresh, path, overwrite);
        }
        finally { File.Delete(fresh); }
    }

    /// <summary>Whether the frames can be taken over as they were recorded. The sound may still have another volume.</summary>
    internal static bool CanReuse(PaintDocument doc, Reel reel, ExportChoice choice)
    {
        int fps = doc.Film?.Recording?.Fps ?? 30;
        return choice == new ExportChoice(false, 1, fps) && IsUnchanged(doc, reel);
    }

    static bool IsUnchanged(PaintDocument doc, Reel reel)
    {
        var film = doc.Film!;
        if (!Path.GetExtension(reel.Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) return false;
        // The sound of an opened file only stays as it is when the whole file does.
        if (!reel.Own && film.Sound != 1) return false;
        return film.Parts is [{ Speed: 1, Volume: 1, From: 0 } only] && only.To == film.Length && film.View == new Int32Rect(0, 0, reel.Width, reel.Height)
            && doc.Layers.All(l => l.Paper && l is { Visible: true, Opacity: 1 }) && !(film.ShowClicks && film.Clicks.Length > 0) && !(film.ShowKeys && film.Keys.Length > 0);
    }

    internal static bool UsesX264(PaintDocument doc, ExportChoice choice) =>
        X264.Available && !choice.Gif && choice.TargetMbps == 0 && choice.TargetKbps == 0
        && doc.Film?.Recording is { Codec: VideoCodec.X264 } p && X264.Valid(p.Crf, p.Preset, p.KeyInterval);

    static void SaveX264(PaintDocument doc, Reel reel, string path, ExportChoice choice, Action<double>? done, CancellationToken stop)
    {
        var film = doc.Film!;
        bool reuse = CanReuse(doc, reel, choice);
        if (reuse && (!reel.Own || !reel.HasSound)) { File.Copy(reel.Path, path); return; }
        var (width, height) = choice.SizeOf(doc);
        var plan = film.Recording!.Value with { Width = width, Height = height, Fps = choice.Fps };
        // A new path avoids touching the source even when audio muxing is cancelled.
        string video = reuse ? reel.Path : reel.HasSound ? path + ".video.mp4" : path;
        try
        {
            if (!reuse)
            {
                int frames = Math.Max(1, (int)Math.Round(film.Duration * choice.Fps));
                using var writer = X264.Video(video, plan, stop);
                foreach (var (pixels, at) in Frames(doc, reel, width, height, frames, choice.Fps, stop))
                {
                    writer.Write(pixels);
                    done?.Invoke((at + 1.0) / frames * (reel.HasSound ? .9 : 1));
                }
                writer.Finish();
            }
            if (reel.HasSound)
                X264.AddSound(video, path, new SoundFlow(reel, film, 0), (long)Math.Round(film.Duration * SoundTrack.Rate), stop);
            done?.Invoke(1);
        }
        finally { if (!reuse && reel.HasSound) File.Delete(video); }
    }

    static void SaveAsRecorded(Film film, Reel reel, string path)
    {
        if (!reel.Own || !reel.HasSound) File.Copy(reel.Path, path);
        else VideoWriter.AddSound(reel.Path, path, (long)(film.Length * SoundTrack.Rate), (at, block) => reel.Mix(film, at, block));
    }

    static void SaveVideo(PaintDocument doc, Reel reel, string path, ExportChoice choice, Action<double>? done, CancellationToken stop, bool hardware, double? previewSeconds)
    {
        var film = doc.Film!;
        var (width, height) = choice.SizeOf(doc);
        int bitrate = choice.Bitrate(doc);
        using var writer = VideoWriter.Encode(path, width, height, choice.Fps, bitrate, reel.HasSound, hardware);
        var flow = new SoundFlow(reel, film, 0);
        int frames = Math.Max(1, (int)Math.Round(Math.Min(film.Duration, previewSeconds ?? film.Duration) * choice.Fps));
        foreach (var (pixels, at) in Frames(doc, reel, width, height, frames, choice.Fps, stop))
        {
            writer.Add(pixels, (double)at / choice.Fps, 1.0 / choice.Fps);
            if (reel.HasSound)
            {
                long first = (long)at * SoundTrack.Rate / choice.Fps, next = (at + 1L) * SoundTrack.Rate / choice.Fps;
                var sound = new short[(next - first) * 2];
                flow.Read(sound);
                writer.Add(sound, sound.Length / 2, (double)first / SoundTrack.Rate);
            }
            done?.Invoke((at + 1.0) / frames);
        }
        writer.Finish();
    }

    static void SaveGif(PaintDocument doc, Reel reel, string path, ExportChoice choice, Action<double>? done, CancellationToken stop)
    {
        var (width, height) = choice.SizeOf(doc);
        using var file = File.Create(path);
        using var gif = new GifWriter(file, width, height);
        int frames = Math.Max(1, (int)Math.Round(Math.Min(doc.Film!.Duration, ExportChoice.LongestGif) * choice.Fps));
        foreach (var (pixels, at) in Frames(doc, reel, width, height, frames, choice.Fps, stop))
        {
            // Times are whole hundredths, so what is lost by rounding goes to the next frame.
            gif.Add(pixels, (int)Math.Round((at + 1) * 100.0 / choice.Fps) - (int)Math.Round(at * 100.0 / choice.Fps));
            done?.Invoke((at + 1.0) / frames);
        }
    }

    /// <summary>The frames of the finished video one after the other, as rows of BGRA pixels. The array is only good until the next one.</summary>
    static IEnumerable<(byte[] Pixels, int At)> Frames(PaintDocument doc, Reel reel, int width, int height, int count, int fps, CancellationToken stop)
    {
        var film = doc.Film!;
        // Drawing is by far the slowest step, so several threads share it. Half of the processors stay free for the rest of the computer.
        int hands = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        var spare = new ConcurrentBag<byte[]>();
        using var work = new BlockingCollection<Action<FilmDrawer>>();
        var threads = Enumerable.Range(0, hands).Select(_ =>
        {
            var thread = new Thread(() => { var drawer = new FilmDrawer(doc, width, height); foreach (var draw in work.GetConsumingEnumerable()) draw(drawer); }) { IsBackground = true, Name = "Drawing" };
            // WPF draws text only on threads of this kind.
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread;
        }).ToList();
        try
        {
            using var reader = new VideoReader(reel.Path);
            var waiting = new Queue<Task<byte[]>>();
            int sent = 0;
            for (int at = 0; at < count; at++)
            {
                // A few frames ahead keep all threads busy. More would only take memory.
                for (; sent < count && waiting.Count < hands + 2; sent++)
                {
                    stop.ThrowIfCancellationRequested();
                    double time = film.ToRecorded((double)sent / fps);
                    var frame = reader.FrameAt(time);
                    var ready = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                    waiting.Enqueue(ready.Task);
                    work.Add(drawer =>
                    {
                        try
                        {
                            var pixels = spare.TryTake(out var used) ? used : new byte[width * height * 4];
                            drawer.Draw(frame, time, pixels);
                            ready.SetResult(pixels);
                        }
                        catch (Exception e) { ready.SetException(e); }
                    });
                }
                var done = waiting.Dequeue().GetAwaiter().GetResult();
                yield return (done, at);
                spare.Add(done);
            }
        }
        finally
        {
            work.CompleteAdding();
            foreach (var thread in threads) thread.Join();
        }
    }
}

/// <summary>Draws finished frames, one at a time, always into the same bitmap. For one thread.</summary>
sealed class FilmDrawer(PaintDocument doc, int width, int height)
{
    readonly RenderTargetBitmap target = new(width, height, 96, 96, PixelFormats.Pbgra32);
    readonly DrawingVisual visual = new();

    public void Draw(BitmapSource frame, double time, byte[] pixels)
    {
        var seen = doc.SeenAt(frame, time);
        bool sameSize = width == doc.Width && height == doc.Height;
        if (sameSize && FilmPainter.IsPlain(doc, seen, time)) { seen.First(l => l.Paper).Image!.CopyPixels(pixels, width * 4, 0); return; }
        RenderOptions.SetBitmapScalingMode(visual, sameSize ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            // A layer that is hidden or see-through leaves black, as videos have no transparency.
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            if (!sameSize) dc.PushTransform(new ScaleTransform((double)width / doc.Width, (double)height / doc.Height));
            FilmPainter.Draw(dc, doc, seen, time);
        }
        target.Clear();
        target.Render(visual);
        target.CopyPixels(pixels, width * 4, 0);
    }
}

/// <summary>
/// Writes a moving GIF that plays over and over. Windows can only pack single pictures, without their times, so the parts of its files are put together here.
/// Each frame only holds the box in which something changed.
/// </summary>
sealed class GifWriter : IDisposable
{
    readonly Stream file;
    readonly int width, height;
    readonly byte[] before;
    /// <summary>The last frame waits here until it is known how long it stays.</summary>
    (byte[] Data, int Time)? waiting;

    public GifWriter(Stream file, int width, int height)
    {
        (this.file, this.width, this.height) = (file, width, height);
        before = new byte[width * height * 4];
        file.Write("GIF89a"u8);
        Number(width);
        Number(height);
        file.Write([0x70, 0, 0]);
        // Zero times means for ever.
        file.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]);
    }

    void Number(int value) => file.Write([(byte)value, (byte)(value >> 8)]);

    /// <param name="time">How long it shows, in hundredths of a second.</param>
    public void Add(byte[] pixels, int time)
    {
        var box = waiting == null ? new Int32Rect(0, 0, width, height) : Changed(pixels);
        if (box.IsEmpty) { waiting = (waiting!.Value.Data, waiting.Value.Time + time); return; }
        Write();
        waiting = (Pack(pixels, box), time);
        Array.Copy(pixels, before, before.Length);
    }

    Int32Rect Changed(byte[] pixels)
    {
        int row = width * 4, top = 0, bottom = height - 1;
        bool Same(int y) => pixels.AsSpan(y * row, row).SequenceEqual(before.AsSpan(y * row, row));
        while (top < height && Same(top)) top++;
        if (top == height) return Int32Rect.Empty;
        while (Same(bottom)) bottom--;
        int left = width, right = -1;
        for (int y = top; y <= bottom; y++)
        {
            var now = MemoryMarshal.Cast<byte, int>(pixels.AsSpan(y * row, row));
            var old = MemoryMarshal.Cast<byte, int>(before.AsSpan(y * row, row));
            int first = 0, last = width - 1;
            while (first < left && now[first] == old[first]) first++;
            left = Math.Min(left, first);
            while (last > right && now[last] == old[last]) last--;
            right = Math.Max(right, last);
        }
        return new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>A part of a frame with a palette of its own, as a GIF holds it.</summary>
    byte[] Pack(byte[] pixels, Int32Rect box)
    {
        var part = new byte[box.Width * box.Height * 4];
        for (int y = 0; y < box.Height; y++) Array.Copy(pixels, ((box.Y + y) * width + box.X) * 4, part, y * box.Width * 4, box.Width * 4);
        var image = BitmapSource.Create(box.Width, box.Height, 96, 96, PixelFormats.Bgr32, null, part, box.Width * 4);
        var single = new MemoryStream();
        var encoder = new GifBitmapEncoder { Frames = { BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Indexed8, new BitmapPalette(image, 256), 0)) } };
        encoder.Save(single);
        var data = single.ToArray();

        // The colors come after the head, or else after the description of the picture.
        int at = 13;
        byte[] colors = [];
        if ((data[10] & 0x80) != 0)
        {
            colors = data[at..(at + (3 << (data[10] & 7) + 1))];
            at += colors.Length;
        }
        while (data[at] == 0x21)
        {
            at += 2;
            while (data[at] != 0) at += data[at] + 1;
            at++;
        }
        int flags = data[at + 9];
        at += 10;
        if ((flags & 0x80) != 0)
        {
            colors = data[at..(at + (3 << (flags & 7) + 1))];
            at += colors.Length;
        }
        int start = at++;
        while (data[at] != 0) at += data[at] + 1;
        int size = System.Numerics.BitOperations.Log2((uint)(colors.Length / 3)) - 1;
        return [0x2C, (byte)box.X, (byte)(box.X >> 8), (byte)box.Y, (byte)(box.Y >> 8), (byte)box.Width, (byte)(box.Width >> 8), (byte)box.Height, (byte)(box.Height >> 8), (byte)(0x80 | flags & 0x40 | size), .. colors, .. data[start..(at + 1)]];
    }

    void Write()
    {
        if (waiting is not { } frame) return;
        // The frame stays when the next one comes, which only covers what changed.
        file.Write([0x21, 0xF9, 4, 4, (byte)frame.Time, (byte)(frame.Time >> 8), 0, 0]);
        file.Write(frame.Data);
    }

    /// <summary>Writes the last frame and the end.</summary>
    public void Dispose()
    {
        Write();
        waiting = null;
        file.WriteByte(0x3B);
    }
}
