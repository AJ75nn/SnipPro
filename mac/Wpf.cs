// The files shared with the Windows app are written for WPF, which macOS does not have.
// These are the WPF types they use, with the same names and the same behaviour, on top of Avalonia.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Av = Avalonia;
using AvMedia = Avalonia.Media;

namespace System.Windows
{
    public record struct Vector(double X, double Y)
    {
        public readonly double LengthSquared => X * X + Y * Y;
        public readonly double Length => Math.Sqrt(LengthSquared);
        public void Normalize() => this /= Length;
        public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);
        public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);
        public static Vector operator -(Vector a) => new(-a.X, -a.Y);
        public static Vector operator *(Vector a, double by) => new(a.X * by, a.Y * by);
        public static Vector operator /(Vector a, double by) => new(a.X / by, a.Y / by);
        public static double operator *(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;
        public static explicit operator Point(Vector v) => new(v.X, v.Y);
        public static double CrossProduct(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
        public static double AngleBetween(Vector a, Vector b) => Math.Atan2(CrossProduct(a, b), a * b) * 180 / Math.PI;
    }

    public record struct Point(double X, double Y)
    {
        public static Point operator +(Point p, Vector v) => new(p.X + v.X, p.Y + v.Y);
        public static Point operator -(Point p, Vector v) => new(p.X - v.X, p.Y - v.Y);
        public static Vector operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
        public static explicit operator Vector(Point p) => new(p.X, p.Y);
        public static implicit operator Av.Point(Point p) => new(p.X, p.Y);
        public static implicit operator Point(Av.Point p) => new(p.X, p.Y);

        public static Point Parse(string? text) => (text ?? "").Split(',') is [var x, var y]
            ? new(double.Parse(x, CultureInfo.InvariantCulture), double.Parse(y, CultureInfo.InvariantCulture)) : throw new FormatException("Not a point");
        public readonly string ToString(IFormatProvider culture) => string.Create(culture, $"{X},{Y}");
        public override readonly string ToString() => ToString(CultureInfo.InvariantCulture);
    }

    public record struct Size(double Width, double Height)
    {
        public static implicit operator Av.Size(Size s) => new(s.Width, s.Height);
        public static implicit operator Size(Av.Size s) => new(s.Width, s.Height);
    }

    public record struct Rect(double X, double Y, double Width, double Height)
    {
        public Rect(Size size) : this(0, 0, size.Width, size.Height) { }
        public Rect(Point at, Size size) : this(at.X, at.Y, size.Width, size.Height) { }
        public Rect(Point a, Point b) : this(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) { }

        /// <summary>Contains nothing, not even a point. A union with it gives the other box.</summary>
        public static Rect Empty { get; } = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        public readonly bool IsEmpty => Width < 0;

        public readonly double Left => X;
        public readonly double Top => Y;
        public readonly double Right => IsEmpty ? double.NegativeInfinity : X + Width;
        public readonly double Bottom => IsEmpty ? double.NegativeInfinity : Y + Height;
        public readonly Point TopLeft => new(Left, Top);
        public readonly Point TopRight => new(Right, Top);
        public readonly Point BottomLeft => new(Left, Bottom);
        public readonly Point BottomRight => new(Right, Bottom);
        public readonly Size Size => new(Width, Height);

        public readonly bool Contains(Point p) => p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;
        public readonly bool Contains(Rect r) => !IsEmpty && !r.IsEmpty && r.Left >= Left && r.Right <= Right && r.Top >= Top && r.Bottom <= Bottom;
        public readonly bool IntersectsWith(Rect r) => !IsEmpty && !r.IsEmpty && r.Left <= Right && r.Right >= Left && r.Top <= Bottom && r.Bottom >= Top;

        public void Union(Rect r) => this = Union(this, r);
        public void Union(Point p) => Union(new Rect(p, p));
        public static Rect Union(Rect a, Rect b) => a.IsEmpty ? b : b.IsEmpty ? a
            : new(new Point(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top)), new Point(Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom)));
        public static Rect Intersect(Rect a, Rect b) => a.IntersectsWith(b)
            ? new(new Point(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top)), new Point(Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom))) : Empty;
        public static Rect Offset(Rect r, Vector by) => r with { X = r.X + by.X, Y = r.Y + by.Y };
        public void Offset(Vector by) => this = Offset(this, by);
        public void Inflate(double x, double y) => this = new(X - x, Y - y, Width + 2 * x, Height + 2 * y);
        public static Rect Inflate(Rect r, double x, double y) { r.Inflate(x, y); return r; }

        public static implicit operator Av.Rect(Rect r) => new(r.X, r.Y, r.Width, r.Height);
        public static implicit operator Rect(Av.Rect r) => new(r.X, r.Y, r.Width, r.Height);
    }

    public record struct Int32Rect(int X, int Y, int Width, int Height)
    {
        public static Int32Rect Empty => default;
        public readonly bool IsEmpty => this == Empty;
    }

    public static class FontStyles { public const AvMedia.FontStyle Normal = AvMedia.FontStyle.Normal, Italic = AvMedia.FontStyle.Italic; }
    public static class FontWeights { public const AvMedia.FontWeight Normal = AvMedia.FontWeight.Normal, SemiBold = AvMedia.FontWeight.SemiBold, Bold = AvMedia.FontWeight.Bold; }
    public static class FontStretches { public const AvMedia.FontStretch Normal = AvMedia.FontStretch.Normal; }
    public static class TextDecorations { public static AvMedia.TextDecorationCollection Underline => AvMedia.TextDecorations.Underline; }
}

namespace System.Windows.Controls { }

namespace System.Windows.Input
{
    public static class Cursors
    {
        static Av.Input.Cursor Of(Av.Input.StandardCursorType type) => new(type);
        public static readonly Av.Input.Cursor Arrow = Of(Av.Input.StandardCursorType.Arrow), Cross = Of(Av.Input.StandardCursorType.Cross), Hand = Of(Av.Input.StandardCursorType.Hand),
            IBeam = Of(Av.Input.StandardCursorType.Ibeam), SizeAll = Of(Av.Input.StandardCursorType.SizeAll), SizeNS = Of(Av.Input.StandardCursorType.SizeNorthSouth), SizeWE = Of(Av.Input.StandardCursorType.SizeWestEast),
            SizeNWSE = Of(Av.Input.StandardCursorType.TopLeftCorner), SizeNESW = Of(Av.Input.StandardCursorType.TopRightCorner);
    }
}

namespace System.Windows.Media
{
    public record struct Color(byte A, byte R, byte G, byte B)
    {
        public static Color FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b);
        public static Color FromRgb(byte r, byte g, byte b) => new(255, r, g, b);
        /// <summary>The form that project files hold.</summary>
        public override readonly string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
        public static implicit operator Av.Media.Color(Color c) => new(c.A, c.R, c.G, c.B);
    }

    public static class Colors
    {
        public static Color Transparent => new(0, 255, 255, 255);
        public static Color Black => Color.FromRgb(0, 0, 0);
        public static Color White => Color.FromRgb(255, 255, 255);
        public static Color Red => Color.FromRgb(255, 0, 0);
        public static Color Green => Color.FromRgb(0, 128, 0);
        public static Color Blue => Color.FromRgb(0, 0, 255);
        public static Color Yellow => Color.FromRgb(255, 255, 0);
    }

    static class ColorConverter
    {
        public static object ConvertFromString(string text) => AvMedia.Color.Parse(text) is var c ? Color.FromArgb(c.A, c.R, c.G, c.B) : default;
    }

    public class Brush(Color color) { internal readonly AvMedia.IBrush Native = new AvMedia.Immutable.ImmutableSolidColorBrush(color); }
    public sealed class SolidColorBrush(Color color) : Brush(color);
    public static class Brushes { public static readonly Brush Black = new(Colors.Black), White = new(Colors.White); }

    public sealed record DashStyle(double[] Dashes, double Offset);

    /// <summary>Avalonia has one cap for both ends, so the one at the start is used. The only pen where they differ is an arrow's, whose head covers its end.</summary>
    public sealed class Pen(Brush? brush, double thickness)
    {
        public double Thickness => thickness;
        public AvMedia.PenLineCap StartLineCap, EndLineCap, DashCap;
        public AvMedia.PenLineJoin LineJoin = AvMedia.PenLineJoin.Miter;
        public DashStyle? DashStyle;
        // Skia takes a line of one pixel or less for a hairline and blurs it over two.
        internal AvMedia.IPen Native => new AvMedia.Pen(brush?.Native, thickness == 1 ? 1.001 : thickness, DashStyle is { } d ? new AvMedia.DashStyle(d.Dashes, d.Offset) : null, StartLineCap, LineJoin);
    }

    // ---- Transforms --------------------------------------------------------------------------------------------

    public class Transform(Av.Matrix value)
    {
        internal readonly Av.Matrix Value = value;
        public static Transform Identity { get; } = new(Av.Matrix.Identity);
        public Rect TransformBounds(Rect r) => ((Av.Rect)r).TransformToAABB(Value);
    }
    public sealed class MatrixTransform(Av.Matrix value) : Transform(value)
    {
        public MatrixTransform(double m11, double m12, double m21, double m22, double x, double y) : this(new Av.Matrix(m11, m12, m21, m22, x, y)) { }
    }
    public sealed class TranslateTransform(double x, double y) : Transform(Av.Matrix.CreateTranslation(x, y));
    public sealed class ScaleTransform(double x, double y) : Transform(Av.Matrix.CreateScale(x, y));
    public sealed class RotateTransform(double degrees, double x = 0, double y = 0)
        : Transform(Av.Matrix.CreateTranslation(-x, -y) * Av.Matrix.CreateRotation(degrees * Math.PI / 180) * Av.Matrix.CreateTranslation(x, y));

    // ---- Geometry ----------------------------------------------------------------------------------------------

    public enum FillRule { EvenOdd, Nonzero }

    public class Geometry(AvMedia.Geometry native)
    {
        internal readonly AvMedia.Geometry Native = native;
        public Transform Transform { set => Native.Transform = new AvMedia.MatrixTransform(value.Value); }
        public Rect Bounds => Native.Bounds;
        public static Geometry Parse(string data) => new(AvMedia.Geometry.Parse(data));
        public Geometry Clone() => new(Native.Clone());
        public bool FillContains(Point p) => Native.FillContains(p);
        public bool StrokeContains(Pen pen, Point p) => Native.StrokeContains(new AvMedia.Pen(AvMedia.Brushes.Black, pen.Thickness), p);
    }
    public sealed class LineGeometry(Point a, Point b) : Geometry(new AvMedia.LineGeometry(a, b));
    public sealed class RectangleGeometry(Rect r, double radiusX = 0, double radiusY = 0) : Geometry(new AvMedia.RectangleGeometry(r, radiusX, radiusY));
    public sealed class EllipseGeometry(Rect r) : Geometry(new AvMedia.EllipseGeometry(r));
    public sealed class CombinedGeometry(AvMedia.GeometryCombineMode mode, Geometry a, Geometry b) : Geometry(new AvMedia.CombinedGeometry(mode, a.Native, b.Native));

    public sealed class GeometryGroup() : Geometry(new AvMedia.GeometryGroup())
    {
        public FillRule FillRule { set => ((AvMedia.GeometryGroup)Native).FillRule = value.Native; }
        public GeometryChildren Children { get => new((AvMedia.GeometryGroup)Native); set { foreach (var g in value) Children.Add(g); } }
    }
    public sealed class GeometryChildren(AvMedia.GeometryGroup group) : IEnumerable<Geometry>
    {
        /// <summary>For a list written out in full, whose pieces are then added to a group.</summary>
        public GeometryChildren() : this(new AvMedia.GeometryGroup()) { }
        public void Add(Geometry g) => group.Children.Add(g.Native);
        public IEnumerator<Geometry> GetEnumerator() => group.Children.Select(g => new Geometry(g)).GetEnumerator();
        Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public abstract record PathSegment;
    public sealed record QuadraticBezierSegment(Point Control, Point End, bool Stroked) : PathSegment;
    public sealed record PolyLineSegment(IEnumerable<Point> Points, bool Stroked) : PathSegment;
    public sealed record PathFigure(Point Start, IEnumerable<PathSegment> Segments, bool Closed);
    public sealed class PathGeometry(IEnumerable<PathFigure> figures) : Geometry(Build(figures))
    {
        static AvMedia.Geometry Build(IEnumerable<PathFigure> figures)
        {
            var path = new StreamGeometry();
            using var c = path.Open();
            foreach (var figure in figures)
            {
                c.BeginFigure(figure.Start, true, figure.Closed);
                foreach (var segment in figure.Segments)
                    if (segment is QuadraticBezierSegment q) c.QuadraticBezierTo(q.Control, q.End, true, true);
                    else if (segment is PolyLineSegment p) c.PolyLineTo([.. p.Points], true, true);
            }
            return path.Native;
        }
    }

    public sealed class StreamGeometry() : Geometry(new AvMedia.StreamGeometry())
    {
        public FillRule FillRule { private get; init; }
        public StreamGeometryContext Open() => new(((AvMedia.StreamGeometry)Native).Open(), FillRule);
    }
    /// <summary>WPF says at the start of a figure whether it is closed, Avalonia at the end.</summary>
    public sealed class StreamGeometryContext : IDisposable
    {
        readonly AvMedia.StreamGeometryContext to;
        bool? closed;
        internal StreamGeometryContext(AvMedia.StreamGeometryContext to, FillRule rule) => (this.to = to).SetFillRule(rule.Native);

        public void BeginFigure(Point start, bool filled, bool closed)
        {
            End();
            to.BeginFigure(start, filled);
            this.closed = closed;
        }
        public void LineTo(Point p, bool stroked, bool smooth) => to.LineTo(p);
        public void PolyLineTo(IList<Point> points, bool stroked, bool smooth) { foreach (var p in points) to.LineTo(p); }
        public void QuadraticBezierTo(Point control, Point end, bool stroked, bool smooth) => to.QuadraticBezierTo(control, end);
        void End() { if (closed is { } c) to.EndFigure(c); }
        public void Dispose() { End(); to.Dispose(); }
    }
    static class FillRules { extension(FillRule rule) { public AvMedia.FillRule Native => rule == FillRule.Nonzero ? AvMedia.FillRule.NonZero : AvMedia.FillRule.EvenOdd; } }

    // ---- Text --------------------------------------------------------------------------------------------------

    /// <summary>"Segoe UI" stands for the font of the system. Macs do not have it, but pictures from Windows name it and a Mac's font means nothing there.</summary>
    public sealed class FontFamily(string name) { internal readonly AvMedia.FontFamily Native = name == "Segoe UI" ? AvMedia.FontFamily.Default : new(name); }

    public sealed class Typeface(FontFamily family, AvMedia.FontStyle style, AvMedia.FontWeight weight, AvMedia.FontStretch stretch)
    {
        internal readonly AvMedia.Typeface Native = new(family.Native, style, weight, stretch);
    }

    public sealed class FormattedText(string text, CultureInfo culture, AvMedia.FlowDirection flow, Typeface font, double size, Brush ink, double pixelsPerDip)
    {
        internal readonly AvMedia.FormattedText Native = new(text, culture, flow, font.Native, size, ink.Native);
        bool wraps;
        public double Width => Native.Width;
        public double WidthIncludingTrailingWhitespace => Native.WidthIncludingTrailingWhitespace;
        public double Height => Native.Height;
        public double MaxTextWidth { set { Native.MaxTextWidth = value; wraps = true; } }
        /// <summary>The width of the longest word.</summary>
        public double MinWidth => Regex.Split(text, @"\s+").Max(word => new FormattedText(word, culture, flow, font, size, ink, pixelsPerDip).Width);
        public void SetTextDecorations(AvMedia.TextDecorationCollection lines) => Native.SetTextDecorations(lines);
        /// <summary>Where Avalonia has to start. In WPF a right-to-left text without a set width goes left from its origin.</summary>
        internal Point From(Point origin) => flow == AvMedia.FlowDirection.RightToLeft && !wraps ? origin - new Vector(WidthIncludingTrailingWhitespace, 0) : origin;
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------

    public enum BitmapScalingMode { NearestNeighbor, HighQuality }
    public static class RenderOptions
    {
        public static void SetBitmapScalingMode(DrawingVisual to, BitmapScalingMode mode) => to.Scaling = mode;
        public static void SetBitmapScalingMode(DrawingGroup to, BitmapScalingMode mode) => to.Scaling = mode;
    }

    /// <summary>Something drawn that can be drawn again.</summary>
    public class DrawingGroup
    {
        internal BitmapScalingMode Scaling;
        readonly List<Action<AvMedia.DrawingContext, Stack<IDisposable>>> tape = [];
        public DrawingContext Open() => new(tape);
        internal void Draw(AvMedia.DrawingContext to)
        {
            using var _ = to.PushRenderOptions(new() { BitmapInterpolationMode = Scaling == BitmapScalingMode.HighQuality ? AvMedia.Imaging.BitmapInterpolationMode.HighQuality : AvMedia.Imaging.BitmapInterpolationMode.None });
            using var dc = new DrawingContext(to);
            foreach (var step in tape) dc.Do(step);
        }
    }
    public sealed class DrawingVisual : DrawingGroup { public DrawingContext RenderOpen() => Open(); }

    /// <summary>Draws on an Avalonia context, or keeps what is drawn for later.</summary>
    public sealed class DrawingContext : IDisposable
    {
        readonly AvMedia.DrawingContext? to;
        readonly List<Action<AvMedia.DrawingContext, Stack<IDisposable>>>? tape;
        readonly Stack<IDisposable> pushed = new();

        public DrawingContext(AvMedia.DrawingContext to) => this.to = to;
        internal DrawingContext(List<Action<AvMedia.DrawingContext, Stack<IDisposable>>> tape) => this.tape = tape;

        internal void Do(Action<AvMedia.DrawingContext, Stack<IDisposable>> step)
        {
            if (tape != null) tape.Add(step); else step(to!, pushed);
        }

        public void DrawImage(BitmapSource image, Rect r) => Do((to, _) => to.DrawImage(image.Native, r));
        public void DrawRectangle(Brush? fill, Pen? pen, Rect r) => DrawRoundedRectangle(fill, pen, r, 0, 0);
        public void DrawRoundedRectangle(Brush? fill, Pen? pen, Rect r, double x, double y) => Do((to, _) => to.DrawRectangle(fill?.Native, pen?.Native, r, x, y));
        public void DrawEllipse(Brush? fill, Pen? pen, Point centre, double x, double y) => Do((to, _) => to.DrawEllipse(fill?.Native, pen?.Native, centre, x, y));
        public void DrawLine(Pen pen, Point a, Point b) => Do((to, _) => to.DrawLine(pen.Native, a, b));
        public void DrawGeometry(Brush? fill, Pen? pen, Geometry g) => Do((to, _) => to.DrawGeometry(fill?.Native, pen?.Native, g.Native));
        public void DrawText(FormattedText text, Point at) => Do((to, _) => to.DrawText(text.Native, text.From(at)));
        public void DrawDrawing(DrawingGroup drawing) => Do((to, _) => drawing.Draw(to));

        public void PushClip(Geometry g) => Do((to, s) => s.Push(to.PushGeometryClip(g.Native)));
        public void PushTransform(Transform t) => Do((to, s) => s.Push(to.PushTransform(t.Value)));
        /// <summary>For all that follows as a whole, so that what overlaps in it does not show through.</summary>
        public void PushOpacity(double opacity) => Do((to, s) =>
        {
            var whole = to.PushRenderOptions(new() { RequiresFullOpacityHandling = true });
            var faded = to.PushOpacity(opacity);
            s.Push(new Both(faded, whole));
        });
        sealed record Both(IDisposable First, IDisposable Second) : IDisposable { public void Dispose() { First.Dispose(); Second.Dispose(); } }

        public void Pop() => Do((_, s) => s.Pop().Dispose());
        public void Dispose() { while (pushed.TryPop(out var state)) state.Dispose(); }
    }
}
