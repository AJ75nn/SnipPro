using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SnipPro;

/// <summary>The time of a recording. It stands still during a pause, for picture, sound and clicks alike.</summary>
sealed class RecordClock
{
    readonly Lock gate = new();
    /// <summary>When it began to run, as if there had been no pauses, and when it was stopped.</summary>
    long start, stopped;
    bool running, started;

    public bool Running { get { lock (gate) return running; } }

    public double Now { get { lock (gate) return !started ? 0 : Seconds((running ? Stopwatch.GetTimestamp() : stopped) - start); } }

    static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;

    public void Run()
    {
        lock (gate)
        {
            if (running) return;
            long now = Stopwatch.GetTimestamp();
            start = started ? start + now - stopped : now;
            running = started = true;
        }
    }

    public void Pause()
    {
        lock (gate)
        {
            if (!running) return;
            stopped = Stopwatch.GetTimestamp();
            running = false;
        }
    }

    /// <summary>The time in the recording of a moment that Windows gives in units of 100 nanoseconds, or null when it was not running.</summary>
    public double? At(long moment)
    {
        lock (gate)
        {
            if (!running) return null;
            double time = moment / 10_000_000.0 - Seconds(start);
            return time < 0 ? null : time;
        }
    }
}

/// <summary>Sound in a plain WAV file: 48000 samples a second, left and right, 16 bits each. Any part of it can be read.</summary>
sealed class SoundTrack : IDisposable
{
    public const int Rate = 48000;
    const int Head = 44;
    /// <summary>The clocks of sound cards run a little differently. Smaller differences are left alone, because each correction can be heard.</summary>
    const int Slack = Rate * 40 / 1000;
    /// <summary>Longer sound, or a longer silence in it, is not taken from files, in seconds. A few false bytes could fill the disk otherwise.</summary>
    internal const double Longest = 12 * 3600, LongestGap = 3600;

    readonly FileStream file;
    readonly Lock gate = new();
    long samples;

    SoundTrack(FileStream file, long samples) => (this.file, this.samples) = (file, samples);

    public string Path => file.Name;

    /// <summary>How many samples there are of each side.</summary>
    public long Samples { get { lock (gate) return samples; } }

    public static SoundTrack Create(string path)
    {
        var track = new SoundTrack(new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read), 0);
        track.file.Write(new byte[Head]);
        return track;
    }

    /// <summary>Opens a track that was made here before. Null when there is none.</summary>
    /// <exception cref="InvalidDataException">It is a sound file of another kind.</exception>
    public static SoundTrack? Open(string path)
    {
        if (!File.Exists(path)) return null;
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = new byte[Head];
        // The head of a recording that was cut short is still empty.
        if (file.ReadAtLeast(head, Head, throwOnEndOfStream: false) == Head && (head[0] == 0 || BitConverter.ToInt16(head, 22) == 2 && BitConverter.ToInt32(head, 24) == Rate && head[34] == 16)) return new SoundTrack(file, (file.Length - Head) / 4);
        file.Dispose();
        throw new InvalidDataException(T("The project is damaged."));
    }

    /// <summary>Puts in what was heard at a time. Silence fills the gap before it, because Windows sends nothing while nothing plays.</summary>
    public void Put(double time, ReadOnlySpan<short> sound)
    {
        lock (gate)
        {
            long at = (long)(time * Rate), late = at - samples;
            if (late > Slack) FillTo(at);
            else if (late < -Slack)
            {
                // This part is there already.
                int known = (int)Math.Min(-late, sound.Length / 2);
                sound = sound[(known * 2)..];
            }
            file.Position = Head + samples * 4;
            file.Write(MemoryMarshal.AsBytes(sound));
            samples += sound.Length / 2;
        }
    }

    public void FillTo(double time) { lock (gate) FillTo((long)(time * Rate)); }

    void FillTo(long to)
    {
        var silence = new byte[1 << 16];
        file.Position = Head + samples * 4;
        for (long left = (to - samples) * 4; left > 0; left -= silence.Length) file.Write(silence, 0, (int)Math.Min(left, silence.Length));
        samples = Math.Max(samples, to);
    }

    /// <summary>Reads from a sample on. Beside the track there is silence.</summary>
    public void Read(long at, Span<short> into)
    {
        into.Clear();
        lock (gate)
        {
            if (at < 0)
            {
                if (-at * 2 >= into.Length) return;
                into = into[(int)(-at * 2)..];
                at = 0;
            }
            if (at >= samples) return;
            file.Position = Head + at * 4;
            into = into[..(int)Math.Min(into.Length, (samples - at) * 2)];
            file.ReadExactly(MemoryMarshal.AsBytes(into));
        }
    }

    /// <summary>Completes the file, so that other programs can play it too.</summary>
    public void Finish()
    {
        lock (gate)
        {
            file.Position = 0;
            using var head = new BinaryWriter(file, System.Text.Encoding.ASCII, leaveOpen: true);
            head.Write("RIFF"u8);
            head.Write((uint)(Head - 8 + samples * 4));
            head.Write("WAVEfmt "u8);
            head.Write(16);
            foreach (short part in new short[] { 1, 2 }) head.Write(part);
            head.Write(Rate);
            head.Write(Rate * 4);
            foreach (short part in new short[] { 4, 16 }) head.Write(part);
            head.Write("data"u8);
            head.Write((uint)(samples * 4));
        }
    }

    public void Dispose() => file.Dispose();

    /// <summary>How long Windows may take for the next bit of sound.</summary>
    internal static TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Unpacks the sound of a video. Null when it has none.</summary>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    public static SoundTrack? FromVideo(string path, string wav)
    {
        SoundTrack? track = null, made = null;
        Exception? error = null;
        int read = 0, before = -1;
        // On a thread of its own, because the decoder of Windows never comes back from some damaged files.
        var work = new Thread(() =>
        {
            try { made = Unpack(path, () => track = Create(wav), ref read); }
            catch (Exception e) { error = e; }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Sound of a video" };
        work.Start();
        while (!work.Join(Patience))
        {
            int now = Volatile.Read(ref read);
            if (now == before)
            {
                // Nothing can end that thread. Without the file it stops as soon as it comes back.
                track?.Dispose();
                throw new InvalidDataException(T("The video is damaged."));
            }
            before = now;
        }
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        return made;
    }

    static SoundTrack? Unpack(string path, Func<SoundTrack> create, ref int read)
    {
        Mf.Start();
        Mf.MFCreateSourceReaderFromURL(path, null, out var reader);
        IMFMediaType? wanted = null, type = null;
        SoundTrack? track = null;
        bool done = false;
        try
        {
            reader.SetStreamSelection(Mf.AllStreams, false);
            if (reader.GetNativeMediaType(Mf.AudioStream, 0, out var native) != 0) return null;
            Mf.Free(native);
            reader.SetStreamSelection(Mf.AudioStream, true);
            Mf.MFCreateMediaType(out wanted);
            wanted.SetGUID(Mf.MajorType, Mf.Audio);
            wanted.SetGUID(Mf.Subtype, Mf.Pcm);
            wanted.SetUINT32(Mf.SampleBits, 16);
            reader.SetCurrentMediaType(Mf.AudioStream, 0, wanted);
            reader.GetCurrentMediaType(Mf.AudioStream, out type);
            type.GetUINT32(Mf.SampleRate, out int rate);
            type.GetUINT32(Mf.Channels, out int channels);
            if (rate is < 1000 or > 1_000_000 || channels is < 1 or > 64) throw new InvalidDataException(T("The video is damaged."));
            track = create();
            while (true)
            {
                reader.ReadSample(Mf.AudioStream, 0, out _, out int flags, out long time, out var sample);
                // Every further read would give the same error, without an end. What was heard until then is still good.
                if ((flags & Mf.Broken) != 0) break;
                Interlocked.Increment(ref read);
                if (sample != null)
                {
                    sample.ConvertToContiguousBuffer(out var buffer);
                    buffer.Lock(out nint data, out _, out int length);
                    var sound = new short[length / 2];
                    Marshal.Copy(data, sound, 0, sound.Length);
                    buffer.Unlock();
                    Mf.Free(buffer);
                    Mf.Free(sample);
                    if (IsTooFar(time / Mf.Second, track.Samples)) throw new InvalidDataException(T("The video is damaged."));
                    track.Put(time / Mf.Second, Even(sound, channels, rate));
                }
                if ((flags & Mf.EndOfStream) != 0) break;
            }
            track.Finish();
            done = true;
            return track;
        }
        finally
        {
            // An open file could not be deleted.
            if (!done) track?.Dispose();
            Mf.Free(type);
            Mf.Free(wanted);
            Mf.Free(reader);
        }
    }

    internal static bool IsTooFar(double time, long samples) => !(time <= Longest && time - (double)samples / Rate <= LongestGap);

    /// <summary>Sound of any kind as two sides with the usual rate.</summary>
    // shortcut: straight lines between samples and only the first two channels, use the resampler of Windows if anyone hears it.
    internal static short[] Even(short[] sound, int channels, int rate)
    {
        if (channels == 2 && rate == Rate) return sound;
        int count = sound.Length / channels, made = (int)((long)count * Rate / rate);
        var even = new short[made * 2];
        for (int i = 0; i < made; i++)
        {
            double at = (double)i * rate / Rate;
            int one = Math.Min((int)at, count - 1), two = Math.Min(one + 1, count - 1);
            for (int side = 0; side < 2; side++)
            {
                int channel = Math.Min(side, channels - 1);
                even[i * 2 + side] = (short)(sound[one * channels + channel] + (sound[two * channels + channel] - sound[one * channels + channel]) * (at - one));
            }
        }
        return even;
    }
}

/// <summary>Records what the speakers play, or the microphone, into a track.</summary>
sealed class SoundCapture : IDisposable
{
    readonly IAudioClient client;
    readonly IAudioCaptureClient packets;
    readonly SoundTrack track;
    readonly RecordClock clock;
    readonly Thread thread;
    volatile bool stopping;

    /// <summary>The device went away while it was recording, such as headphones that were unplugged.</summary>
    public bool Lost { get; private set; }

    /// <exception cref="COMException">There is no such device, or Windows does not allow it.</exception>
    public SoundCapture(bool microphone, SoundTrack track, RecordClock clock)
    {
        (this.track, this.clock) = (track, clock);
        client = AudioDevice.Open(microphone ? AudioDevice.Microphone : AudioDevice.Speakers, microphone ? 0 : AudioDevice.Loopback);
        client.GetService(typeof(IAudioCaptureClient).GUID, out object service);
        packets = (IAudioCaptureClient)service;
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Sound" };
        client.Start();
        thread.Start();
    }

    void Run()
    {
        var sound = Array.Empty<short>();
        try
        {
            while (!stopping)
            {
                packets.GetNextPacketSize(out int waiting);
                if (waiting == 0) { Thread.Sleep(10); continue; }
                packets.GetBuffer(out nint data, out int count, out int flags, out _, out long moment);
                if (sound.Length < count * 2) sound = new short[count * 2];
                const int silent = 2;
                if ((flags & silent) != 0) Array.Clear(sound); else Marshal.Copy(data, sound, 0, count * 2);
                packets.ReleaseBuffer(count);
                if (clock.At(moment) is { } time) track.Put(time, sound.AsSpan(0, count * 2));
            }
        }
        catch (COMException) { Lost = true; }
    }

    public void Dispose()
    {
        stopping = true;
        thread.Join();
        try { client.Stop(); } catch (COMException) { }
        Mf.Free(packets);
        Mf.Free(client);
    }
}

/// <summary>Plays sound that is made on demand. Its position is the clock for the picture.</summary>
sealed class SoundPlayer : IDisposable
{
    const int Ahead = SoundTrack.Rate / 8;

    readonly IAudioClient? client;
    readonly IAudioRenderClient? output;
    readonly Stopwatch clock = new();
    readonly Thread? thread;
    volatile bool stopping;
    long written;
    double reached;

    /// <param name="fill">Fills in the next sound, left and right in turn.</param>
    public SoundPlayer(Action<short[]> fill)
    {
        try
        {
            client = AudioDevice.Open(AudioDevice.Speakers, 0);
            client.GetService(typeof(IAudioRenderClient).GUID, out object service);
            output = (IAudioRenderClient)service;
        }
        // Without speakers the picture plays alone.
        catch (COMException) { client = null; }
        clock.Start();
        if (client == null) return;
        thread = new Thread(() => Run(fill)) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Playing" };
        thread.Start();
    }

    /// <summary>Seconds that were heard so far.</summary>
    public double Position
    {
        get
        {
            if (client == null || !clock.IsRunning) return clock.Elapsed.TotalSeconds;
            try
            {
                client.GetCurrentPadding(out int waiting);
                // It moves in steps, but never back.
                return reached = Math.Max(reached, (Interlocked.Read(ref written) - waiting) / (double)SoundTrack.Rate);
            }
            catch (COMException) { return reached; }
        }
    }

    void Run(Action<short[]> fill)
    {
        var sound = new short[SoundTrack.Rate / 50 * 2];
        try
        {
            bool started = false;
            while (!stopping)
            {
                client!.GetCurrentPadding(out int waiting);
                if (waiting > Ahead)
                {
                    if (!started) client.Start();
                    started = true;
                    Thread.Sleep(5);
                    continue;
                }
                fill(sound);
                output!.GetBuffer(sound.Length / 2, out nint data);
                Marshal.Copy(sound, 0, data, sound.Length);
                output.ReleaseBuffer(sound.Length / 2, 0);
                Interlocked.Add(ref written, sound.Length / 2);
            }
        }
        // The device is gone. The picture stands still until it is played again.
        catch (COMException) { }
    }

    public void Dispose()
    {
        stopping = true;
        thread?.Join();
        try { client?.Stop(); } catch (COMException) { }
        Mf.Free(output);
        Mf.Free(client);
    }
}

/// <summary>The sound devices of Windows. It converts whatever they use to the format of <see cref="SoundTrack"/>.</summary>
static class AudioDevice
{
    public const int Speakers = 0, Microphone = 1, Loopback = 0x20000;

    public static IAudioClient Open(int kind, int flags)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice? device = null;
        try
        {
            devices.GetDefaultAudioEndpoint(kind, 0, out device);
            device.Activate(typeof(IAudioClient).GUID, 23, 0, out object service);
            var client = (IAudioClient)service;
            const int convert = unchecked((int)0x88000000);
            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = SoundTrack.Rate, BytesPerSecond = SoundTrack.Rate * 4, Block = 4, Bits = 16 };
            // Room for half a second, should the computer be busy.
            client.Initialize(0, flags | convert, 5_000_000, 0, format, 0);
            return client;
        }
        finally
        {
            Mf.Free(device);
            Mf.Free(devices);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Block, Bits, More; }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    void Skip1();
    void GetDefaultAudioEndpoint(int kind, int role, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    void Activate(in Guid type, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    void Initialize(int mode, int flags, long buffer, long period, in AudioDevice.WaveFormat format, nint session);
    void Skip2(); void Skip3();
    void GetCurrentPadding(out int waiting);
    void Skip5(); void Skip6(); void Skip7();
    void Start();
    void Stop();
    void Skip10(); void Skip11();
    void GetService(in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    void GetBuffer(out nint data, out int count, out int flags, out long place, out long moment);
    void ReleaseBuffer(int count);
    void GetNextPacketSize(out int count);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioRenderClient
{
    void GetBuffer(int count, out nint data);
    void ReleaseBuffer(int count, int flags);
}
