using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>
/// The files of a video that is open: the picture, and the sound as tracks of its own that can be read at any place. What a recording is made of lies in
/// a temporary folder, which goes when the video is closed.
/// </summary>
sealed class Reel : IDisposable
{
    public const string VideoStem = "video", VideoName = VideoStem + ".mp4", SoundName = "sound.wav", VoiceName = "voice.wav", NotesName = "recording.json", SourceName = "source.txt";
    /// <summary>Loudness is looked up in steps of this many seconds.</summary>
    public const double PeakStep = 0.02;

    sealed record Notes(Click[] Clicks, KeyPress[] Keys, RecordingPlan? Recording = null);
    public RecordingPlan? Recording { get; private set; }

    readonly string folder;
    float[]? peaks;

    /// <summary>Where its temporary files are. Notes about unsaved work go there too.</summary>
    public string Folder => folder;

    /// <summary>All files a project needs, with their names in it.</summary>
    public IEnumerable<(string Name, string Path)> Files => new[] { (VideoStem + System.IO.Path.GetExtension(Path).ToLowerInvariant(), Path), (SoundName, Sound?.Path), (VoiceName, Voice?.Path) }.Where(f => f.Item2 != null)!;

    public string Path { get; }
    /// <summary>What the speakers played, or the sound of a video that was opened.</summary>
    public SoundTrack? Sound { get; }
    /// <summary>The microphone.</summary>
    public SoundTrack? Voice { get; }
    public int Width { get; }
    public int Height { get; }
    public double Length { get; }
    /// <summary>Bits per second of the whole file.</summary>
    public double Bitrate => new FileInfo(Path).Length * 8 / Length;
    public BitmapSource First { get; }
    public Click[] Clicks { get; private init; } = [];
    public KeyPress[] Keys { get; private init; } = [];
    public bool Lossless => System.IO.Path.GetExtension(Path) == LosslessWriter.Extension;
    /// <summary>It was recorded here. The video itself is silent then, and its sound lies beside it.</summary>
    public bool Own => System.IO.Path.GetDirectoryName(Path) == folder;
    /// <summary>The name of the file that was opened, or null for a new recording.</summary>
    public string? Name { get; private init; }

    Reel(string path, string folder, SoundTrack? sound, SoundTrack? voice)
    {
        (Path, this.folder, Sound, Voice) = (path, folder, sound, voice);
        using var reader = new VideoReader(path);
        (Width, Height, Length, First) = (reader.Width, reader.Height, reader.Length, reader.FrameAt(0));
    }

    /// <summary>The recording before anything is changed in it. Shortcuts are only noted when the user wants to see them.</summary>
    public PaintDocument Document() => new(First, new Film(Length, Width, Height, Clicks, Keys) with { ShowClicks = Clicks.Length > 0 && RecordChoice.Clicks, ShowKeys = Keys.Length > 0, Recording = this.Recording });

    /// <summary>A recording that was just finished in its folder.</summary>
    public static Reel Recorded(string folder, Click[] clicks, KeyPress[] keys, RecordingPlan? recording = null)
    {
        File.WriteAllText(System.IO.Path.Combine(folder, NotesName), JsonSerializer.Serialize(new Notes(clicks, keys, recording), ProjectFile.Plain));
        return InFolder(folder, clicks, keys, null, recording);
    }

    static Reel InFolder(string folder, Click[] clicks, KeyPress[] keys, string? name, RecordingPlan? recording = null)
    {
        var reel = Make(ProjectFile.ProjectVideoTypes.Select(type => System.IO.Path.Combine(folder, VideoStem + type)).FirstOrDefault(File.Exists) ?? throw new InvalidDataException(T("The video is empty.")), folder, () => SoundTrack.Open(System.IO.Path.Combine(folder, SoundName)), () => SoundTrack.Open(System.IO.Path.Combine(folder, VoiceName)), clicks, keys, name);
        reel.Recording = recording;
        return reel;
    }

    /// <summary>What a crash left of a recording, or null when there is nothing to save.</summary>
    /// <param name="film">The state of the work on it, if there was any.</param>
    public static Reel? Left(string folder, Film? film)
    {
        try
        {
            // A video that was opened from a file still lies where it was, only its sound is here.
            string source = System.IO.Path.Combine(folder, SourceName);
            if (film != null && File.Exists(source)) return File.ReadAllText(source) is var path && File.Exists(path) ? Make(path, folder, () => SoundTrack.Open(System.IO.Path.Combine(folder, SoundName)), () => null, film.Clicks, film.Keys, System.IO.Path.GetFileName(path)) : null;
            if (film != null) return InFolder(folder, film.Clicks, film.Keys, null, film.Recording);
            string notes = System.IO.Path.Combine(folder, NotesName);
            return File.Exists(notes) && JsonSerializer.Deserialize<Notes>(File.ReadAllText(notes), ProjectFile.Plain) is { Clicks: { } clicks, Keys: { } keys } note ? InFolder(folder, clicks, keys, null, note.Recording) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>The files of a project, unpacked into a folder.</summary>
    public static Reel Project(string folder, Film film, string path) => InFolder(folder, film.Clicks, film.Keys, System.IO.Path.GetFileName(path), film.Recording);

    /// <summary>Opens any video that Windows can play. The file itself is only read.</summary>
    /// <exception cref="System.Runtime.InteropServices.COMException">Windows can't read it.</exception>
    public static Reel Open(string path)
    {
        string folder = Directory.CreateDirectory(System.IO.Path.Combine(ImageActions.TempFolder, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(System.IO.Path.Combine(folder, SourceName), System.IO.Path.GetFullPath(path));
        return Make(path, folder, () => SoundTrack.FromVideo(path, System.IO.Path.Combine(folder, SoundName)), () => null, [], [], System.IO.Path.GetFileName(path));
    }

    static Reel Make(string path, string folder, Func<SoundTrack?> sound, Func<SoundTrack?> voice, Click[] clicks, KeyPress[] keys, string? name)
    {
        SoundTrack? first = null, second = null;
        try
        {
            (first, second) = (sound(), voice());
            return new Reel(path, folder, first, second) { Clicks = clicks, Keys = keys, Name = name };
        }
        catch
        {
            first?.Dispose();
            second?.Dispose();
            ImageActions.DeleteTemp(folder);
            throw;
        }
    }

    /// <summary>Both tracks together from a sample of the recording on.</summary>
    public void Mix(Film film, long at, short[] into)
    {
        Array.Clear(into);
        var one = new short[into.Length];
        foreach (var (track, volume) in new[] { (Sound, film.Sound), (Voice, film.Voice) })
        {
            if (track == null || volume <= 0) continue;
            track.Read(at, one);
            for (int i = 0; i < one.Length; i++) into[i] = (short)Math.Clamp(into[i] + one[i] * volume, short.MinValue, short.MaxValue);
        }
    }

    public bool HasSound => Sound != null || Voice != null;

    /// <summary>How loud each moment is, from 0 to 1. The first call goes through all of the sound.</summary>
    public float[] Peaks()
    {
        if (peaks != null) return peaks;
        var made = new float[(int)Math.Ceiling(Length / PeakStep)];
        int step = (int)(PeakStep * SoundTrack.Rate);
        var block = new short[step * 2];
        foreach (var track in new[] { Sound, Voice })
            for (int i = 0; track != null && i < made.Length; i++)
            {
                track.Read((long)i * step, block);
                int high = 0;
                foreach (short sample in block) high = Math.Max(high, Math.Abs((int)sample));
                made[i] = Math.Max(made[i], high / 32768f);
            }
        return peaks = made;
    }

    public void Dispose()
    {
        Sound?.Dispose();
        Voice?.Dispose();
        ImageActions.DeleteTemp(folder);
    }
}

/// <summary>
/// The sound of the finished video from a time on, with its cuts, volumes and speeds. Faster parts keep their pitch: short pieces are laid over each other,
/// and each one is moved a little to where it fits its neighbour best.
/// </summary>
sealed class SoundFlow
{
    /// <summary>Samples of a piece that are new, and how far a piece may be moved.</summary>
    const int Hop = SoundTrack.Rate / 50, Reach = Hop / 2;

    readonly Reel reel;
    readonly Film film;
    readonly short[] block = new short[Hop * 2], old = new short[Hop * 2], wide = new short[(Hop + 2 * Reach) * 2];
    int part;
    /// <summary>Samples of this part that were made so far, and how many it has in all.</summary>
    long made, whole;
    /// <summary>Where the last piece began in the recording.</summary>
    double last;
    int used = Hop;

    public SoundFlow(Reel reel, Film film, double from)
    {
        (this.reel, this.film) = (reel, film);
        part = film.PartAt(from);
        Begin(from - film.StartOf(part));
    }

    void Begin(double played)
    {
        var p = film.Parts[part];
        // Counted from the start of the video, or rounding each part would let the sound drift away from the picture.
        whole = (long)Math.Round((film.StartOf(part) + p.Length) * SoundTrack.Rate) - (long)Math.Round(film.StartOf(part) * SoundTrack.Rate);
        made = Math.Clamp((long)(played * SoundTrack.Rate), 0, whole);
        last = Place(made) - Hop;
        used = Hop;
    }

    double Place(long sample) => film.Parts[part].From * SoundTrack.Rate + sample * film.Parts[part].Speed;

    /// <summary>Fills in what comes next, left and right in turn. After the end there is silence.</summary>
    public void Read(short[] into)
    {
        for (int at = 0; at < into.Length / 2;)
        {
            if (used == Hop && !Next()) { Array.Clear(into, at * 2, into.Length - at * 2); return; }
            int count = Math.Min(Hop - used, into.Length / 2 - at);
            Array.Copy(block, used * 2, into, at * 2, count * 2);
            used += count;
            at += count;
        }
    }

    bool Next()
    {
        while (made >= whole)
        {
            if (part == film.Parts.Length - 1) return false;
            part++;
            Begin(0);
        }
        var p = film.Parts[part];
        // What would come next if nothing was moved.
        double on = last + Hop;
        if (p.Speed == 1) reel.Mix(film, (long)Math.Round(last = on), block);
        else
        {
            double place = Place(made);
            reel.Mix(film, (long)Math.Round(on), old);
            reel.Mix(film, (long)Math.Round(place) - Reach, wide);
            int shift = Best();
            for (int i = 0; i < Hop; i++)
                for (int side = 0; side < 2; side++)
                    block[i * 2 + side] = (short)((old[i * 2 + side] * (Hop - i) + wide[(shift + i) * 2 + side] * i) / Hop);
            last = place - Reach + shift;
        }
        // Without this short fade a cut in the middle of a sound clicks.
        const int fade = 200;
        for (int i = 0; i < Hop; i++)
        {
            long before = made + i, after = whole - 1 - before;
            double volume = after < 0 ? 0 : p.Volume;
            if (before < fade && p.From > 0) volume *= (double)before / fade;
            if (after >= 0 && after < fade && p.To < film.Length) volume *= (double)after / fade;
            if (volume == 1) continue;
            for (int side = 0; side < 2; side++) block[i * 2 + side] = (short)Math.Clamp(block[i * 2 + side] * volume, short.MinValue, short.MaxValue);
        }
        // The last piece of a part is cut short.
        int count = (int)Math.Min(Hop, whole - made);
        if (count < Hop) Array.Copy(block, 0, block, (Hop - count) * 2, count * 2);
        used = Hop - count;
        made += count;
        return true;
    }

    /// <summary>How far to move into the new piece so that it goes on as the old one would.</summary>
    int Best()
    {
        const int step = 4;
        long most = long.MinValue;
        int best = Reach;
        for (int shift = 0; shift < 2 * Reach; shift += step)
        {
            long alike = 0;
            for (int i = 0; i < Hop; i += step) alike += (old[i * 2] + old[i * 2 + 1]) * (long)(wide[(shift + i) * 2] + wide[(shift + i) * 2 + 1]);
            if (alike > most) (most, best) = (alike, shift);
        }
        // In silence every place fits.
        return most <= 0 ? Reach : best;
    }
}
