using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>Reads the frames of a video as pictures. Going forward is fast; going back starts again at the key frame before. For one thread at a time.</summary>
sealed class VideoReader : IDisposable
{
    readonly IMFSourceReader reader = null!;
    readonly LosslessReader? lossless;
    readonly int stride, frameHeight;
    /// <summary>The frame that shows, and the one that takes its place.</summary>
    (IMFSample Sample, double Time)? current, next;
    BitmapSource? picture;
    bool ended;
    /// <summary>Some files begin a few frames late. Their first frame counts as the beginning, or the sound would be ahead.</summary>
    readonly double late;

    public int Width { get; }
    public int Height { get; }
    /// <summary>In seconds.</summary>
    public double Length { get; }

    /// <exception cref="COMException">Windows can't read this file.</exception>
    /// <exception cref="InvalidDataException">It is damaged or empty.</exception>
    public VideoReader(string path)
    {
        if (Path.GetExtension(path) == LosslessWriter.Extension)
        {
            lossless = new LosslessReader(path);
            (Width, Height, Length) = (lossless.Width, lossless.Height, lossless.Length);
            return;
        }
        Mf.Start();
        var switches = Mf.Switches(Mf.Converts);
        Mf.MFCreateSourceReaderFromURL(path, switches, out reader);
        reader.SetStreamSelection(Mf.AllStreams, false);
        reader.SetStreamSelection(Mf.VideoStream, true);
        Mf.MFCreateMediaType(out var wanted);
        wanted.SetGUID(Mf.MajorType, Mf.Video);
        wanted.SetGUID(Mf.Subtype, Mf.Rgb32);
        reader.SetCurrentMediaType(Mf.VideoStream, 0, wanted);
        (Width, Height, stride, frameHeight) = Shape();
        if (Width is < 1 or > PaintDocument.MaxSide || Height is < 1 or > PaintDocument.MaxSide || Math.Abs((long)stride) < Width * 4L || Math.Abs((long)stride) * frameHeight > int.MaxValue) throw Damaged();
        reader.GetPresentationAttribute(Mf.WholeFile, Mf.Duration, out var length);
        Mf.Free(wanted);
        Mf.Free(switches);
        next = Read() ?? throw new InvalidDataException(T("The video is empty."));
        late = next.Value.Time;
        next = (next.Value.Sample, 0);
        Length = length.Value / Mf.Second - late;
        if (Length is > 0 and < Film.Longest) return;
        // Who asked for it gets nothing to dispose, so the file would stay open.
        Dispose();
        throw Damaged();
    }

    static InvalidDataException Damaged() => new(T("The video is damaged."));

    /// <summary>The size of the frames and the bytes from one row to the next, which are negative when the bottom row comes first.</summary>
    (int Width, int Height, int Stride, int FrameHeight) Shape()
    {
        reader.GetCurrentMediaType(Mf.VideoStream, out var type);
        type.GetUINT64(Mf.FrameSize, out long size);
        int width = (int)(size >> 32), row = type.GetUINT32(Mf.Stride, out int s) == 0 ? s : width * 4;
        // HEVC can store 1088 rows for a 1080-line picture. Respect the display area, not the padding.
        int height = (int)size;
        if (reader.GetNativeMediaType(Mf.VideoStream, 0, out var native) == 0)
        {
            // The RGB conversion can drop MF_MT_MINIMUM_DISPLAY_APERTURE. Read it from the compressed stream.
            var key = new Guid("d7388766-18fe-48c6-a177-ee894867c8c4");
            var area = new byte[16];
            if (native.GetBlob(key, area, area.Length, out int used) == 0 && used == area.Length && BitConverter.ToInt64(area) == 0)
            {
                int w = BitConverter.ToInt32(area, 8), h = BitConverter.ToInt32(area, 12);
                if (w > 0 && h > 0 && w <= width && h <= height) (width, height) = (w, h);
            }
            Mf.Free(native);
        }
        Mf.Free(type);
        return (width, height, row, (int)size);
    }

    /// <summary>The time from which the last frame that was asked for shows.</summary>
    public double Time => lossless?.Time ?? current?.Time ?? 0;

    /// <summary>The frame that shows at a time. Before the first and after the last one it is the nearest.</summary>
    public BitmapSource FrameAt(double time)
    {
        if (lossless != null) return lossless.FrameAt(time);
        Move(time);
        return picture ??= Picture(current!.Value.Sample);
    }

    void Move(double time)
    {
        // Rounded times must not show the frame before.
        time += 0.0005;
        if (current is { } now && (time < now.Time || !ended && time > now.Time + 3) || current == null && ended) Seek(time);
        if (current == null) (current, next, picture) = (next ?? Read() ?? throw new InvalidDataException(T("The video is empty.")), null, null);
        while (true)
        {
            next ??= Read();
            if (next is not { } following || following.Time > time) return;
            Mf.Free(current!.Value.Sample);
            (current, next, picture) = (next, null, null);
        }
    }

    void Seek(double time)
    {
        Mf.Free(current?.Sample);
        Mf.Free(next?.Sample);
        (current, next, picture, ended) = (null, null, null, false);
        reader.SetCurrentPosition(Guid.Empty, PropVariant.Of((long)((Math.Clamp(time, 0, Math.Max(0, Length - 0.001)) + late) * Mf.Second)));
    }

    (IMFSample, double)? Read()
    {
        while (!ended)
        {
            reader.ReadSample(Mf.VideoStream, 0, out _, out int flags, out long time, out var sample);
            ended = (flags & Mf.EndOfStream) != 0;
            // After an error every further read gives the same error, without an end.
            if ((flags & Mf.Broken) != 0 || (flags & Mf.TypeChanged) != 0 && Shape() != (Width, Height, stride, frameHeight))
            {
                Mf.Free(sample);
                throw Damaged();
            }
            // Some reads only tell that something changed.
            if (sample != null) return (sample, Math.Max(0, time / Mf.Second - late));
        }
        return null;
    }

    BitmapSource Picture(IMFSample sample)
    {
        sample.ConvertToContiguousBuffer(out var buffer);
        buffer.Lock(out nint data, out _, out int length);
        try
        {
            // A file can promise more than a frame holds. Reading on would take whatever lies behind it in memory.
            if (length < Math.Abs(stride) * frameHeight) throw Damaged();
            BitmapSource bitmap;
            if (stride > 0) bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, data, stride * Height, stride);
            else
            {
                var rows = new byte[-stride * Height];
                for (int y = 0; y < Height; y++) Marshal.Copy(data + (frameHeight - 1 - y) * -stride, rows, y * -stride, -stride);
                bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, rows, -stride);
            }
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            buffer.Unlock();
            Mf.Free(buffer);
        }
    }

    public void Dispose()
    {
        if (lossless != null) { lossless.Dispose(); return; }
        Mf.Free(current?.Sample);
        Mf.Free(next?.Sample);
        (current, next) = (null, null);
        Mf.Free(reader);
    }
}

/// <summary>Writes an MP4 from pictures and sound. Both have to be handed over in small turns, so that they lie next to each other in the file.</summary>
sealed class VideoWriter : IDisposable
{
    readonly IMFSinkWriter writer;
    readonly int width, height;
    int video, audio = -1;

    /// <param name="like">A video whose frames are taken over as they are. Null encodes pictures.</param>
    VideoWriter(string path, int width, int height, int fps, int bitrate, bool sound, IMFMediaType? like, bool hardware)
    {
        Mf.Start();
        (this.width, this.height) = (width, height);
        // Without the second switch it would wait whenever sound and picture are not handed over in step.
        var switches = hardware ? Mf.Switches(Mf.Hardware, Mf.Unhurried) : Mf.Switches(Mf.Unhurried);
        try { Mf.MFCreateSinkWriterFromURL(path, 0, switches, out writer); }
        finally { Mf.Free(switches); }
        try
        {
            Configure(like, bitrate, sound, fps);
        }
        catch { Mf.Free(writer); throw; }
    }

    void Configure(IMFMediaType? like, int bitrate, bool sound, int fps)
    {
        if (like != null)
        {
            writer.AddStream(like, out video);
            writer.SetInputMediaType(video, like, null);
        }
        else
        {
            var to = Picture(Mf.H264);
            to.SetUINT32(Mf.Bitrate, bitrate);
            // A key frame each second lets any player jump to where the user wants.
            to.SetUINT32(Mf.KeyFrames, fps);
            writer.AddStream(to, out video);
            var from = Picture(Mf.Rgb32);
            from.SetUINT32(Mf.Stride, width * 4);
            writer.SetInputMediaType(video, from, null);
            Mf.Free(to);
            Mf.Free(from);
        }
        if (sound)
        {
            var to = SoundType(Mf.Aac);
            // 192 kbit/s, one of the few rates the encoder knows.
            to.SetUINT32(Mf.BytesPerSecond, 24000);
            writer.AddStream(to, out audio);
            var from = SoundType(Mf.Pcm);
            from.SetUINT32(Mf.BlockAlign, 4);
            from.SetUINT32(Mf.BytesPerSecond, SoundTrack.Rate * 4);
            writer.SetInputMediaType(audio, from, null);
            Mf.Free(to);
            Mf.Free(from);
        }
        writer.BeginWriting();

        IMFMediaType Picture(Guid format)
        {
            Mf.MFCreateMediaType(out var type);
            type.SetGUID(Mf.MajorType, Mf.Video);
            type.SetGUID(Mf.Subtype, format);
            type.SetUINT64(Mf.FrameSize, Mf.Pair(width, height));
            type.SetUINT64(Mf.FrameRate, Mf.Pair(fps, 1));
            type.SetUINT64(Mf.PixelAspect, Mf.Pair(1, 1));
            type.SetUINT32(Mf.Interlace, 2);
            return type;
        }
        static IMFMediaType SoundType(Guid format)
        {
            Mf.MFCreateMediaType(out var type);
            type.SetGUID(Mf.MajorType, Mf.Audio);
            type.SetGUID(Mf.Subtype, format);
            type.SetUINT32(Mf.SampleRate, SoundTrack.Rate);
            type.SetUINT32(Mf.Channels, 2);
            type.SetUINT32(Mf.SampleBits, 16);
            return type;
        }
    }

    internal static VideoWriter Encode(string path, int width, int height, int fps, int bitrate, bool sound, bool hardware) =>
        new(path, width, height, fps, bitrate, sound, null, hardware);

    /// <summary>A video that is encoded from pictures. Both sides have to be even.</summary>
    public static VideoWriter Create(string path, int width, int height, int fps, int bitrate, bool sound)
    {
        // Not every graphics card takes every size. The encoder of Windows then does it.
        try { return new VideoWriter(path, width, height, fps, bitrate, sound, null, hardware: RecordChoice.Hardware); }
        catch (COMException) { return new VideoWriter(path, width, height, fps, bitrate, sound, null, hardware: false); }
    }

    /// <summary>Adds a picture as rows of BGRA pixels, top row first.</summary>
    public void Add(byte[] pixels, double time, double duration) => Write(video, pixels, width * height * 4, time, duration);

    /// <summary>Adds sound, left and right in turn.</summary>
    public void Add(short[] sound, int samples, double time) => Write(audio, MemoryMarshal.AsBytes(sound.AsSpan(0, samples * 2)).ToArray(), samples * 4, time, (double)samples / SoundTrack.Rate);

    void Write(int stream, byte[] data, int length, double time, double duration)
    {
        Mf.MFCreateMemoryBuffer(length, out var buffer);
        buffer.Lock(out nint target, out _, out _);
        Marshal.Copy(data, 0, target, length);
        buffer.Unlock();
        buffer.SetCurrentLength(length);
        Mf.MFCreateSample(out var sample);
        sample.AddBuffer(buffer);
        sample.SetSampleTime((long)(time * Mf.Second));
        sample.SetSampleDuration((long)(duration * Mf.Second));
        writer.WriteSample(stream, sample);
        Mf.Free(sample);
        Mf.Free(buffer);
    }

    /// <summary>Completes the file.</summary>
    public void Finish() => writer.Finish();

    public void Dispose() => Mf.Free(writer);

    /// <summary>Gives a silent video its sound. The frames are taken over as they are, so that takes seconds and costs no quality.</summary>
    /// <param name="sound">Fills in the sound from one sample to the next.</param>
    public static void AddSound(string from, string to, long samples, Action<long, short[]> sound)
    {
        Mf.Start();
        Mf.MFCreateSourceReaderFromURL(from, null, out var reader);
        reader.SetStreamSelection(Mf.AllStreams, false);
        reader.SetStreamSelection(Mf.VideoStream, true);
        Marshal.ThrowExceptionForHR(reader.GetNativeMediaType(Mf.VideoStream, 0, out var type));
        using var writer = new VideoWriter(to, 0, 0, 0, 0, samples > 0, type, hardware: false);
        var block = new short[SoundTrack.Rate / 5 * 2];
        long at = 0;
        while (true)
        {
            reader.ReadSample(Mf.VideoStream, 0, out _, out int flags, out long time, out var sample);
            if ((flags & Mf.Broken) != 0) throw new InvalidDataException(T("The video is damaged."));
            bool ended = (flags & Mf.EndOfStream) != 0;
            for (; at < samples && (ended || (double)at / SoundTrack.Rate <= time / Mf.Second); at += block.Length / 2)
            {
                sound(at, block);
                writer.Add(block, (int)Math.Min(block.Length / 2, samples - at), (double)at / SoundTrack.Rate);
            }
            if (sample != null) writer.writer.WriteSample(writer.video, sample);
            Mf.Free(sample);
            if (ended) break;
        }
        writer.Finish();
        Mf.Free(type);
        Mf.Free(reader);
    }
}
