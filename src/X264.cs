using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SnipPro;

/// <summary>Feeds only raw frames or mixed PCM to a separate local FFmpeg process.</summary>
sealed class X264 : IDisposable
{
    /// <summary>In a folder of its own. SnipPro is often started from the downloads, and must not run whatever has this name there.</summary>
    static readonly string Tool = Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe");
    public static bool Available => File.Exists(Tool);
    public static bool Valid(int quality, string preset, int interval) =>
        quality is >= 1 and <= 51 && RecordingProfile.CpuPresets.Contains(preset) && interval is >= 1 and <= 1000;

    readonly Process process;
    readonly Task<string> errors;
    readonly CancellationTokenRegistration cancellation;
    readonly CancellationToken stop;
    readonly Stream input;

    X264(string[] arguments, CancellationToken stop)
    {
        this.stop = stop;
        stop.ThrowIfCancellationRequested();
        if (!Available) throw new NotSupportedException(T("{0} is unavailable. Choose H.264.", "x264"));
        var start = new ProcessStartInfo(Tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true
        };
        start.Environment.Remove("FFREPORT");
        foreach (string arg in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-n" }.Concat(arguments))
            start.ArgumentList.Add(arg);
        try { process = Process.Start(start) ?? throw new IOException(T("The recording failed.")); }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException(e.Message, e); }
        errors = process.StandardError.ReadToEndAsync();
        input = process.StandardInput.BaseStream;
        cancellation = stop.Register(Abort);
    }

    public static X264 Video(string path, RecordingPlan plan, CancellationToken stop = default)
    {
        if (!Valid(plan.Crf, plan.Preset, plan.KeyInterval)) throw new InvalidDataException(T("The recording failed."));
        return new(["-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{plan.Width}x{plan.Height}",
            "-framerate", plan.Fps.ToString(), "-i", "pipe:0", "-an",
            "-vf", "scale=in_range=full:out_range=full:out_color_matrix=bt709,format=yuv420p,setsar=1",
            "-color_range", "pc", "-colorspace", "bt709", "-color_trc", "iec61966-2-1", "-color_primaries", "bt709",
            "-c:v", "libx264", "-profile:v", "main", "-preset", plan.Preset, "-crf", plan.Crf.ToString(),
            "-g", plan.KeyInterval.ToString(), "-movflags", "+negative_cts_offsets", "-flush_packets", "1", "-f", "mp4", Path.GetFullPath(path)], stop);
    }

    public static void AddSound(string video, string path, SoundFlow flow, long samples, CancellationToken stop)
    {
        using var mux = new X264(["-i", Path.GetFullPath(video), "-f", "s16le", "-ar", SoundTrack.Rate.ToString(),
            "-ac", "2", "-i", "pipe:0", "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "aac",
            "-b:a", "160k", "-movflags", "+negative_cts_offsets", "-f", "mp4", Path.GetFullPath(path)], stop);
        var block = new short[8192];
        while (samples > 0)
        {
            int count = (int)Math.Min(samples, block.Length / 2);
            flow.Read(block);
            mux.Write(MemoryMarshal.AsBytes(block.AsSpan(0, count * 2)));
            samples -= count;
        }
        mux.Finish();
    }

    public void Write(ReadOnlySpan<byte> bytes)
    {
        stop.ThrowIfCancellationRequested();
        try { input.Write(bytes); }
        catch (IOException)
        {
            stop.ThrowIfCancellationRequested();
            if (process.WaitForExit(1000)) Check();
            throw;
        }
    }

    public void Finish()
    {
        input.Close();
        if (!process.WaitForExit(30000)) throw new IOException(T("The recording failed."));
        Check();
    }

    void Check()
    {
        stop.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new IOException("x264: " + errors.GetAwaiter().GetResult().Trim());
    }

    void Abort()
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        cancellation.Dispose();
        Abort();
        process.WaitForExit(3000);
        input.Dispose();
        process.Dispose();
    }
}
