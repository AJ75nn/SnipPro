using System.Text.Json.Serialization;
using System.Windows;

namespace SnipPro;

/// <summary>A stretch of a recording that is kept.</summary>
/// <param name="Speed">2 plays it in half the time.</param>
/// <param name="Volume">1 leaves the sound as it is.</param>
sealed record Part(double From, double To, double Speed = 1, double Volume = 1)
{
    /// <summary>How long it plays.</summary>
    public double Length => (To - From) / Speed;
}

/// <summary>A mouse click during a recording, in pixels of the recorded area.</summary>
sealed record Click(double Time, Point At);

/// <summary>A shortcut that was pressed during a recording, such as "Ctrl+C".</summary>
sealed record KeyPress(double Time, string Keys);

enum VideoCodec { H264, Hevc, Av1, Rgb, X264 }

/// <summary>How a video was recorded. It is saved with a project, so that the finished video gets the same quality.</summary>
readonly record struct RecordingPlan(int Width, int Height, int Fps, int Kbps, VideoCodec Codec, bool Cpu, int Crf = 24, string Preset = "veryfast", int KeyInterval = 250)
{
    [JsonIgnore]
    public string CodecName => Codec switch { VideoCodec.X264 => "x264", VideoCodec.Hevc => "H.265", VideoCodec.Av1 => "AV1", VideoCodec.Rgb => "RGB", _ => "H.264" };
}

/// <summary>
/// What makes a document a video. All times are seconds of the recording, not of the finished video. So a drawing stays with what it points at
/// when something before it is cut out or plays faster.
/// </summary>
/// <param name="Length">Of the whole recording.</param>
/// <param name="Parts">What is kept, in the order of the recording.</param>
/// <param name="View">The part of the recorded picture that is left after cropping.</param>
/// <param name="Sound">Volume of what the speakers played, and of a video that was opened.</param>
/// <param name="Voice">Volume of the microphone.</param>
[method: JsonConstructor]
sealed record Film(double Length, Part[] Parts, Int32Rect View, Click[] Clicks, KeyPress[] Keys, bool ShowClicks = false, bool ShowKeys = false, double Sound = 1, double Voice = 1)
{
    public RecordingPlan? Recording { get; init; }

    /// <summary>The shortest part, and the shortest time of a drawing.</summary>
    public const double Least = 0.1;
    /// <summary>A recording has to be shorter than this, in seconds. That is over eleven days, and only a damaged file claims more.</summary>
    public const double Longest = 1e6;
    /// <summary>How long a new drawing stays.</summary>
    public const double Stay = 3;
    /// <summary>How long the picture takes to move in on a zoomed area, and back.</summary>
    const double Glide = 0.6;

    public Film(double length, int width, int height, Click[] clicks, KeyPress[] keys) : this(length, [new Part(0, length)], new Int32Rect(0, 0, width, height), clicks, keys) { }

    /// <summary>How long the finished video plays.</summary>
    public double Duration => Parts.Sum(p => p.Length);

    /// <summary>When a part begins in the finished video.</summary>
    public double StartOf(int part) => Parts.Take(part).Sum(p => p.Length);

    /// <summary>The part that plays at a time of the finished video.</summary>
    public int PartAt(double played)
    {
        for (int i = 0; i < Parts.Length - 1; i++) if (played < Parts[i].Length) return i; else played -= Parts[i].Length;
        return Parts.Length - 1;
    }

    /// <summary>The time in the recording of what the finished video shows at a time.</summary>
    public double ToRecorded(double played)
    {
        int at = PartAt(played);
        var part = Parts[at];
        return Math.Clamp(part.From + (played - StartOf(at)) * part.Speed, part.From, part.To);
    }

    /// <summary>When the finished video shows a time of the recording. What was cut out lies at the cut.</summary>
    public double ToPlayed(double recorded)
    {
        double played = 0;
        foreach (var part in Parts)
        {
            if (recorded < part.From) break;
            if (recorded < part.To) return played + (recorded - part.From) / part.Speed;
            played += part.Length;
        }
        return played;
    }

    public Film With(int part, Part changed) => this with { Parts = [.. Parts.Select((p, i) => i == part ? changed : p)] };

    /// <summary>Cuts a part in two at a time of the finished video. Null when one of them would be too short.</summary>
    public Film? Split(double played)
    {
        int at = PartAt(played);
        var part = Parts[at];
        double cut = ToRecorded(played);
        return cut - part.From < Least || part.To - cut < Least ? null : this with { Parts = [.. Parts[..at], part with { To = cut }, part with { From = cut }, .. Parts[(at + 1)..]] };
    }

    /// <summary>Leaves a part out. Null for the last one there is.</summary>
    public Film? Without(int part) => Parts.Length == 1 ? null : this with { Parts = [.. Parts.Where((_, i) => i != part)] };

    /// <summary>Moves the beginning or the end of a part, as far as its neighbours and the recording allow.</summary>
    public Film Trim(int part, bool end, double recorded)
    {
        var old = Parts[part];
        double first = part > 0 ? Parts[part - 1].To : 0, last = part + 1 < Parts.Length ? Parts[part + 1].From : Length;
        // Where there is less room than the shortest part needs, it takes all there is.
        return With(part, end
            ? old with { To = Math.Clamp(recorded, Math.Min(old.From + Least, last), last) }
            : old with { From = Math.Clamp(recorded, first, Math.Max(first, old.To - Least)) });
    }

    /// <summary>Leaves out all before or after a time of the finished video. Null when nearly nothing would be left.</summary>
    public Film? CutOff(double played, bool before)
    {
        int at = PartAt(played);
        double cut = ToRecorded(played);
        var part = before ? Parts[at] with { From = cut } : Parts[at] with { To = cut };
        return part.To - part.From < Least ? null : this with { Parts = before ? [part, .. Parts[(at + 1)..]] : [.. Parts[..at], part] };
    }

    /// <summary>What of the picture shows at a time, when elements zoom in on parts of it.</summary>
    public static Rect Camera(Rect area, IEnumerable<Layer> layers, double time)
    {
        var view = area;
        foreach (var layer in layers)
        {
            if (layer is not { Visible: true, Mark: { IsFocus: true } focus }) continue;
            double from = layer.From ?? 0, to = layer.To ?? double.MaxValue;
            if (time < from || time >= to) continue;
            double part = Math.Min(1, Math.Min(time - from, to - time) / Math.Min(Glide, (to - from) / 2));
            // Slow at both ends.
            part = part * part * (3 - 2 * part);
            var into = Fit(focus.Frame, area);
            view = new Rect(view.X + (into.X - view.X) * part, view.Y + (into.Y - view.Y) * part, view.Width + (into.Width - view.Width) * part, view.Height + (into.Height - view.Height) * part);
        }
        return view;
    }

    /// <summary>The smallest view around a box that has the shape of the picture and lies in it.</summary>
    static Rect Fit(Rect box, Rect area)
    {
        double size = Math.Clamp(Math.Max(box.Width / area.Width, box.Height / area.Height), 0.05, 1);
        double width = area.Width * size, height = area.Height * size;
        return new Rect(Math.Clamp(box.X + (box.Width - width) / 2, area.X, area.Right - width), Math.Clamp(box.Y + (box.Height - height) / 2, area.Y, area.Bottom - height), width, height);
    }

    /// <summary>Zooms for the clicks of a recording. Clicks that follow each other close by share one.</summary>
    /// <param name="shift">From the recorded picture to the cropped one.</param>
    public IEnumerable<Layer> ZoomsOnClicks(Rect area, Vector shift)
    {
        const double before = 0.9, after = 1.8, size = 0.5;
        var close = new List<(double From, double To, Rect Around)>();
        foreach (var click in Clicks.OrderBy(c => c.Time))
        {
            var at = click.At + shift;
            if (!area.Contains(at)) continue;
            var spot = new Rect(at, at);
            if (close.Count > 0 && close[^1] is var last && click.Time - last.To < before + after && Rect.Union(last.Around, spot) is var both && both.Width < area.Width * size * 0.8 && both.Height < area.Height * size * 0.8)
                close[^1] = (last.From, click.Time, both);
            else close.Add((click.Time, click.Time, spot));
        }
        for (int i = 0; i < close.Count; i++)
        {
            var (first, last, around) = close[i];
            var middle = Mark.Middle(around);
            double from = Math.Max(0, first - before), to = Math.Min(Length, last + after);
            // The next one takes over while this one still shows, so the picture does not go back in between.
            if (i + 1 < close.Count && close[i + 1].From - before < to + 0.5) to = Math.Min(Length, close[i + 1].From - before + 2 * Glide);
            if (to - from < Least) continue;
            var box = Fit(new Rect(middle.X - area.Width * size / 2, middle.Y - area.Height * size / 2, area.Width * size, area.Height * size), area);
            yield return new Layer("Zoom", null, new Mark { Tool = Tool.Focus, Shape = ShapeKind.Rectangle, Points = [box.TopLeft, box.BottomRight] }, From: from, To: to);
        }
    }
}
