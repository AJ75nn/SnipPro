using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SnipPro;

/// <summary>Measure the Windows H.264 pipelines offered for this output size. Windows ranks devices within a pipeline.</summary>
static class VideoAcceleration
{
    [StructLayout(LayoutKind.Sequential)]
    readonly struct MediaType(Guid major, Guid subtype)
    {
        public readonly Guid Major = major, Subtype = subtype;
    }

    [DllImport("mfplat.dll", PreserveSig = false)]
    static extern void MFTEnumEx(Guid category, int flags, nint input, in MediaType output, out nint items, out int count);

    static readonly Lazy<string[]> devices = new(() => Find(Mf.H264));
    public static string[] Encoders => devices.Value;

    internal static string[] Find(Guid subtype)
    {
        Mf.Start();
        var category = new Guid("f79eac7d-e545-4387-bdee-d647d7bde42a");
        var friendly = new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3");
        const int hardware = 4, sortAndFilter = 0x40;
        var names = new List<string>();
        try
        {
            MFTEnumEx(category, hardware | sortAndFilter, 0, new MediaType(Mf.Video, subtype), out var items, out var count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var activation = (IMFAttributes)Marshal.GetObjectForIUnknown(Marshal.ReadIntPtr(items, i * IntPtr.Size));
                    try
                    {
                        activation.GetAllocatedString(friendly, out string name, out _);
                        names.Add(name);
                    }
                    finally { Mf.Free(activation); }
                }
            }
            finally
            {
                for (int i = 0; i < count; i++) Marshal.Release(Marshal.ReadIntPtr(items, i * IntPtr.Size));
                Marshal.FreeCoTaskMem(items);
            }
        }
        catch (COMException) { }
        return names.Distinct().ToArray();
    }

    /// <summary>Whether a recording keeps to its bitrate. The encoder of the processor keeps to a quality instead, so its files get as large as what they show needs.</summary>
    public static bool KeepsBitrate(RecordingPlan plan) => !plan.Cpu && (plan.Codec != VideoCodec.H264 || Encoders.Length > 0);

    static readonly ConcurrentDictionary<(int, int, int, string), bool> decisions = new();

    public static bool Select(int width, int height, int fps, int bitrate, string extension, CancellationToken stop)
    {
        if (!RecordChoice.Hardware || Encoders.Length == 0) return false;
        return decisions.GetOrAdd((width, height, fps, extension), _ =>
        {
            var pixels = new byte[checked(width * height * 4)];
            new Random(23).NextBytes(pixels);
            long Measure(bool hardware)
            {
                string file = Path.Combine(Path.GetTempPath(), $"SnipPro-{Guid.NewGuid():N}{extension}");
                try
                {
                    using var writer = VideoWriter.Encode(file, width, height, fps, bitrate, false, hardware);
                    var timer = Stopwatch.StartNew();
                    for (int i = 0; i < 12; i++)
                    {
                        stop.ThrowIfCancellationRequested();
                        writer.Add(pixels, i / (double)fps, 1.0 / fps);
                    }
                    writer.Finish();
                    return timer.ElapsedTicks;
                }
                catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
                {
                    return long.MaxValue;
                }
                finally { File.Delete(file); }
            }
            // The graphics card leaves the processor to the user and keeps to the bitrate, so it only has to be nearly as fast.
            var enabled = Measure(true);
            return enabled != long.MaxValue && enabled / 2 <= Measure(false);
        });
    }
}
