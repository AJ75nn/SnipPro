using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>Pixel helpers. Every bitmap in the app is frozen, 96 dpi and premultiplied BGRA, so 1 unit is always 1 pixel.</summary>
static class Imaging
{
    public static BitmapSource Normalize(BitmapSource source)
    {
        if (source.Format != PixelFormats.Pbgra32) source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        return FromPixels(Pixels(source), source.PixelWidth, source.PixelHeight);
    }

    public static int[] Pixels(BitmapSource source)
    {
        var pixels = new int[source.PixelWidth * source.PixelHeight];
        source.CopyPixels(pixels, source.PixelWidth * 4, 0);
        return pixels;
    }

    public static BitmapSource FromPixels(int[] pixels, int width, int height)
    {
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bmp.Freeze();
        return bmp;
    }

    public static int Premultiplied(Color c) =>
        c.A << 24 | (c.R * c.A + 127) / 255 << 16 | (c.G * c.A + 127) / 255 << 8 | (c.B * c.A + 127) / 255;

    public static BitmapSource Render(int width, int height, Action<DrawingContext> draw, bool smooth = false)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, smooth ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// Draws a picture with a scaling of its own, such as one turned by an odd angle, where the sharp pixels wanted everywhere else would give jagged edges.
    /// </summary>
    public static void DrawScaled(DrawingContext dc, BitmapSource image, Rect box, BitmapScalingMode mode)
    {
        var drawing = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(drawing, mode);
        using (var inner = drawing.Open()) inner.DrawImage(image, box);
        dc.DrawDrawing(drawing);
    }

    public static BitmapSource Crop(BitmapSource source, Int32Rect r) => Normalize(new CroppedBitmap(source, r));

    public static BitmapSource Transform(BitmapSource source, Transform transform) => Normalize(new TransformedBitmap(source, transform));

    public static BitmapSource Scale(BitmapSource source, int width, int height) =>
        Render(width, height, dc => dc.DrawImage(source, new Rect(0, 0, width, height)), smooth: true);

    /// <summary>Puts the picture on white, for formats and programs that have no transparency.</summary>
    public static BitmapSource OnWhite(BitmapSource source) => Render(source.PixelWidth, source.PixelHeight, dc =>
    {
        var all = new Rect(0, 0, source.PixelWidth, source.PixelHeight);
        dc.DrawRectangle(Brushes.White, null, all);
        dc.DrawImage(source, all);
    });

    public static BitmapSource Load(string path)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        // Phone photos are stored sideways with a tag saying how to turn them.
        int angle = 0;
        try { angle = (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort tag ? tag switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0; }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException or IOException) { }
        return angle == 0 ? Normalize(frame) : Transform(frame, new RotateTransform(angle));
    }

    public static void Save(BitmapSource image, string path)
    {
        BitmapEncoder encoder = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 92 },
            ".bmp" => new BmpBitmapEncoder(),
            ".gif" => new GifBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        bool keepsAlpha = encoder is PngBitmapEncoder or TiffBitmapEncoder;
        encoder.Frames.Add(BitmapFrame.Create(keepsAlpha ? image : new FormatConvertedBitmap(OnWhite(image), PixelFormats.Bgr24, null, 0)));
        // Encode in memory first: a failed encode must not leave the user's existing file truncated.
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        WriteFile(path, buffer.ToArray());
    }

    /// <summary>Writes a file. An old one is only replaced once the new one is complete, so a full disk or a crash can't leave the user with neither.</summary>
    public static void WriteFile(string path, byte[] bytes)
    {
        if (!File.Exists(path)) { File.WriteAllBytes(path, bytes); return; }
        // The file a link stands for is the one to replace, not the link.
        path = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path);
        // Fails right here when the old file is write-protected or in use.
        File.Open(path, FileMode.Open, FileAccess.Write, FileShare.Read).Dispose();
        string fresh = Path.Combine(Path.GetDirectoryName(path)!, "SnipPro " + Path.GetRandomFileName());
        try
        {
            using var file = File.Create(fresh);
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A folder where files may be changed but not added.
            File.WriteAllBytes(path, bytes);
            return;
        }
        catch (IOException)
        {
            Drop();
            throw;
        }
        try { File.Replace(fresh, path, null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Some network drives and programs that have the old file open don't allow the swap. Should this fail too, the new file stays as the only whole one.
            File.WriteAllBytes(path, bytes);
            Drop();
        }
        // A virus scanner may still hold it. That says nothing about whether the picture was saved.
        void Drop()
        {
            try { File.Delete(fresh); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The connected area of similar colour around a point.</summary>
    public static bool[] Region(int[] pixels, int width, int x, int y, int tolerance = 24)
    {
        int target = pixels[y * width + x];
        var region = new bool[pixels.Length];
        bool Open(int i) => !region[i] && Near(pixels[i], target, tolerance);
        var stack = new Stack<int>([y * width + x]);
        while (stack.TryPop(out int at))
        {
            if (!Open(at)) continue;
            int row = at / width * width, left = at, right = at;
            while (left > row && Open(left - 1)) left--;
            while (right < row + width - 1 && Open(right + 1)) right++;
            for (int i = left; i <= right; i++) region[i] = true;
            foreach (int other in (ReadOnlySpan<int>)[-width, width])
            {
                if (row + other < 0 || row + other >= pixels.Length) continue;
                for (int i = left + other; i <= right + other; i++)
                    // Queue one pixel per run; the run is widened when it is popped.
                    if (Open(i) && (i == left + other || !Open(i - 1))) stack.Push(i);
            }
        }
        return region;
    }

    /// <summary>Whether an area reaches the edge of the picture, so nothing closes it in.</summary>
    public static bool TouchesEdge(bool[] region, int width)
    {
        int height = region.Length / width;
        for (int x = 0; x < width; x++) if (region[x] || region[(height - 1) * width + x]) return true;
        for (int y = 0; y < height; y++) if (region[y * width] || region[y * width + width - 1]) return true;
        return false;
    }

    /// <summary>Cuts away the empty border. Null when the whole picture is empty.</summary>
    public static (BitmapSource Image, Point At)? Trim(BitmapSource image)
    {
        var pixels = Pixels(image);
        int w = image.PixelWidth, left = w, top = int.MaxValue, right = -1, bottom = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == 0) continue;
            int x = i % w, y = i / w;
            left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = y;
        }
        return right < 0 ? null : (Crop(image, new Int32Rect(left, top, right - left + 1, bottom - top + 1)), new Point(left, top));
    }

    static bool Near(int a, int b, int tolerance)
    {
        for (int shift = 0; shift < 32; shift += 8)
            if (Math.Abs((a >> shift & 255) - (b >> shift & 255)) > tolerance) return false;
        return true;
    }

    /// <summary>Source-over blend of two premultiplied pixels.</summary>
    static int Over(int top, int under)
    {
        int rest = 255 - (top >>> 24);
        return rest == 0 ? top : top + Mix(under, 0, 1 - rest / 255.0);
    }

    /// <summary>Moves a pixel towards another one: 0 keeps it, 1 replaces it.</summary>
    static int Mix(int from, int to, double amount)
    {
        int result = 0;
        for (int shift = 0; shift < 32; shift += 8)
            result |= (int)((from >>> shift & 255) * (1 - amount) + (to >>> shift & 255) * amount + 0.5) << shift;
        return result;
    }

    /// <summary>Rubs a round eraser along a line, leaving <paramref name="under"/> behind (0 is transparent).</summary>
    public static void Erase(WriteableBitmap bmp, Point a, Point b, double size, int under)
    {
        double radius = size / 2;
        var line = b - a;
        Touch(bmp, a, b, radius + 1, (x, y, pixel) =>
        {
            var p = new Point(x + 0.5, y + 0.5);
            double along = line.LengthSquared > 0 ? Math.Clamp((p - a) * line / line.LengthSquared, 0, 1) : 0;
            double cover = Math.Clamp(radius + 0.5 - (p - (a + line * along)).Length, 0, 1);
            return cover <= 0 ? pixel : Mix(pixel, under, cover);
        });
    }

    internal static double SprayRadius(double size) => Math.Max(4, size);

    /// <summary>Scatters airbrush dots inside a circle.</summary>
    public static void Spray(WriteableBitmap bmp, Point at, double size, Color color, double opacity)
    {
        double radius = SprayRadius(size);
        int ink = Premultiplied(Color.FromArgb((byte)(opacity * 255), color.R, color.G, color.B));
        var hits = new HashSet<(int, int)>();
        for (int i = 0; i < 6 + radius; i++)
        {
            double angle = Random.Shared.NextDouble() * Math.Tau, r = radius * Math.Sqrt(Random.Shared.NextDouble());
            hits.Add(((int)(at.X + Math.Cos(angle) * r), (int)(at.Y + Math.Sin(angle) * r)));
        }
        Touch(bmp, at, at, radius + 1, (x, y, pixel) => hits.Contains((x, y)) ? Over(ink, pixel) : pixel);
    }

    /// <summary>Rewrites the pixels around a segment.</summary>
    static void Touch(WriteableBitmap bmp, Point a, Point b, double reach, Func<int, int, int, int> change)
    {
        var area = new Rect(a, b);
        area.Inflate(reach, reach);
        var r = Box.ToPixels(area, bmp.PixelWidth, bmp.PixelHeight);
        if (r.IsEmpty) return;
        var pixels = new int[r.Width * r.Height];
        bmp.CopyPixels(r, pixels, r.Width * 4, 0);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = change(r.X + i % r.Width, r.Y + i / r.Width, pixels[i]);
        bmp.WritePixels(r, pixels, r.Width * 4, 0);
    }
}
