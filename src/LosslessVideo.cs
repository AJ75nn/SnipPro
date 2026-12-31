using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>Private project stream. Top-down BGR32 from the capture buffer, no scaling or YUV conversion.</summary>
sealed class LosslessWriter : IDisposable
{
    internal const string Extension = ".sniprgb";
    internal const uint Magic = 0x31424752; // RGB1
    internal const int Rows = 1;
    internal const int MaxPixels = 32 * 1024 * 1024;
    readonly int width, height;
    readonly BinaryWriter writer;
    readonly byte[] previous;
    readonly byte[] patch;
    readonly MemoryStream zipped = new();
    double anchor = -1;
    int changes;
    long bytesSinceAnchor, anchorBytes;

    public LosslessWriter(string path, int width, int height)
    {
        if (!Fits(width, height)) throw new NotSupportedException(T("The video is too large."));
        (this.width, this.height) = (width, height);
        previous = new byte[width * height * 4];
        patch = new byte[width * Rows * 4];
        writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        writer.Write(Magic);
        writer.Write(width);
        writer.Write(height);
        writer.Write(0d); // patched at finish
    }

    internal static bool Fits(int w, int h) => w is >= 1 and <= PaintDocument.MaxSide && h is >= 1 and <= PaintDocument.MaxSide && (long)w * h <= MaxPixels;

    public void Add(byte[] pixels, double time)
    {
        if (pixels.Length != previous.Length) throw new ArgumentException(nameof(pixels));
        if (anchor >= 0 && pixels.AsSpan().SequenceEqual(previous)) return;
        // Static periods cost nothing. Bound the work needed to seek through a changing scene.
        bool key = anchor < 0 || changes >= 1800 || (time - anchor >= 5 && bytesSinceAnchor > anchorBytes * 2);
        zipped.SetLength(0);
        using (var output = new ZLibStream(zipped, key ? CompressionLevel.Optimal : CompressionLevel.Fastest, true))
        {
            if (key) output.Write(pixels);
            else
            {
                using var parts = new BinaryWriter(output, System.Text.Encoding.UTF8, true);
                for (int y = 0; y < height; y += Rows)
                {
                    int start = y * width * 4, count = Math.Min(Rows, height - y) * width * 4;
                    var now = pixels.AsSpan(start, count);
                    var old = previous.AsSpan(start, count);
                    if (now.SequenceEqual(old)) continue;
                    // Store only the changed interval in this scanline. XOR turns unchanged pixels into runs of zeros.
                    int first = 0, last = count;
                    while (now[first] == old[first]) first++;
                    while (now[last - 1] == old[last - 1]) last--;
                    for (int i = first; i < last; i++) patch[i] = (byte)(now[i] ^ old[i]);
                    parts.Write(start + first);
                    parts.Write(last - first);
                    parts.Write(patch, first, last - first);
                }
                parts.Write(-1);
            }
        }
        writer.Write(time);
        writer.Write((int)zipped.Length * (key ? -1 : 1));
        writer.Write(zipped.GetBuffer(), 0, (int)zipped.Length);
        pixels.CopyTo(previous, 0);
        if (key) (anchor, anchorBytes, changes, bytesSinceAnchor) = (time, zipped.Length, 0, 0);
        else { changes++; bytesSinceAnchor += zipped.Length; }
    }

    public void Finish(double seconds)
    {
        writer.BaseStream.Position = 12;
        writer.Write(seconds);
        writer.Flush();
    }

    public void Dispose() { writer.Dispose(); zipped.Dispose(); }
}

/// <summary>Indexes frame offsets once. Forward playback applies only new changes. Seeking restarts at a full frame.</summary>
sealed class LosslessReader : IDisposable
{
    readonly BinaryReader data;
    readonly List<(double Time, long Offset, int Size, int Key)> frames = [];
    readonly byte[] pixels, scratch;
    int current = -1;
    BitmapSource? picture;
    internal int Width { get; }
    internal int Height { get; }
    internal double Length { get; }
    internal double Time => current < 0 ? 0 : frames[current].Time;
    static InvalidDataException Broken() => new(T("The video is damaged."));

    public LosslessReader(string path)
    {
        var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        data = new BinaryReader(file);
        try
        {
            if (file.Length < 32 || data.ReadUInt32() != LosslessWriter.Magic) throw Broken();
            Width = data.ReadInt32();
            Height = data.ReadInt32();
            Length = data.ReadDouble();
            if (!LosslessWriter.Fits(Width, Height) || !(Length > 0 && Length < Film.Longest)) throw Broken();
            int key = -1;
            while (file.Position < file.Length)
            {
                if (file.Length - file.Position < 12 || frames.Count >= 4_000_000) throw Broken();
                double time = data.ReadDouble();
                long size = data.ReadInt32();
                if (size < 0) key = frames.Count;
                size = Math.Abs(size);
                if (key < 0 || size == 0 || size > Width * Height * 4L + 1_000_000 || size > file.Length - file.Position ||
                    !(time >= 0 && time <= Length) || (frames.Count == 0 ? time != 0 : time <= frames[^1].Time)) throw Broken();
                frames.Add((time, file.Position, (int)size, key));
                file.Position += size;
            }
            pixels = new byte[Width * Height * 4];
            scratch = new byte[Width * LosslessWriter.Rows * 4];
        }
        catch { data.Dispose(); throw; }
    }

    public BitmapSource FrameAt(double time)
    {
        int first = 0, end = frames.Count;
        while (first + 1 < end)
        {
            int mid = first + (end - first) / 2;
            if (frames[mid].Time <= time) first = mid; else end = mid;
        }
        if (current == first && picture != null) return picture;
        int anchor = frames[first].Key;
        if (current < anchor || first < current) current = anchor - 1;
        // A damaged frame leaves the picture half changed. The next one then begins at a full frame again.
        try { Advance(first); }
        catch { (current, picture) = (-1, null); throw; }
        picture = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, pixels, Width * 4);
        picture.Freeze();
        return picture;
    }

    void Advance(int first)
    {
        while (current < first)
        {
            var frame = frames[current + 1];
            data.BaseStream.Position = frame.Offset;
            using var bytes = new MemoryStream(data.ReadBytes(frame.Size), writable: false);
            using var z = new ZLibStream(bytes, CompressionMode.Decompress);
            if (frame.Key == current + 1) z.ReadExactly(pixels);
            else
            {
                using var part = new BinaryReader(z, System.Text.Encoding.UTF8, true);
                int minimum = 0;
                while (true)
                {
                    int offset = part.ReadInt32();
                    if (offset == -1) break;
                    int count = part.ReadInt32();
                    if (offset < minimum || count <= 0 || count > scratch.Length || offset > pixels.Length - count ||
                        offset / scratch.Length != (offset + count - 1) / scratch.Length) throw Broken();
                    minimum = (offset / scratch.Length + 1) * scratch.Length;
                    z.ReadExactly(scratch.AsSpan(0, count));
                    for (int i = 0; i < count; i++) pixels[offset + i] ^= scratch[i];
                }
            }
            if (z.ReadByte() != -1) throw Broken();
            current++;
        }
    }

    public void Dispose() => data.Dispose();
}
