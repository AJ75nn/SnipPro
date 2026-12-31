using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>Reads the frames of a video as pictures. Going forward is fast; going back starts again at the key frame before. For one thread at a time.</summary>
sealed class VideoReader : IDisposable
{
    readonly LosslessReader? lossless;
    readonly string path;
    readonly CancellationToken stop;
    readonly int stride, frameHeight;
    IMFSourceReader reader = null!;
    /// <summary>Windows can't jump to a time in this file, only read it from the beginning on. That is so for videos without a list of their frames, as browsers record them.</summary>
    bool straight;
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

    /// <param name="length">How long it is, if that is known already. Some files have to be read as a whole to find out.</param>
    /// <param name="stop">Ends a search for a frame, which can take minutes in a file without a list of its frames.</param>
    /// <exception cref="COMException">Windows can't read this file.</exception>
    /// <exception cref="InvalidDataException">It is damaged or empty.</exception>
    public VideoReader(string path, double? length = null, CancellationToken stop = default)
    {
        (this.path, this.stop) = (path, stop);
        if (Path.GetExtension(path) == LosslessWriter.Extension)
        {
            lossless = new LosslessReader(path);
            (Width, Height, Length) = (lossless.Width, lossless.Height, lossless.Length);
            return;
        }
        Mf.Start();
        reader = Open(path, unpack: true);
        try
        {
            (Width, Height, stride, frameHeight) = Shape();
            if (Width is < 1 or > PaintDocument.MaxSide || Height is < 1 or > PaintDocument.MaxSide || Math.Abs((long)stride) < Width * 4L || Math.Abs((long)stride) * frameHeight > int.MaxValue) throw Damaged();
            next = Read() ?? throw new InvalidDataException(T("The video is empty."));
            late = next.Value.Time;
            next = (next.Value.Sample, 0);
            Length = length ?? End() - late;
            if (Length is not (> 0 and < Film.Longest)) throw Damaged();
        }
        catch
        {
            // Who asked for it gets nothing to dispose, so the file would stay open.
            Dispose();
            throw;
        }
    }

    /// <param name="unpack">Gives plain pixels. Without it the frames come as they are in the file, which is many times as fast.</param>
    internal static IMFSourceReader Open(string path, bool unpack)
    {
        var switches = unpack ? Mf.Switches(Mf.Converts) : null;
        IMFSourceReader? made = null;
        IMFMediaType? wanted = null;
        try
        {
            Mf.MFCreateSourceReaderFromURL(path, switches, out made);
            made.SetStreamSelection(Mf.AllStreams, false);
            made.SetStreamSelection(Mf.VideoStream, true);
            if (!unpack) return made;
            Mf.MFCreateMediaType(out wanted);
            wanted.SetGUID(Mf.MajorType, Mf.Video);
            wanted.SetGUID(Mf.Subtype, Mf.Rgb32);
            made.SetCurrentMediaType(Mf.VideoStream, 0, wanted);
            return made;
        }
        catch
        {
            Mf.Free(made);
            throw;
        }
        finally
        {
            Mf.Free(wanted);
            Mf.Free(switches);
        }
    }

    /// <summary>When the video ends, in the time of the file.</summary>
    double End()
    {
        double claimed = reader.GetPresentationAttribute(Mf.WholeFile, Mf.Duration, out var end) == 0 ? end.Value / Mf.Second : 0;
        // Files that are written in fragments, so that a crash does not cost all of them, may say nothing. Or Windows takes the beginning of the last fragment for the end, which is no time at all when there is only one.
        return claimed == 0 || Math.Abs(claimed - late) < 0.001 ? EndOfFrames() : claimed;
    }

    /// <summary>When the last frame ends. This reads the whole file but unpacks nothing, so an hour takes a few seconds.</summary>
    double EndOfFrames()
    {
        var packed = Open(path, unpack: false);
        try
        {
            double end = 0;
            // A few false bytes can promise billions of frames. All together they can't be larger than the file, and each needs some bytes for its place and time.
            for (long left = 2 * new FileInfo(path).Length; left > 0; left -= 8)
            {
                packed.ReadSample(Mf.VideoStream, 0, out _, out int flags, out long time, out var sample);
                if (sample != null)
                {
                    if (sample.GetSampleDuration(out long stays) != 0) stays = 0;
                    sample.GetTotalLength(out int size);
                    Mf.Free(sample);
                    end = Math.Max(end, (time + (double)stays) / Mf.Second);
                    left -= size;
                }
                if ((flags & Mf.Broken) != 0) break;
                if ((flags & Mf.EndOfStream) != 0) return end;
            }
            throw Damaged();
        }
        finally { Mf.Free(packed); }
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
        if (current is { } now && (time < now.Time || !ended && !straight && time > now.Time + 3) || current == null && ended) Seek(time);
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
        straight = straight || reader.SetCurrentPosition(Guid.Empty, PropVariant.Of((long)((Math.Clamp(time, 0, Math.Max(0, Length - 0.001)) + late) * Mf.Second))) != 0;
        if (straight)
        {
            // After a jump that failed, some files give no more frames at all.
            // shortcut: every way back unpacks the video from its beginning again, which gets slow after some minutes. Copy it into a file with a list of its frames if anyone edits long ones.
            var again = Open(path, unpack: true);
            Mf.Free(reader);
            reader = again;
        }
        Mf.Free(current?.Sample);
        Mf.Free(next?.Sample);
        (current, next, picture, ended) = (null, null, null, false);
    }

    (IMFSample, double)? Read()
    {
        while (!ended)
        {
            stop.ThrowIfCancellationRequested();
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
    /// <param name="sound">Bits of sound per second in thousands, or 0 for a silent video. The encoder only knows 96, 128, 160 and 192.</param>
    /// <param name="tuning">How the encoder is set, see <see cref="Mf.Tuning"/>. Null leaves it alone.</param>
    VideoWriter(string path, int width, int height, int fps, int bitrate, int sound, IMFMediaType? like, bool hardware, (Guid, int)[]? tuning = null)
    {
        Mf.Start();
        (this.width, this.height) = (width, height);
        // Without the second switch it would wait whenever sound and picture are not handed over in step.
        var switches = hardware ? Mf.Switches(Mf.Hardware, Mf.Unhurried) : Mf.Switches(Mf.Unhurried);
        try { Mf.MFCreateSinkWriterFromURL(path, 0, switches, out writer); }
        finally { Mf.Free(switches); }
        try
        {
            Configure(like, bitrate, sound, fps, tuning);
        }
        catch { Mf.Free(writer); throw; }
    }

    void Configure(IMFMediaType? like, int bitrate, int sound, int fps, (Guid, int)[]? tuning)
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
            // The high profile. Without it Windows takes the simplest one, made for phones of long ago.
            if (tuning != null) to.SetUINT32(Mf.H264Profile, 100);
            var from = Picture(Mf.Rgb32);
            from.SetUINT32(Mf.Stride, width * 4);
            var settings = tuning != null ? Mf.Values(tuning) : null;
            try
            {
                writer.AddStream(to, out video);
                writer.SetInputMediaType(video, from, settings);
            }
            finally
            {
                Mf.Free(to);
                Mf.Free(from);
                Mf.Free(settings);
            }
        }
        if (sound > 0)
        {
            var to = SoundType(Mf.Aac);
            to.SetUINT32(Mf.BytesPerSecond, sound * 125);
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

    internal const int SoundRate = 192;

    /// <param name="quality">For the encoder of the processor, see <see cref="Mf.Tuning"/>. 0 finds one for the bitrate.</param>
    internal static VideoWriter Encode(string path, int width, int height, int fps, int bitrate, bool sound, bool hardware, int soundRate = SoundRate, int quality = 0)
    {
        VideoWriter Make((Guid, int)[]? tuning) => new(path, width, height, fps, bitrate, sound ? soundRate : 0, null, hardware, tuning);
        int? level = hardware ? null : quality > 0 ? quality : Mf.QualityFor(bitrate, width, height, fps);
        // An encoder that does not know one of the settings still works without them.
        try { return Make(Mf.Tuning(fps, level)); }
        catch (Exception e) when (e is COMException or ArgumentException or NotImplementedException) { return Make(null); }
    }

    /// <summary>A video that is encoded from pictures. Both sides have to be even.</summary>
    public static VideoWriter Create(string path, int width, int height, int fps, int bitrate, bool sound)
    {
        // Not every graphics card takes every size. The encoder of Windows then does it.
        try { return Encode(path, width, height, fps, bitrate, sound, RecordChoice.Hardware); }
        catch (COMException) { return Encode(path, width, height, fps, bitrate, sound, hardware: false); }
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

    /// <summary>How many frames a file holds, without decoding them.</summary>
    public static int CountFrames(string path)
    {
        Mf.Start();
        Mf.MFCreateSourceReaderFromURL(path, null, out var reader);
        try
        {
            reader.SetStreamSelection(Mf.AllStreams, false);
            reader.SetStreamSelection(Mf.VideoStream, true);
            int count = 0, flags = 0;
            while ((flags & (Mf.EndOfStream | Mf.Broken)) == 0)
            {
                reader.ReadSample(Mf.VideoStream, 0, out _, out flags, out _, out var sample);
                if (sample != null) count++;
                Mf.Free(sample);
            }
            return count;
        }
        finally { Mf.Free(reader); }
    }

    /// <summary>Whether <see cref="AddSound(string, string, long, Action{long, short[]})"/> can take over the frames of a file: they are of a kind that an MP4 holds, and begin at once.</summary>
    public static bool CanTakeOver(string path)
    {
        Mf.Start();
        Mf.MFCreateSourceReaderFromURL(path, null, out var reader);
        try
        {
            reader.SetStreamSelection(Mf.AllStreams, false);
            reader.SetStreamSelection(Mf.VideoStream, true);
            if (reader.GetNativeMediaType(Mf.VideoStream, 0, out var type) != 0) return false;
            type.GetGUID(Mf.Subtype, out var kind);
            Mf.Free(type);
            if (kind != Mf.H264) return false;
            reader.ReadSample(Mf.VideoStream, 0, out _, out _, out long time, out var first);
            Mf.Free(first);
            return first != null && time == 0;
        }
        finally { Mf.Free(reader); }
    }

    /// <summary>Gives a silent video its sound. The frames are taken over as they are, so that takes seconds and costs no quality.</summary>
    /// <param name="sound">Fills in the sound from one sample to the next.</param>
    public static void AddSound(string from, string to, long samples, Action<long, short[]> sound)
    {
        Mf.Start();
        (long[], long)? decode;
        var reader = VideoReader.Open(from, unpack: false);
        // Left to the garbage collector it would keep the file of the user open.
        try { decode = DecodeTimes(reader); }
        finally { Mf.Free(reader); }
        // Opened again, because Windows can't go back to the beginning of every file.
        reader = VideoReader.Open(from, unpack: false);
        try { AddSound(reader, to, samples, sound, decode); }
        finally { Mf.Free(reader); }
    }

    /// <summary>
    /// When each frame has to be decoded, for files such as MKV that don't tell. Without it Windows drops every frame that shows before one that comes earlier in the file.
    /// Null when the file does tell, or its frames lie in the order they show.
    /// </summary>
    /// <remarks>They begin at 0, so everything has to show later by the time that comes with them.</remarks>
    static (long[] Times, long Later)? DecodeTimes(IMFSourceReader reader)
    {
        var shown = new List<long>();
        bool told = false, ended = false;
        while (!ended && !told)
        {
            reader.ReadSample(Mf.VideoStream, 0, out _, out int flags, out long time, out var sample);
            ended = (flags & (Mf.EndOfStream | Mf.Broken)) != 0;
            if (sample == null) continue;
            shown.Add(time);
            told = sample.GetUINT64(Mf.DecodeTime, out _) == 0;
            Mf.Free(sample);
        }
        if (told || shown.Zip(shown.Skip(1)).All(p => p.First < p.Second)) return null;
        // The same times in order. Frames show so much later that none does before it is decoded.
        var times = shown.Order().ToArray();
        return (times, times.Zip(shown).Max(p => p.First - p.Second));
    }

    static void AddSound(IMFSourceReader reader, string to, long samples, Action<long, short[]> sound, (long[] Times, long Later)? decode)
    {
        Marshal.ThrowExceptionForHR(reader.GetNativeMediaType(Mf.VideoStream, 0, out var type));
        using var writer = new VideoWriter(to, 0, 0, 0, 0, samples > 0 ? SoundRate : 0, type, hardware: false);
        var block = new short[SoundTrack.Rate / 5 * 2];
        long at = 0;
        double later = (decode?.Later ?? 0) / Mf.Second;
        int frame = 0;
        while (true)
        {
            reader.ReadSample(Mf.VideoStream, 0, out _, out int flags, out long time, out var sample);
            if (sample != null && decode is { } order)
            {
                sample.SetUINT64(Mf.DecodeTime, order.Times[Math.Min(frame++, order.Times.Length - 1)]);
                sample.SetSampleTime(time += order.Later);
            }
            if ((flags & Mf.Broken) != 0) throw new InvalidDataException(T("The video is damaged."));
            bool ended = (flags & Mf.EndOfStream) != 0;
            for (; at < samples && (ended || (double)at / SoundTrack.Rate + later <= time / Mf.Second); at += block.Length / 2)
            {
                sound(at, block);
                writer.Add(block, (int)Math.Min(block.Length / 2, samples - at), (double)at / SoundTrack.Rate + later);
            }
            if (sample != null) writer.writer.WriteSample(writer.video, sample);
            Mf.Free(sample);
            if (ended) break;
        }
        writer.Finish();
        Mf.Free(type);
    }
}
