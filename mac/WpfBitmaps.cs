// The WPF bitmap types that the files shared with the Windows app use. See Wpf.cs.
using System.Runtime.InteropServices;
using Avalonia.Platform;
using SkiaSharp;
using Av = Avalonia;
using AvImaging = Avalonia.Media.Imaging;

namespace System.IO
{
    public sealed class FileFormatException(string message) : FormatException(message);
}

namespace System.Windows.Media
{
    /// <summary>Every bitmap here is premultiplied BGRA. The other names only say what a file is going to hold.</summary>
    public enum PixelFormat { Pbgra32, Bgr24 }
    public static class PixelFormats { public const PixelFormat Pbgra32 = PixelFormat.Pbgra32, Bgr24 = PixelFormat.Bgr24; }
}

namespace System.Windows.Media.Imaging
{
    public class BitmapSource
    {
        readonly Lazy<AvImaging.Bitmap> native;
        long pressure;

        /// <exception cref="FileFormatException">The size can't be counted in 32 bits. Skia trusts the size it is told, so it would write past the end of a buffer.</exception>
        internal BitmapSource(int width, int height, Func<AvImaging.Bitmap> make)
        {
            if (width <= 0 || height <= 0 || width > int.MaxValue / 4 || (long)width * height > Array.MaxLength) throw new FileFormatException($"{width} × {height}");
            (PixelWidth, PixelHeight) = (width, height);
            native = new(() =>
            {
                var bitmap = make();
                // The pixels lie outside of what .NET counts, so it would see no reason to collect old ones.
                GC.AddMemoryPressure(pressure = 4L * width * height);
                return bitmap;
            });
        }
        ~BitmapSource() { if (pressure > 0) GC.RemoveMemoryPressure(pressure); }

        internal AvImaging.Bitmap Native => native.Value;
        protected bool HasNative => native.IsValueCreated;
        public int PixelWidth { get; }
        public int PixelHeight { get; }
        public double DpiX => 96;
        public PixelFormat Format => PixelFormat.Pbgra32;
        public void Freeze() { }

        public static BitmapSource Create(int width, int height, double dpiX, double dpiY, PixelFormat format, object? palette, int[] pixels, int stride) => new(width, height, () => ToNative(pixels, width, height));

        internal static AvImaging.Bitmap ToNative(int[] pixels, int width, int height)
        {
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { return new(Av.Platform.PixelFormat.Bgra8888, AlphaFormat.Premul, pin.AddrOfPinnedObject(), new(width, height), new(96, 96), width * 4); }
            finally { pin.Free(); }
        }

        public virtual void CopyPixels(int[] pixels, int stride, int offset)
        {
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            // Avalonia draws in the byte order the system likes best. This puts it right if that is another one.
            try { Native.CopyPixels(new Buffer(pin.AddrOfPinnedObject(), new(PixelWidth, PixelHeight))); }
            finally { pin.Free(); }
        }

        sealed record Buffer(IntPtr Address, Av.PixelSize Size) : ILockedFramebuffer
        {
            public int RowBytes => Size.Width * 4;
            public Av.Vector Dpi => new(96, 96);
            public Av.Platform.PixelFormat Format => Av.Platform.PixelFormat.Bgra8888;
            public AlphaFormat AlphaFormat => AlphaFormat.Premul;
            public void Dispose() { }
        }

        private protected static int[] PixelsOf(BitmapSource source)
        {
            var pixels = new int[source.PixelWidth * source.PixelHeight];
            source.CopyPixels(pixels, source.PixelWidth * 4, 0);
            return pixels;
        }
    }

#pragma warning disable CS9113 // WPF asks for more than is needed here.
    sealed class FormatConvertedBitmap(BitmapSource source, PixelFormat format, object? palette, double threshold) : BitmapSource(source.PixelWidth, source.PixelHeight, () => source.Native);
#pragma warning restore CS9113

    sealed class RenderTargetBitmap : BitmapSource
    {
        public RenderTargetBitmap(int width, int height, double dpiX, double dpiY, PixelFormat format) : base(width, height, () => new AvImaging.RenderTargetBitmap(new(width, height), new(96, 96))) { }
        public void Render(DrawingVisual visual)
        {
            using var to = ((AvImaging.RenderTargetBitmap)Native).CreateDrawingContext();
            visual.Draw(to);
        }
    }

    sealed class CroppedBitmap(BitmapSource source, Int32Rect r) : BitmapSource(r.Width, r.Height, () =>
    {
        var (from, to) = (PixelsOf(source), new int[r.Width * r.Height]);
        for (int y = 0; y < r.Height; y++) Array.Copy(from, (r.Y + y) * source.PixelWidth + r.X, to, y * r.Width, r.Width);
        return ToNative(to, r.Width, r.Height);
    });

    /// <summary>Quarter turns and flips, pixel for pixel.</summary>
    sealed class TransformedBitmap : BitmapSource
    {
        public TransformedBitmap(BitmapSource source, Transform by) : this(source, (int)Math.Round(by.Value.M11), (int)Math.Round(by.Value.M12), (int)Math.Round(by.Value.M21), (int)Math.Round(by.Value.M22)) { }
        TransformedBitmap(BitmapSource source, int a, int b, int c, int d) : base(a == 0 ? source.PixelHeight : source.PixelWidth, a == 0 ? source.PixelWidth : source.PixelHeight, () =>
        {
            var (from, w, h) = (PixelsOf(source), source.PixelWidth, source.PixelHeight);
            var (to, width, height) = (new int[from.Length], a == 0 ? h : w, a == 0 ? w : h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    to[(x * b + y * d + (b + d < 0 ? height - 1 : 0)) * width + x * a + y * c + (a + c < 0 ? width - 1 : 0)] = from[y * w + x];
            return ToNative(to, width, height);
        }) { }
    }

    /// <summary>Pixels that can be painted on.</summary>
    sealed class WriteableBitmap : BitmapSource
    {
        readonly int[] pixels;
        public WriteableBitmap(BitmapSource source) : this(PixelsOf(source), source.PixelWidth, source.PixelHeight) { }
        WriteableBitmap(int[] pixels, int width, int height) : base(width, height, () =>
        {
            var bitmap = new AvImaging.WriteableBitmap(new(width,height),new(96,96),Av.Platform.PixelFormat.Bgra8888,AlphaFormat.Premul);
            Update(bitmap,pixels,width,new(0,0,width,height));
            return bitmap;
        }) => this.pixels = pixels;

        // After the first render, upload only the touched rows of each stroke.
        static void Update(AvImaging.WriteableBitmap target, int[] source, int width, Int32Rect r)
        {
            using var frame = target.Lock();
            for (int y = r.Y; y < r.Y + r.Height; y++)
                Marshal.Copy(source,y*width+r.X,frame.Address + y*frame.RowBytes + r.X*4,r.Width);
        }

        public override void CopyPixels(int[] to, int stride, int offset) => pixels.CopyTo(to, 0);
        public void CopyPixels(Int32Rect r, int[] to, int stride, int offset) { for (int y = 0; y < r.Height; y++) Array.Copy(pixels, (r.Y + y) * PixelWidth + r.X, to, y * r.Width, r.Width); }
        public void WritePixels(Int32Rect r, int[] from, int stride, int offset)
        {
            if (r.X < 0 || r.Y < 0 || r.Width < 0 || r.Height < 0 || r.X > PixelWidth-r.Width || r.Y > PixelHeight-r.Height)
                throw new ArgumentOutOfRangeException(nameof(r));
            for (int y = 0; y < r.Height; y++) Array.Copy(from, offset + y * (stride/4), pixels, (r.Y + y) * PixelWidth + r.X, r.Width);
            if (HasNative) Update((AvImaging.WriteableBitmap)Native,pixels,PixelWidth,r);
        }
    }

    // ---- Files -------------------------------------------------------------------------------------------------

    enum BitmapCreateOptions { None, PreservePixelFormat, DelayCreation }
    enum BitmapCacheOption { None, OnLoad }

    sealed record BitmapMetadata(ushort Orientation) { public object GetQuery(string which) => Orientation; }

    sealed class BitmapFrame : BitmapSource
    {
        public BitmapMetadata Metadata { get; } = new(1);
        BitmapFrame(int width, int height, Func<AvImaging.Bitmap> make, ushort orientation = 1) : base(width, height, make) => Metadata = new(orientation);

        public static BitmapFrame Create(BitmapSource source) => new(source.PixelWidth, source.PixelHeight, () => source.Native);
        /// <exception cref="FileFormatException">Not a picture, or damaged.</exception>
        public static BitmapFrame Create(Stream file, BitmapCreateOptions options, BitmapCacheOption cache)
        {
            using var data = SKData.Create(file);
            var codec = SKCodec.Create(data) ?? throw new FileFormatException("Not a picture");
            var frame = new BitmapFrame(codec.Info.Width, codec.Info.Height, () => Decode(codec), (ushort)codec.EncodedOrigin);
            // Only the size is wanted when creation is delayed. The pixels could need more memory than there is.
            if (options != BitmapCreateOptions.DelayCreation) _ = frame.Native;
            return frame;
        }

        /// <summary>Screenshots of a Mac are in the colours of its screen. Everything here is sRGB, as on Windows.</summary>
        static AvImaging.Bitmap Decode(SKCodec codec)
        {
            using var _ = codec;
            using var srgb = SKColorSpace.CreateSrgb();
            var pixels = new int[codec.Info.Width * codec.Info.Height];
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            SKCodecResult result;
            try { result = codec.GetPixels(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, srgb), pin.AddrOfPinnedObject()); }
            finally { pin.Free(); }
            return result is SKCodecResult.Success or SKCodecResult.IncompleteInput ? ToNative(pixels, codec.Info.Width, codec.Info.Height) : throw new FileFormatException("Damaged picture");
        }
    }

    static class BitmapDecoder
    {
        public static (BitmapFrame[] Frames, int Count) Create(Stream file, BitmapCreateOptions options, BitmapCacheOption cache) => ([BitmapFrame.Create(file, options, cache)], 1);
    }

    abstract class BitmapEncoder(SKEncodedImageFormat? format)
    {
        public List<BitmapFrame> Frames { get; } = [];
        public int QualityLevel { private get; init; } = 100;

        /// <exception cref="NotSupportedException">There is no encoder for this kind of file.</exception>
        public void Save(Stream to)
        {
            if (format == null) throw new NotSupportedException("PNG, JPEG or .snippro");
            var frame = Frames[0];
            var pixels = new int[frame.PixelWidth * frame.PixelHeight];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                using var image = SKImage.FromPixels(new SKImageInfo(frame.PixelWidth, frame.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul), pin.AddrOfPinnedObject());
                using var data = image.Encode(format.Value, QualityLevel) ?? throw new NotSupportedException(format.ToString());
                data.SaveTo(to);
            }
            finally { pin.Free(); }
        }
    }
    sealed class PngBitmapEncoder() : BitmapEncoder(SKEncodedImageFormat.Png);
    sealed class JpegBitmapEncoder() : BitmapEncoder(SKEncodedImageFormat.Jpeg);
    sealed class BmpBitmapEncoder() : BitmapEncoder(null);
    sealed class GifBitmapEncoder() : BitmapEncoder(null);
    sealed class TiffBitmapEncoder() : BitmapEncoder(null);
}
