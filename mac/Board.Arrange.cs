using System.Windows;

namespace SnipPro;

sealed partial class Board
{
    int[] Elements => [.. doc.Selection.Where(i => doc.Layers[i].Free)];
    Mark? Element => Elements is [var i] ? doc.Layers[i].Mark : null;
    Rect Around(IEnumerable<int> indices) => indices.Aggregate(Rect.Empty,(bounds,i) => Rect.Union(bounds,doc.Layers[i].Mark!.Bounds));
    public Rect SelectionBox => Around(Elements);
    List<(int[] Layers, Rect Box)> Units() => [.. doc.Units(Elements).Select(u => (u,Around(u)))];
    void ChangeAll(Func<Mark,Mark> change) => doc.Change(Elements.ToDictionary(i => i,i => change(doc.Layers[i].Mark!)));

    /// <summary>Distributing moves what lies between the two outer ones, so it takes three.</summary>
    public bool CanDistribute => Units().Count > 2;

    /// <summary>Moves each unit by its own distance, on whole pixels.</summary>
    void Shift(IEnumerable<(int[] Layers, Vector By)> shifts)
    {
        var moved = shifts.SelectMany(s => s.Layers.Select(i => (i, By: new Vector(Math.Round(s.By.X), Math.Round(s.By.Y))))).Where(s => s.By != default).ToDictionary(s => s.i, s => doc.Layers[s.i].Mark!.Moved(s.By));
        if (moved.Count > 0) doc.Change(moved);
    }

    /// <summary>Lines the picked elements up with each other. A single one is lined up with the picture.</summary>
    public void Align(Side side)
    {
        CommitText();
        var units = Units();
        var whole = units.Count == 1 ? doc.Area : units.Aggregate(Rect.Empty, (all, u) => Rect.Union(all, u.Box));
        Shift(units.Select(u => (u.Layers, side switch
        {
            Side.Left => new Vector(whole.Left - u.Box.Left, 0),
            Side.Center => new Vector(whole.Left + whole.Width / 2 - u.Box.Left - u.Box.Width / 2, 0),
            Side.Right => new Vector(whole.Right - u.Box.Right, 0),
            Side.Top => new Vector(0, whole.Top - u.Box.Top),
            Side.Middle => new Vector(0, whole.Top + whole.Height / 2 - u.Box.Top - u.Box.Height / 2),
            _ => new Vector(0, whole.Bottom - u.Box.Bottom),
        })));
    }

    /// <summary>Makes the spaces between the picked elements equal. The outer two stay where they are.</summary>
    public void Distribute(bool vertical)
    {
        CommitText();
        var units = Units().Select(u => (u.Layers, From: vertical ? u.Box.Top : u.Box.Left, Length: vertical ? u.Box.Height : u.Box.Width)).OrderBy(u => u.From + u.Length / 2).ToList();
        if (units.Count < 3) return;
        double gap = (units[^1].From + units[^1].Length - units[0].From - units.Sum(u => u.Length)) / (units.Count - 1), at = units[0].From;
        var shifts = new List<(int[], Vector)>();
        foreach (var (layers, from, length) in units)
        {
            shifts.Add((layers, vertical ? new Vector(0, at - from) : new Vector(at - from, 0)));
            at += length + gap;
        }
        Shift(shifts);
    }

    /// <summary>Sets place and size of the picked elements in numbers. Only a single shape can be stretched out of proportion.</summary>
    public void Place(double? x = null, double? y = null, double? width = null, double? height = null)
    {
        if (Elements.Length == 0) return;
        var old = SelectionBox;
        var to = new Point(x ?? old.X, y ?? old.Y);
        // The size of a turned element is that of its own box, not of the space it takes.
        var size = Element?.Frame.Size ?? old.Size;
        double sx = width is { } w && size.Width > 0 ? Math.Clamp(w, 1, PaintDocument.MaxSide) / size.Width : 1, sy = height is { } h && size.Height > 0 ? Math.Clamp(h, 1, PaintDocument.MaxSide) / size.Height : 1;
        if (Element is { } one)
        {
            var frame = one.Frame;
            var changed = one.IsText && width != null && one.Turns % 2 == 0 ? one.With(m => m.Wrap = Math.Max(m.Font.Size, frame.Width * sx))
                : one.Image == null && !one.IsText && !one.IsNumber ? one.With(m => m.Frame = new Rect(frame.X, frame.Y, frame.Width * sx, frame.Height * sy))
                : one.Scaled(width != null ? sx : sy, width != null ? sx : sy);
            ChangeAll(_ => changed.Moved(to - changed.Bounds.TopLeft));
            return;
        }
        double scale = width != null ? sx : sy;
        ChangeAll(m => m.Moved(-(Vector)old.TopLeft).Scaled(scale, scale).Moved((Vector)to));
    }

}
