using System.Globalization;
using System.Text.Json;

namespace SnipPro;

sealed record Preferences
{
    public static Preferences Current { get; internal set; } = new();
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipPro");
    static string FileName => Path.Combine(Folder, "settings.json");
    public static readonly string[] Languages = ["", "en", "ar", "de", "es", "fa", "fr", "hi", "it", "ja", "ko", "pt", "ru", "tr", "zh"];
    public string Language { get; init; } = "";
    public string Key { get; init; } = "2";
    // One optional Command-Shift key for each additional screenshot action.
    public string OtherKeys { get; init; } = "-----";
    public static readonly string[] Actions = ["Snip a window","Snip the full screen","Snip the last area","Get text from the screen","Pin an area of the screen"];
    public bool Shift { get; init; } = true;
    public bool Option { get; init; }
    public bool Control { get; init; }
    public string Shortcut => (Control ? "⌃" : "") + (Option ? "⌥" : "") + (Shift ? "⇧" : "") + "⌘" + Key;
    public bool ReduceMotion { get; init; }
    public bool Magnifier { get; init; } = true;
    public bool Pointer { get; init; }
    public bool History { get; init; }
    public bool Cards { get; init; }
    public string? Copies { get; init; }
    public Aids Aids { get; init; }
    public bool Pinned { get; init; }
    public SnipMode Mode { get; init; }
    public int Delay { get; init; }
    public RecordingProfile Video { get; init; } = RecordingProfile.Balanced;
    public bool Microphone { get; init; }
    public bool SystemAudio { get; init; }
    public bool Webcam { get; init; }
    public bool Clicks { get; init; }
    public bool ShowKeys { get; init; }
    public bool HardwareExport { get; init; } = true;
    public string Locale => Language == "" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : Language;

    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(FileName));
            if (p != null && Languages.Contains(p.Language) && p.Key is { Length: 1 } && char.IsAsciiLetterOrDigit(p.Key[0]) && Mac.Keys.Contains(p.Key)
                && (p.Shift || p.Control || p.Option) && Enum.IsDefined(p.Mode) && p.Delay is 0 or 3 or 5 or 10
                && p.OtherKeys is { Length: 5 } && p.OtherKeys.All(c => c == '-' || char.IsAsciiLetterOrDigit(c) && Mac.Keys.Contains(c))
                && p.Video is { Valid: true } && RecordingProfile.ValidX264(p.Video.Crf, p.Video.Preset, p.Video.KeyInterval)
                && (p.Copies == null || Path.IsPathFullyQualified(p.Copies))) return p;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string temp = Path.Combine(Folder, Path.GetRandomFileName());
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(temp, FileName, true);
            Current = this;
        }
        finally { File.Delete(temp); }
    }
}

static class History
{
    static string Folder => Path.Combine(Preferences.Folder, "Past snips");
    internal static IEnumerable<FileInfo> Files => Directory.Exists(Folder)
        ? new DirectoryInfo(Folder).EnumerateFiles("*.snippro").Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "N", out _)).OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];
    public static void Clean(bool all = false)
    {
        long size = 0;
        foreach (var file in Files)
            if (all || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30) || (size += file.Length) > 500L << 20) file.Delete();
    }
    public static void Keep(PaintDocument picture, bool copied)
    {
        var p = Preferences.Current;
        if (copied && p.Copies != null)
            Imaging.Save(picture.Flatten(), Path.Combine(p.Copies, $"Snip {DateTime.Now:yyyy-MM-dd HH-mm-ss} {Guid.NewGuid():N}.png"));
        if (!p.History) return;
        Directory.CreateDirectory(Folder);
        var snapshot = picture.HidesContent ? new PaintDocument(picture.Flatten()) :
            new PaintDocument(picture.Width, picture.Height, picture.Layers, guides: picture.Guides);
        ProjectFile.Save(snapshot, Path.Combine(Folder, $"{Guid.NewGuid():N}.snippro"));
        Clean();
    }
}
