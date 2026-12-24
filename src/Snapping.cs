using System.Windows;

namespace SnipPro;

/// <summary>What the ruler menu switches on.</summary>
[Flags]
enum Aids { None = 0, Rulers = 1, Guides = 2, SnapToObjects = 4, SnapToGuides = 8, SnapToPicture = 16, All = 31 }

/// <summary>Sides and middles that elements can be lined up by.</summary>
enum Side { Left, Center, Right, Top, Middle, Bottom }

/// <summary>A line shown while something snaps. Gap lines mark equal spaces.</summary>
readonly record struct SnapLine(Point From, Point To, bool Gap = false);

/// <summary>
/// Pulls edges and middles to those of other objects, to guides and to the picture's own edges, and boxes to places that leave equal spaces.
/// Everything ends up on whole pixels, because pictures between two pixels would be blurred.
/// </summary>
sealed class Snapper(IReadOnlyList<Rect> objects, double[] xs, double[] ys, Size picture, double reach)
{
    readonly Axis x = new(objects, xs, picture.Height, reach);
    // The vertical direction is the horizontal one with everything flipped over the diagonal.
    readonly Axis y = new([.. objects.Select(Flip)], ys, picture.Width, reach);

    static Rect Flip(Rect r) => new(r.Y, r.X, r.Height, r.Width);
    static Point Flip(Point p) => new(p.Y, p.X);
    static SnapLine Flip(SnapLine l) => l with { From = Flip(l.From), To = Flip(l.To) };

    static double[] Stops(Rect r) => [r.Left, r.Left + r.Width / 2, r.Right];

    /// <summary>How far to shift a box that is moved.</summary>
    public (Vector By, List<SnapLine> Lines) Move(Rect box, bool sideways = true, bool upright = true)
    {
        var flipped = Flip(box);
        var by = new Vector(sideways ? x.Nearest(box.Left, Stops(box), x.Even(box).Select(e => e.Left)) ?? 0 : 0, upright ? y.Nearest(box.Top, Stops(flipped), y.Even(flipped).Select(e => e.Left)) ?? 0 : 0);
        box.Offset(by);
        flipped = Flip(box);
        return (by, [.. x.Lines(box, Stops(box), true), .. y.Lines(flipped, Stops(flipped), true).Select(Flip)]);
    }

    /// <summary>How far to shift a single point.</summary>
    public (Vector By, List<SnapLine> Lines) Pull(Point p)
    {
        var by = new Vector(x.Nearest(p.X, [p.X]) ?? 0, y.Nearest(p.Y, [p.Y]) ?? 0);
        var box = new Rect(p + by, new Size());
        return (by, [.. x.Lines(box, [box.X], false), .. y.Lines(Flip(box), [box.Y], false).Select(Flip)]);
    }

    /// <summary>Adjusts the drag of one handle of a box so that its moving edges snap.</summary>
    public (Vector By, List<SnapLine> Lines) Resize(Rect old, int handle, Vector by, bool keepRatio)
    {
        var (gx, gy) = Box.Grips[handle];
        var box = Box.Resize(old, handle, by, keepRatio);
        double[] edgeX = gx == .5 ? [] : [gx == 0 ? box.Left : box.Right], edgeY = gy == .5 ? [] : [gy == 0 ? box.Top : box.Bottom];
        double? dx = gx == .5 ? null : x.Nearest(edgeX[0], edgeX), dy = gy == .5 ? null : y.Nearest(edgeY[0], edgeY);
        if (keepRatio && gx != .5 && gy != .5 && old.Width > 0 && old.Height > 0)
        {
            // Only one edge can decide when the proportions are kept: the closer one.
            double scale = dx is { } a && !(Math.Abs(dy ?? double.MaxValue) < Math.Abs(a)) ? (box.Width + a * (gx * 2 - 1)) / old.Width
                : dy is { } b ? (box.Height + b * (gy * 2 - 1)) / old.Height : box.Width / old.Width;
            by = new Vector(old.Width * (scale - 1) * (gx * 2 - 1), old.Height * (scale - 1) * (gy * 2 - 1));
        }
        else by += new Vector(dx ?? 0, dy ?? 0);
        box = Box.Resize(old, handle, by, keepRatio);
        return (by, [.. x.Lines(box, gx == .5 ? [] : [gx == 0 ? box.Left : box.Right], false), .. y.Lines(Flip(box), gy == .5 ? [] : [gy == 0 ? box.Top : box.Bottom], false).Select(Flip)]);
    }

    /// <summary>One direction. <paramref name="lines"/> run across it and are <paramref name="length"/> long.</summary>
    sealed class Axis(IReadOnlyList<Rect> boxes, double[] lines, double length, double reach)
    {
        /// <summary>The smallest shift that brings one of the stops onto something, or null when nothing is near.</summary>
        public double? Nearest(double origin, double[] stops, IEnumerable<double>? places = null)
        {
            double? best = null;
            foreach (double raw in lines.Concat(boxes.SelectMany(Stops)).SelectMany(t => stops.Select(s => t - s)).Concat((places ?? []).Select(p => p - origin)))
            {
                if (Math.Abs(raw) > reach) continue;
                double shift = Math.Round(origin + raw) - origin;
                if (best == null || Math.Abs(shift) < Math.Abs(best.Value)) best = shift;
            }
            return best;
        }

        /// <summary>Places for the left edge where the space to a neighbour is the same as between two others in the row.</summary>
        public IEnumerable<(double Left, Rect A, Rect B)> Even(Rect box)
        {
            var row = boxes.Where(o => o.Top < box.Bottom && o.Bottom > box.Top).OrderBy(o => o.Left).ToList();
            foreach (var (a, b) in row.Zip(row.Skip(1)))
            {
                double gap = b.Left - a.Right;
                if (gap <= 0) continue;
                yield return (b.Right + gap, a, b);
                yield return (a.Left - gap - box.Width, a, b);
                if (gap > box.Width) yield return ((a.Right + b.Left - box.Width) / 2, a, b);
            }
        }

        /// <summary>The lines the stops of a box lie on, each long enough to show what it lines up with.</summary>
        public IEnumerable<SnapLine> Lines(Rect box, double[] stops, bool even)
        {
            // Half a pixel off counts: middles can fall between two pixels.
            foreach (double t in lines.Concat(boxes.SelectMany(Stops)).Distinct().Where(t => stops.Any(s => Math.Abs(s - t) < 0.6)))
            {
                var touching = boxes.Where(o => Stops(o).Any(s => Math.Abs(s - t) < 0.01)).Append(box).ToList();
                yield return lines.Contains(t) ? new SnapLine(new Point(t, 0), new Point(t, length)) : new SnapLine(new Point(t, touching.Min(o => o.Top)), new Point(t, touching.Max(o => o.Bottom)));
            }
            if (!even) yield break;
            foreach (var (left, a, b) in Even(box).Where(e => Math.Abs(e.Left - box.Left) < 0.6))
            {
                var row = new[] { a, b, box }.OrderBy(o => o.Left).ToList();
                foreach (var (p, q) in row.Zip(row.Skip(1)))
                {
                    double across = (Math.Max(p.Top, q.Top) + Math.Min(p.Bottom, q.Bottom)) / 2;
                    yield return new SnapLine(new Point(p.Right, across), new Point(q.Left, across), Gap: true);
                }
            }
        }
    }
}
