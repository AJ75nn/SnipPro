using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>
/// A picture with all its layers still editable: a zip holding picture.json and one PNG per bitmap.
/// </summary>
static partial class ProjectFile
{
    const string Json = "picture.json";

    // What came later is optional, so older projects still open.
    sealed record Head(int Version);
    sealed record Contents(int Version, int Width, int Height, int Active, Layer[] Layers, Guide[]? Guides = null, Film? Film = null);

    public static bool Is(string? path) => string.Equals(Path.GetExtension(path), ".snippro", StringComparison.OrdinalIgnoreCase);

    public static void Save(PaintDocument picture, string path)
    {
        // Built in memory first: a failure must not leave the user's existing file damaged.
        File.WriteAllBytes(path, Pack(picture).ToArray());
    }

    public static MemoryStream Pack(PaintDocument picture)
    {
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true)) Write(zip, picture);
        return buffer;
    }

    static void Write(ZipArchive zip, PaintDocument picture)
    {
        // Writing the JSON stores the bitmaps on the way, so it goes in last.
        int version = picture.Film != null ? 3 : picture.Marks.Any(m => m.Tool == Tool.Redact) ? 2 : 1;
        string json = JsonSerializer.Serialize(new Contents(version, picture.Width, picture.Height, picture.ActiveIndex, [.. picture.Layers], [.. picture.Guides], picture.Film), Options(zip));
        using var writer = new StreamWriter(zip.CreateEntry(Json).Open());
        writer.Write(json);
    }

    /// <exception cref="InvalidDataException">The file is damaged or not a project.</exception>
    public static PaintDocument Load(string path)
    {
        using var file = File.OpenRead(path);
        return Unpack(file);
    }

    /// <exception cref="InvalidDataException">The data is damaged or not a project.</exception>
    public static PaintDocument Unpack(Stream data)
    {
        using var zip = new ZipArchive(data, ZipArchiveMode.Read);
        return Read(zip, video: false);
    }

    static PaintDocument Read(ZipArchive zip, bool video)
    {
        try
        {
            using var stream = new StreamReader(zip.GetEntry(Json)?.Open() ?? throw new InvalidDataException(T("This is not a SnipPro project.")));
            string json = stream.ReadToEnd();
            // Looked at first, because what is new in a later version can't be read. Redacted areas came with 2, videos with 3.
            int? version = JsonSerializer.Deserialize<Head>(json)?.Version;
            if (version == 3 && !video) throw new InvalidDataException(T("This project is a video, which can't be opened here."));
            if (version > 3) throw new InvalidDataException(T("This project was made by a newer SnipPro."));
            var c = JsonSerializer.Deserialize<Contents>(json, Options(zip)) ?? throw new InvalidDataException(T("The project is empty."));
            if (c.Width is < 1 or > PaintDocument.MaxSide || c.Height is < 1 or > PaintDocument.MaxSide || c.Layers is not { Length: > 0 } || c.Active < 0 || c.Active >= c.Layers.Length || !c.Layers.All(l => IsSound(l, c)) || c.Guides?.Contains(null!) == true || !GroupsAreSound(c.Layers) || c.Film != null != (version == 3) || c.Film != null && !IsSound(c.Film, c))
                throw new InvalidDataException(T("The project is damaged."));
            return new PaintDocument(c.Width, c.Height, c.Layers, c.Active, c.Guides?.Where(g => g.At >= 0 && g.At <= (g.Vertical ? c.Width : c.Height)), c.Film);
        }
        catch (Exception e) when (e is JsonException or FormatException or NotSupportedException or ArgumentException) { throw new InvalidDataException(T("The project is damaged."), e); }
    }

    /// <summary>Rules the rest of the app relies on, which a damaged or hand-edited file could break.</summary>
    static bool IsSound(Layer? layer, Contents c)
    {
        if (layer is not { Name: not null, Opacity: >= 0 and <= 1 } || layer.Image == null == (layer.Mark == null) || layer.From is < 0 or > 1e7 || layer.To is < 0 or > 1e7) return false;
        if (layer.Image is { } pixels) return pixels.PixelWidth == c.Width && pixels.PixelHeight == c.Height;
        var m = layer.Mark!;
        int needed = m.IsText ? 1 : m.Image != null || m.Tool is Tool.Shape or Tool.Number or Tool.Redact or Tool.Focus ? 2 : 1;
        return m.Points?.Count >= needed && m.Points.TrueForAll(p => Math.Abs(p.X) < 1e6 && Math.Abs(p.Y) < 1e6)
            && Enum.IsDefined(m.Tool) && Enum.IsDefined(m.Shape) && Enum.IsDefined(m.Cover) && m.Text != null && m.Font is { Family: { } family, Size: > 0 and <= 10000 } && family.IndexOfAny(PathMarks) < 0
            && m is { Size: > 0 and < 1e6, Opacity: >= 0 and <= 1, Turns: >= 0 and <= 3, Angle: >= 0 and < 360, Wrap: null or (> 0 and < 1e6) };
    }

    static bool IsSound(Film film, Contents c)
    {
        if (film is not { Length: > 0 and < Film.Longest, Parts.Length: > 0, Clicks: not null, Keys: not null, Sound: >= 0 and <= 4, Voice: >= 0 and <= 4 } || film.View is not { X: >= 0, Y: >= 0 } || film.View.Width != c.Width || film.View.Height != c.Height) return false;
        // A video can be shorter than a part may be. Then it is kept as a whole.
        double from = 0, least = Math.Min(Film.Least / 2, film.Length);
        foreach (var part in film.Parts)
        {
            if (part is not { Speed: >= 0.1 and <= 16, Volume: >= 0 and <= 4 } || !(part.From >= from) || !(part.To - part.From >= least) || part.To > film.Length + 0.001) return false;
            from = part.To;
        }
        return film.Clicks.All(k => k != null && Math.Abs(k.At.X) < 1e6 && Math.Abs(k.At.Y) < 1e6) && film.Keys.All(k => k is { Keys.Length: < 60 });
    }

    /// <summary>WPF takes a font name with one of these for an address and fetches the font from there, even from another computer.</summary>
    static readonly char[] PathMarks = ['#', '/', '\\', ':'];

    /// <summary>The layers of a group have to lie next to each other.</summary>
    static bool GroupsAreSound(Layer[] layers) => layers.Where((l, i) => l.Group != null && (i == 0 || layers[i - 1].Group != l.Group)).Select(l => l.Group).ToList() is var starts && starts.Distinct().Count() == starts.Count;

    /// <summary>For data without pictures.</summary>
    public static readonly JsonSerializerOptions Plain = new() { Converters = { new PointConverter() } };

    static JsonSerializerOptions Options(ZipArchive zip) => new()
    {
        IncludeFields = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new ColorConverter(), new PointConverter(), new BitmapConverter(zip) },
    };

    sealed class ColorConverter : JsonConverter<Color>
    {
        // Only the form that Write makes. Others can name a color profile, which WPF would fetch from any address.
        public override Color Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetString() is { } text && text.StartsWith('#') ? (Color)System.Windows.Media.ColorConverter.ConvertFromString(text) : throw new JsonException("Not a color");
        public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }

    sealed class PointConverter : JsonConverter<Point>
    {
        public override Point Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Point.Parse(reader.GetString());
        public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Keeps bitmaps as PNG entries next to the JSON, which only names them.</summary>
    sealed class BitmapConverter(ZipArchive zip) : JsonConverter<BitmapSource>
    {
        /// <summary>A few bytes in the file can stand for gigabytes of pixels. This many need 4 GB.</summary>
        const long MaxPixels = 1_000_000_000;

        int count;
        long pixels;

        public override bool CanConvert(Type type) => typeof(BitmapSource).IsAssignableFrom(type);

        public override BitmapSource Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var entry = zip.GetEntry(reader.GetString() ?? "") ?? throw new JsonException("Missing bitmap");
            if (entry.Length > MaxPixels) throw new JsonException("Too many pixels");
            var memory = new MemoryStream();
            using (var stream = entry.Open()) stream.CopyTo(memory);
            memory.Position = 0;
            try
            {
                var size = BitmapDecoder.Create(memory, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                if ((pixels += (long)size.PixelWidth * size.PixelHeight) > MaxPixels) throw new JsonException("Too many pixels");
                memory.Position = 0;
                return Imaging.Normalize(BitmapFrame.Create(memory, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad));
            }
            catch (Exception e) when (e is FileFormatException or System.Runtime.InteropServices.COMException or OverflowException) { throw new JsonException("Damaged bitmap", e); }
        }

        public override void Write(Utf8JsonWriter writer, BitmapSource value, JsonSerializerOptions options)
        {
            string name = $"{++count}.png";
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(value) } };
            var memory = new MemoryStream();
            encoder.Save(memory);
            // PNGs are packed already.
            using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            memory.WriteTo(entry);
            writer.WriteStringValue(name);
        }
    }
}
