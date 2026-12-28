using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SnipPro;

/// <summary>
/// The timeline below a video: its parts with small pictures and the sound, and a bar for each drawing and zoom. It is as long as the finished video.
/// Every change goes straight into the document, so that undo works as for a picture.
/// </summary>
sealed class Timeline : FrameworkElement
{
    enum Drag { None, Seek, TrimStart, TrimEnd, MoveBar, BarStart, BarEnd }

    /// <summary>Space left and right, so that the ends can be grabbed.</summary>
    const double Pad = 12, Ruler = 20, Track = 44, Wave = 24, Lane = 22, Gap = 4, Grip = 6;
    const double ThumbHeight = 44;

    readonly DrawingVisual head = new();
    PaintDocument? doc;
    Reel? reel;
    readonly SortedList<double, ImageSource> pictures = [];
    float[] peaks = [];
    CancellationTokenSource? loading;

    /// <summary>Pixels for one second.</summary>
    double scale = 50;
    /// <summary>How much larger than needed to see all of it.</summary>
    double zoom = 1;
    double position;
    Drag drag;
    object gesture = new();
    Point from;
    int grabbed;
    Film? filmBefore;
    Layer? before;
    /// <summary>Which bar lies in which row. It stays as it is during a drag, or the bar would jump away from the pointer.</summary>
    Dictionary<int, int> lanes = [];

    /// <summary>The user wants to see another moment of the finished video.</summary>
    public event Action<double>? Sought;
    /// <summary>The user clicked the bar of a layer.</summary>
    public event Action<int>? Picked;

    public Timeline()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AddVisualChild(head);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => head;

    /// <summary>Shows another video, or none.</summary>
    public void Load(PaintDocument? document, Reel? video)
    {
        loading?.Cancel();
        if (doc != null) doc.Changed -= Refresh;
        (doc, reel, position, zoom, peaks, drag) = (document, video, 0, 1, [], Drag.None);
        pictures.Clear();
        if (doc == null || reel == null) return;
        doc.Changed += Refresh;
        Refresh();
        var stop = (loading = new()).Token;
        var dispatcher = Dispatcher;
        // On a thread of its own, because a long video takes a while.
        new Thread(() => Look(video!, dispatcher, stop)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Small pictures" }.Start();
    }

    void Look(Reel video, Dispatcher dispatcher, CancellationToken stop)
    {
        void Tell(Action show) => dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (!stop.IsCancellationRequested) { show(); InvalidateVisual(); } });
        try
        {
            using (var reader = new VideoReader(video.Path, video.Length, stop))
            {
                double step = Math.Max(0.5, video.Length / 40);
                for (double at = 0; at < video.Length && !stop.IsCancellationRequested; at += step)
                {
                    double time = at;
                    int height = (int)ThumbHeight * 2, width = Math.Max(1, reader.Width * height / reader.Height);
                    var small = Imaging.Scale(reader.FrameAt(at), width, height);
                    Tell(() => pictures[time] = small);
                }
            }
            if (stop.IsCancellationRequested || !video.HasSound) return;
            var loud = video.Peaks();
            Tell(() => peaks = loud);
        }
        // The video was closed meanwhile, or can't be read. Then the player says so.
        catch (Exception e) when (e is COMException or IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException) { }
    }

    /// <summary>The moment of the finished video that shows, in seconds.</summary>
    public double Position
    {
        get => position;
        set
        {
            bool other = doc?.Film is { } film && film.PartAt(position) != film.PartAt(value);
            position = value;
            DrawHead();
            // The part that shows is marked.
            if (other) InvalidateVisual();
        }
    }

    void Refresh()
    {
        if (drag == Drag.None) Arrange();
        InvalidateMeasure();
        InvalidateVisual();
        DrawHead();
    }

    /// <summary>The width that is free without scrolling.</summary>
    double Room => Parent is FrameworkElement { ActualWidth: > 0 } around ? around.ActualWidth : 800;

    void Fit()
    {
        if (doc?.Film is { } film && drag == Drag.None) scale = Math.Clamp((Room - 2 * Pad - 2) / Math.Max(0.1, film.Duration), 0.5, 400) * zoom;
    }

    public void Zoom(double by)
    {
        zoom = Math.Clamp(zoom * by, 1, 50);
        Refresh();
    }

    protected override Size MeasureOverride(Size room)
    {
        Fit();
        return new Size(doc?.Film is { } film ? film.Duration * scale + 2 * Pad : 0, Ruler + Track + Wave + Gap + (lanes.Count == 0 ? 1 : lanes.Values.Max() + 1) * Lane + Gap);
    }

    /// <summary>Puts the bars into as few rows as possible. Zooms come first and have rows of their own.</summary>
    void Arrange()
    {
        lanes = [];
        if (doc?.Film is not { } film) return;
        int first = 0;
        foreach (bool zooms in new[] { true, false })
        {
            var ends = new List<double>();
            foreach (var (layer, index) in doc.Layers.Select((l, i) => (l, i)).Where(x => x.l.Mark is { } m && m.IsFocus == zooms).OrderBy(x => x.l.From ?? 0))
            {
                var (start, end) = Span(film, layer);
                int row = ends.FindIndex(e => e <= start + 0.001);
                if (row < 0) { row = ends.Count; ends.Add(0); }
                ends[row] = end;
                lanes[index] = first + row;
            }
            first += ends.Count;
        }
    }

    static (double Start, double End) Span(Film film, Layer layer) => (film.ToPlayed(layer.From ?? 0), film.ToPlayed(layer.To ?? film.Length));

    /// <summary>Where the moment that shows lies, in pixels.</summary>
    public double HeadX => X(position);

    double X(double played) => Pad + played * scale;
    double At(double x) => Math.Clamp((x - Pad) / scale, 0, doc!.Film!.Duration);

    Rect BarOf(int index)
    {
        var (start, end) = Span(doc!.Film!, doc.Layers[index]);
        return new Rect(X(start), Ruler + Track + Wave + Gap + lanes[index] * Lane + 1, Math.Max(8, (end - start) * scale), Lane - 3);
    }

    // ---- Look --------------------------------------------------------------------------------------------------

    Brush Look(string name) => TryFindResource(name) as Brush ?? Brushes.Gray;

    static FormattedText Words(string text, Brush ink, double size = 11) => new(text, CultureInfo.InvariantCulture, IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, ink, 1);

    public static string Clock(double seconds, bool exact = false) => string.Create(CultureInfo.InvariantCulture, $"{(int)(seconds / 60)}:{(exact ? $"{Math.Floor(seconds % 60 * 10) / 10:00.0}" : $"{(int)(seconds % 60):00}")}");

    protected override void OnRender(DrawingContext dc)
    {
        // Without a background, clicks beside the bars would fall through.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (doc?.Film is not { } film || reel == null) return;
        DrawRuler(dc, film.Duration);
        int current = film.PartAt(position);
        for (int i = 0; i < film.Parts.Length; i++) DrawPart(dc, film, i, film.Parts.Length > 1 && i == current);
        var picked = doc.Selection.ToHashSet();
        foreach (int index in lanes.Keys.Where(i => i < doc.Layers.Count && doc.Layers[i].Mark != null)) DrawBar(dc, index, picked.Contains(index));
    }

    void DrawRuler(DrawingContext dc, double duration)
    {
        var ink = Look("TextFillColorSecondaryBrush");
        double step = new[] { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 }.FirstOrDefault(s => s * scale >= 56, 1800);
        for (double at = 0; at <= duration + 0.001; at += step)
        {
            dc.DrawLine(new Pen(ink, 1), new Point(X(at), Ruler - 5), new Point(X(at), Ruler - 1));
            dc.DrawText(Words(Clock(at, exact: step < 1), ink, 10), new Point(X(at) + 3, 1));
        }
    }

    void DrawPart(DrawingContext dc, Film film, int index, bool current)
    {
        var part = film.Parts[index];
        var box = new Rect(X(film.StartOf(index)), Ruler, Math.Max(2, part.Length * scale - 2), Track + Wave);
        dc.PushClip(new RectangleGeometry(box, 5, 5));
        dc.DrawRectangle(Look("ControlStrongFillColorDefaultBrush"), null, box);
        if (pictures.Count > 0)
        {
            double wide = ThumbHeight * reel!.Width / reel.Height;
            for (double x = box.X; x < box.Right; x += wide)
            {
                double time = part.From + (x + wide / 2 - box.X) / scale * part.Speed;
                int near = pictures.Keys.ToList().BinarySearch(time);
                if (near < 0) near = Math.Clamp(~near - 1, 0, pictures.Count - 1);
                dc.DrawImage(pictures.Values[near], new Rect(x, box.Y, wide, Track));
            }
        }
        dc.DrawRectangle(Look("SolidBackgroundFillColorBaseBrush"), null, new Rect(box.X, box.Y + Track, box.Width, Wave));
        if (peaks.Length > 0)
        {
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
                for (double x = box.X; x < box.Right; x += 2)
                {
                    int first = (int)((part.From + (x - box.X) / scale * part.Speed) / Reel.PeakStep), last = Math.Max(first + 1, (int)((part.From + (x + 2 - box.X) / scale * part.Speed) / Reel.PeakStep));
                    float high = 0;
                    for (int i = first; i < last && i < peaks.Length; i++) high = Math.Max(high, peaks[i]);
                    double half = Math.Clamp(Math.Sqrt(high) * part.Volume, 0.03, 1) * (Wave / 2 - 2), middle = box.Y + Track + Wave / 2;
                    draw.BeginFigure(new Point(x, middle - half), false, false);
                    draw.LineTo(new Point(x, middle + half), true, false);
                }
            dc.DrawGeometry(null, new Pen(Look("AccentFillColorDefaultBrush"), 1.4), shape);
        }
        dc.Pop();
        if (part.Speed != 1)
        {
            var speed = Words(Ltr($"{part.Speed.ToString(CultureInfo.InvariantCulture)}×"), Brushes.White);
            if (speed.Width + 14 < box.Width)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xC8, 0x20, 0x20, 0x22)), null, new Rect(box.X + 5, box.Y + 5, speed.Width + 10, speed.Height + 2), 4, 4);
                dc.DrawText(speed, new Point(box.X + 10, box.Y + 6));
            }
        }
        dc.DrawRoundedRectangle(null, new Pen(current ? Look("AccentFillColorDefaultBrush") : Look("ControlStrongStrokeColorDefaultBrush"), current ? 2 : 1), Rect.Inflate(box, -0.5, -0.5), 5, 5);
    }

    void DrawBar(DrawingContext dc, int index, bool picked)
    {
        var layer = doc!.Layers[index];
        var box = BarOf(index);
        var color = layer.Mark is { IsFocus: true } ? Color.FromRgb(0x2F, 0x6B, 0xFF) : layer.Mark is { IsCover: true } ? Color.FromRgb(0x4A, 0x4A, 0x50) : layer.Mark!.Image != null ? Color.FromRgb(0x5E, 0x7F, 0x5A) : Color.FromRgb(0x8B, 0x4F, 0xC9);
        if (!layer.Visible) dc.PushOpacity(0.4);
        dc.DrawRoundedRectangle(new SolidColorBrush(color), picked ? new Pen(Look("TextFillColorPrimaryBrush"), 2) : null, box, 4, 4);
        var name = Words(NameOf(layer), Brushes.White);
        (name.MaxLineCount, name.Trimming) = (1, TextTrimming.CharacterEllipsis);
        if (box.Width > 24)
        {
            name.MaxTextWidth = box.Width - 14;
            dc.DrawText(name, new Point(box.X + 7, box.Y + (box.Height - name.Height) / 2));
        }
        if (!layer.Visible) dc.Pop();
    }

    /// <summary>The line through all rows at the moment that shows.</summary>
    void DrawHead()
    {
        using var dc = head.RenderOpen();
        if (doc?.Film == null) return;
        double x = X(position);
        var ink = Look("TextFillColorPrimaryBrush");
        dc.DrawLine(new Pen(ink, 1.5), new Point(x, 4), new Point(x, Math.Max(ActualHeight, Ruler + Track + Wave)));
        dc.DrawGeometry(ink, null, Geometry.Parse(string.Create(CultureInfo.InvariantCulture, $"M{x - 6},2 H{x + 6} V8 L{x},15 L{x - 6},8 Z")));
    }

    // ---- Mouse -------------------------------------------------------------------------------------------------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        e.Handled = true;
        Press(e.GetPosition(this), e.ClickCount);
        if (drag != Drag.None) CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (drag == Drag.None) Cursor = Hit(p).Drag switch { Drag.Seek => Cursors.Arrow, Drag.MoveBar => Cursors.SizeAll, _ => Cursors.SizeWE };
        else MoveTo(p, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        Release();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();
    }

    /// <summary>What a press at a point takes hold of, and the number of the part or layer.</summary>
    (Drag Drag, int Index) Hit(Point p)
    {
        if (doc?.Film is not { } film) return (Drag.Seek, 0);
        foreach (int index in lanes.Keys.Where(i => i < doc.Layers.Count))
        {
            var bar = BarOf(index);
            if (!Rect.Inflate(bar, 3, 1).Contains(p)) continue;
            double grip = Math.Min(Grip, bar.Width / 4);
            return (p.X < bar.X + grip ? Drag.BarStart : p.X > bar.Right - grip ? Drag.BarEnd : Drag.MoveBar, index);
        }
        if (p.Y >= Ruler && p.Y < Ruler + Track + Wave)
            for (int i = 0; i < film.Parts.Length; i++)
            {
                double start = X(film.StartOf(i)), end = start + film.Parts[i].Length * scale, grip = Math.Min(Grip, (end - start) / 4);
                // Between two parts the one the pointer is on counts, beside the video its ends do.
                if (p.X >= (i == 0 ? start - Pad : start) && p.X < start + grip) return (Drag.TrimStart, i);
                if (p.X >= end - grip && p.X < (i == film.Parts.Length - 1 ? end + Pad : end)) return (Drag.TrimEnd, i);
            }
        return (Drag.Seek, 0);
    }

    /// <summary>Mouse button pressed. A double click on a bar makes it last for the whole video.</summary>
    public void Press(Point p, int clicks = 1)
    {
        if (doc?.Film is not { } film) return;
        (drag, grabbed) = Hit(p);
        (from, filmBefore, gesture) = (p, film, new object());
        if (drag is Drag.MoveBar or Drag.BarStart or Drag.BarEnd)
        {
            before = doc.Layers[grabbed];
            Picked?.Invoke(grabbed);
            if (clicks == 2 && !before.Locked) doc.SetTimes(grabbed, 0, film.Length);
            if (clicks == 2 || before.Locked) drag = Drag.None;
        }
        else if (drag == Drag.Seek) Sought?.Invoke(At(p.X));
    }

    /// <summary>Mouse moved with the button held.</summary>
    /// <param name="free">Ctrl is held: nothing snaps.</param>
    public void MoveTo(Point p, bool free = false)
    {
        if (drag == Drag.None || doc?.Film is not { } film) return;
        if (drag == Drag.Seek) { Sought?.Invoke(At(p.X)); return; }
        double by = (p.X - from.X) / scale;
        // A shaky click must not change anything.
        if (Math.Abs(p.X - from.X) < 3 && ReferenceEquals(film, filmBefore) && ReferenceEquals(doc.Layers[Math.Min(grabbed, doc.Layers.Count - 1)], before)) return;
        if (drag is Drag.TrimStart or Drag.TrimEnd)
        {
            var part = filmBefore!.Parts[grabbed];
            bool end = drag == Drag.TrimEnd;
            var trimmed = filmBefore.Trim(grabbed, end, (end ? part.To : part.From) + by * part.Speed);
            doc.SetFilm(trimmed, gesture);
            // Shows the new first or last frame.
            Sought?.Invoke(end ? Math.Max(0, trimmed.StartOf(grabbed) + trimmed.Parts[grabbed].Length - 0.02) : trimmed.StartOf(grabbed));
            return;
        }
        var (start, stop) = Span(film, before!);
        double Snap(double played) => free ? played : film.Parts.Select((_, i) => film.StartOf(i)).Append(film.Duration).Append(position).OrderBy(t => Math.Abs(t - played)).First() is var near && Math.Abs(near - played) * scale < 6 ? near : played;
        double from2 = before!.From ?? 0, to2 = before.To ?? film.Length;
        if (drag == Drag.BarStart) from2 = Math.Min(film.ToRecorded(Math.Max(0, Snap(start + by))), to2 - Film.Least);
        else if (drag == Drag.BarEnd) to2 = Math.Max(End(film, Snap(stop + by)), from2 + Film.Least);
        else
        {
            double length = stop - start, first = Math.Clamp(start + by, 0, Math.Max(0, film.Duration - length));
            double snapped = Snap(first);
            if (snapped == first) snapped = Snap(first + length) - length;
            first = Math.Clamp(snapped, 0, Math.Max(0, film.Duration - length));
            (from2, to2) = (film.ToRecorded(first), End(film, first + length));
        }
        doc.SetTimes(grabbed, Math.Max(0, from2), Math.Min(film.Length, to2), gesture);
    }

    /// <summary>The time in the recording of an end. Exactly at a cut that is where the part before it ends, not where the next one begins.</summary>
    static double End(Film film, double played) => played >= film.Duration ? film.Parts[^1].To : film.ToRecorded(Math.Max(0, played - 0.0001)) + 0.0001;

    public void Release()
    {
        if (drag == Drag.None) return;
        // After a mere click the drawing should be in view. A drag leaves the moment as it is, because an end is often pulled there.
        if (before != null && doc?.Film is { } film && ReferenceEquals(doc.Layers[Math.Min(grabbed, doc.Layers.Count - 1)], before) && Span(film, before) is var (start, end) && (position < start || position >= end)) Sought?.Invoke(start);
        (drag, before, filmBefore) = (Drag.None, null, null);
        Refresh();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Zoom(e.Delta > 0 ? 1.25 : 1 / 1.25);
    }
}
