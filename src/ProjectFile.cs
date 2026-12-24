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
static class ProjectFile
{
    const string Json = "picture.json";

    // What came later is optional, so older projects still open.
    sealed record Contents(int Version, int Width, int Height, int Active, Layer[] Layers, Guide[]? Guides = null);

    public static bool Is(string? path) => string.Equals(Path.GetExtension(path), ".snippro", StringComparison.OrdinalIgnoreCase);

    public static void Save(PaintDocument picture, string path)
    {
        // Built in memory first: a failure must not leave the user's existing file damaged.
        File.WriteAllBytes(path, Pack(picture).ToArray());
    }

    public static MemoryStream Pack(PaintDocument picture)
    {
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            // Writing the JSON stores the bitmaps on the way, so it goes in last.
            string json = JsonSerializer.Serialize(new Contents(1, picture.Width, picture.Height, picture.ActiveIndex, [.. picture.Layers], [.. picture.Guides]), Options(zip));
            using var writer = new StreamWriter(zip.CreateEntry(Json).Open());
            writer.Write(json);
        }
        return buffer;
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
        try
        {
            using var stream = zip.GetEntry(Json)?.Open() ?? throw new InvalidDataException(T("This is not a SnipPro project."));
            var c = JsonSerializer.Deserialize<Contents>(stream, Options(zip)) ?? throw new InvalidDataException(T("The project is empty."));
            if (c.Version > 1) throw new InvalidDataException(T("This project was made by a newer SnipPro."));
            if (c.Width is < 1 or > PaintDocument.MaxSide || c.Height is < 1 or > PaintDocument.MaxSide || c.Layers is not { Length: > 0 } || c.Active < 0 || c.Active >= c.Layers.Length || !c.Layers.All(l => IsSound(l, c)) || c.Guides?.Contains(null!) == true || !GroupsAreSound(c.Layers))
                throw new InvalidDataException(T("The project is damaged."));
            return new PaintDocument(c.Width, c.Height, c.Layers, c.Active, c.Guides?.Where(g => g.At >= 0 && g.At <= (g.Vertical ? c.Width : c.Height)));
        }
        catch (Exception e) when (e is JsonException or FormatException or NotSupportedException or ArgumentException) { throw new InvalidDataException(T("The project is damaged."), e); }
    }

    /// <summary>Rules the rest of the app relies on, which a damaged or hand-edited file could break.</summary>
    static bool IsSound(Layer? layer, Contents c)
    {
        if (layer is not { Name: not null, Opacity: >= 0 and <= 1 } || layer.Image == null == (layer.Mark == null)) return false;
        if (layer.Image is { } pixels) return pixels.PixelWidth == c.Width && pixels.PixelHeight == c.Height;
        var m = layer.Mark!;
        int needed = m.IsText ? 1 : m.Image != null || m.Tool is Tool.Shape or Tool.Number ? 2 : 1;
        return m.Points?.Count >= needed && m.Points.TrueForAll(p => Math.Abs(p.X) < 1e6 && Math.Abs(p.Y) < 1e6)
            && Enum.IsDefined(m.Tool) && Enum.IsDefined(m.Shape) && m.Text != null && m.Font is { Family: not null, Size: > 0 and <= 10000 }
            && m is { Size: > 0 and < 1e6, Opacity: >= 0 and <= 1, Turns: >= 0 and <= 3, Angle: >= 0 and < 360, Wrap: null or (> 0 and < 1e6) };
    }

    /// <summary>The layers of a group have to lie next to each other.</summary>
    static bool GroupsAreSound(Layer[] layers) => layers.Where((l, i) => l.Group != null && (i == 0 || layers[i - 1].Group != l.Group)).Select(l => l.Group).ToList() is var starts && starts.Distinct().Count() == starts.Count;

    static JsonSerializerOptions Options(ZipArchive zip) => new()
    {
        IncludeFields = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new ColorConverter(), new PointConverter(), new BitmapConverter(zip) },
    };

    sealed class ColorConverter : JsonConverter<Color>
    {
        public override Color Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => (Color)System.Windows.Media.ColorConverter.ConvertFromString(reader.GetString());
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
        int count;

        public override bool CanConvert(Type type) => typeof(BitmapSource).IsAssignableFrom(type);

        public override BitmapSource Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var entry = zip.GetEntry(reader.GetString() ?? "")?.Open() ?? throw new JsonException("Missing bitmap");
            var memory = new MemoryStream();
            entry.CopyTo(memory);
            memory.Position = 0;
            try { return Imaging.Normalize(BitmapFrame.Create(memory, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)); }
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
