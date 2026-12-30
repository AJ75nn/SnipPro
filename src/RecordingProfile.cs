using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace SnipPro;

enum VideoCodec { H264, Hevc, Av1, Rgb, X264 }

/// <summary>Limits are applied to the selected pixels, independently of the display's DPI.</summary>
sealed record RecordingProfile(int Resolution, int Fps, int Kbps, VideoCodec Codec = VideoCodec.H264, bool Cpu = false, int Crf = 24, string Preset = "veryfast", int KeyInterval = 250)
{
    public static readonly int[] Heights = [360, 480, 720, 1080, 1440, 2160, 0];
    public static readonly int[] Speeds = [8, 15, 24, 25, 30, 50, 60];
    public static readonly int[] Rates = [0, 64, 128, 256, 500, 750, 1000, 1500, 2000, 2500, 3000, 3500, 4000, 5000, 6000, 8000, 10000, 12000, 16000, 20000, 25000, 30000, 40000];
    public static readonly string[] CpuPresets = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"];
    public static readonly RecordingProfile Windows = new(1080, 30, 0);
    public static readonly RecordingProfile Obs = new(1080, 30, 0, VideoCodec.X264, true);
    public static readonly RecordingProfile[] Presets = [new(1080, 30, 1500, VideoCodec.Av1), X264.Available ? Obs : Windows, new(1440, 30, 8000),
        new(360, 8, 64, Cpu: true), new(0, 15, 0, VideoCodec.Rgb, true), new(720, 24, 1500)];
    public static RecordingProfile Balanced => Presets[1];
    public bool Valid => Enum.IsDefined(Codec) && Heights.Contains(Resolution) && Speeds.Contains(Fps) && Rates.Contains(Kbps)
        && (Codec != VideoCodec.X264 || (Cpu && Kbps == 0 && X264.Valid(Crf, Preset, KeyInterval)));

    public static RecordingProfile Current
    {
        get
        {
            if (Registry.GetValue(SettingsKey, "RecordingProfile", null) is string json)
                try { if (JsonSerializer.Deserialize<RecordingProfile>(json) is { Valid: true } saved) return saved; }
                catch (JsonException) { }
            return Balanced;
        }
        set
        {
            if (!value.Valid) throw new ArgumentOutOfRangeException(nameof(value));
            Registry.SetValue(SettingsKey, "RecordingProfile", JsonSerializer.Serialize(value));
        }
    }

    public RecordingPlan For(int width, int height)
    {
        if (Codec == VideoCodec.Rgb) return new(width, height, Fps, 0, Codec, true);
        width = Math.Max(Recorder.MinSide, width & ~1);
        height = Math.Max(Recorder.MinSide, height & ~1);
        double scale = Math.Min(1, Math.Min(4096d / width, 2304d / height));
        if (Resolution != 0)
            scale = Math.Min(scale, Math.Min(Resolution * 16d / 9 / Math.Max(width, height), (double)Resolution / Math.Min(width, height)));
        int Fit(int side) => Math.Max(Recorder.MinSide, (int)Math.Round(side * scale / 2) * 2);
        int w = Fit(width), h = Fit(height);
        if (Codec == VideoCodec.X264) return new(w, h, Fps, 0, Codec, true, Crf, Preset, KeyInterval);
        // About 4 Mbps at Full HD. Sublinear scaling leaves more bits per pixel for small text regions.
        int rate = Kbps != 0 ? Kbps : Math.Clamp((int)Math.Round(80 * Math.Pow(w * (double)h / (1920 * 1080), 0.75) * Math.Sqrt(Fps / 30.0)) * 50, 500, 40000);
        return new(w, h, Fps, rate, Codec, Cpu);
    }

    public string Summary(Int32Rect? area, bool sound)
    {
        var plan = area is { } rect ? For(rect.Width, rect.Height) : For(4096, 2304);
        string size = area != null ? $"{plan.Width} × {plan.Height}" : Resolution == 0 ? T("Source") : $"≤ {Resolution}p";
        if (Codec == VideoCodec.Rgb)
            return Ltr($"{size}   ·   {Fps} fps   ·   RGB 8-bit   ·   ") + T("Lossless project");
        if (Codec == VideoCodec.X264)
            return Ltr($"{size}   ·   {Fps} fps   ·   x264   ·   CRF {Crf}   ·   {Preset}");
        string codec = plan.CodecName;
        string rates = T("{0} fps   ·   {1}   ·   {2} Mbps", Fps, codec, (plan.Kbps / 1000.0).ToString("0.###"));
        return Ltr($"{size}   ·   {rates}   ·   ") +
            (plan.Kbps <= 256 ? T("≈ {0} kB/s", (plan.MBPerMinute(sound) * 1000 / 60).ToString("0.#")) :
                T("≈ {0} MB/min", plan.MBPerMinute(sound).ToString("0.#")));
    }
}

readonly record struct RecordingPlan(int Width, int Height, int Fps, int Kbps, VideoCodec Codec, bool Cpu, int Crf = 24, string Preset = "veryfast", int KeyInterval = 250)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string CodecName => Codec switch { VideoCodec.X264 => "x264", VideoCodec.Hevc => "H.265", VideoCodec.Av1 => "AV1", VideoCodec.Rgb => "RGB", _ => "H.264" };
    public double MBPerMinute(bool sound) => new CompressionBudget(60, sound).Size(Kbps);
}
