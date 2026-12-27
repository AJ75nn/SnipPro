using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>
/// One layer: either pixels as big as the picture, or a single element that stays editable.
/// </summary>
/// <param name="Paper">The background. Removed parts and new space show the paper colour instead of nothing.</param>
/// <param name="Named">The user typed the name, so it is neither translated nor adjusted.</param>
/// <param name="Group">Name of the group it belongs to. The layers of a group always lie next to each other.</param>
/// <param name="From">When it appears in a video, in seconds of the recording. Null shows it all the time.</param>
/// <param name="To">When it is gone again.</param>
sealed record Layer(string Name, BitmapSource? Image, Mark? Mark = null, bool Visible = true, double Opacity = 1, bool Paper = false,
    bool Locked = false, bool Named = false, string? Group = null, double? From = null, double? To = null)
{
    /// <summary>Picked, alone or together with others.</summary>
    [JsonIgnore] public bool Selected { get; init; }
    /// <summary>An element that can be picked and moved on the paper.</summary>
    [JsonIgnore] public bool Free => Visible && !Locked && Mark != null;
    public bool ShowsAt(double time) => !(time < From) && !(time >= To);
}

/// <summary>A line pulled out of a ruler, in picture pixels. It is never part of the finished picture.</summary>
sealed record Guide(bool Vertical, double At);

/// <summary>
/// The picture being edited. Every change makes a new immutable state that shares its untouched layers with the old one,
/// so undo is a matter of going back to an earlier state.
/// </summary>
sealed class PaintDocument
{
    sealed record State(int Width, int Height, Layer[] Layers, int Active, Guide[] Guides, Film? Film = null);

    const long UndoBytes = 600L << 20;

    /// <summary>Longest side a picture may have. One layer of 16000 × 16000 takes 1 GB.</summary>
    public const int MaxSide = 16000;

    State now;
    State saved;
    readonly List<State> undo = [], redo = [];
    object? lastGesture;
    BitmapSource? flat;

    public event Action? Changed;

    public PaintDocument(int width, int height, IEnumerable<Layer> layers, int? active = null, IEnumerable<Guide>? guides = null, Film? film = null)
    {
        Layer[] all = [.. layers];
        now = saved = new State(width, height, all, active ?? all.Length - 1, [.. guides ?? []], film);
    }

    /// <summary>A picture as background, with elements on top.</summary>
    public PaintDocument(BitmapSource image, IEnumerable<Mark>? marks = null)
        : this(image.PixelWidth, image.PixelHeight, [new Layer("Background", Imaging.Normalize(image), Paper: true)]) => AddFirst((marks ?? []).Select(m => (m.Describe(), m)));

    /// <summary>A video, with its first frame as background.</summary>
    public PaintDocument(BitmapSource frame, Film film) : this(film.View.Width, film.View.Height, [new Layer("Video", Imaging.Normalize(frame), Paper: true)], film: film) { }

    PaintDocument(State state) => now = saved = state;

    public static PaintDocument Blank(int width, int height) =>
        new(Imaging.Render(width, height, dc => dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height))));

    /// <summary>Puts in the elements a new picture starts with. They are not an undo step.</summary>
    public void AddFirst(IEnumerable<(string Name, Mark Mark)> marks)
    {
        foreach (var (name, mark) in marks)
            now = now with { Layers = [.. now.Layers, new Layer(FreeName(name), null, mark)] };
        now = saved = now with { Active = now.Layers.Length - 1 };
        flat = null;
    }

    public int Width => now.Width;
    public int Height => now.Height;
    public Rect Area => new(0, 0, Width, Height);
    public IReadOnlyList<Layer> Layers => now.Layers;
    public Layer Active => now.Layers[now.Active];
    public int ActiveIndex
    {
        get => now.Active;
        set => Select([value]);
    }

    /// <summary>The picked layers from bottom to top. The active one is always among them.</summary>
    public IReadOnlyList<int> Selection => [.. Enumerable.Range(0, now.Layers.Length).Where(i => i == now.Active || now.Layers[i].Selected)];

    /// <summary>Picks layers. That is not an edit: it can't be undone and does not make the picture unsaved.</summary>
    public void Select(IEnumerable<int> which, int? active = null)
    {
        var picked = which.Where(i => i >= 0 && i < now.Layers.Length).ToHashSet();
        if (picked.Count == 0) return;
        int front = active is { } a && picked.Contains(a) ? a : picked.Contains(now.Active) ? now.Active : picked.Max();
        if (front == now.Active && picked.SetEquals(Selection)) return;
        bool clean = !Dirty;
        now = Focus(now, front, picked);
        if (clean) saved = now;
        lastGesture = null;
        Changed?.Invoke();
    }

    static State Focus(State state, int active, IReadOnlySet<int>? picked = null) => state with
    {
        Active = active,
        Layers = [.. state.Layers.Select((l, i) => (picked?.Contains(i) ?? i == active) is var on && l.Selected == on ? l : l with { Selected = on })],
    };

    // ---- Video -------------------------------------------------------------------------------------------------

    /// <summary>What was cut and how it plays, when this is a video.</summary>
    public Film? Film => now.Film;
    public void SetFilm(Film film, object? gesture = null) => Apply(now with { Film = film }, gesture);

    /// <summary>The frame that shows right now, and its time in the recording.</summary>
    BitmapSource? frame;
    public double Time { get; private set; }
    (State Of, Layer[] Layers)? seen;

    /// <summary>Another frame shows. That is not an edit.</summary>
    public event Action? FrameChanged;

    public void ShowFrame(BitmapSource picture, double time)
    {
        (frame, Time, flat, seen) = (picture, time, null, null);
        FrameChanged?.Invoke();
    }

    /// <summary>The layers as they look right now. In a video the background is the frame that shows, and elements are hidden before and after their time.</summary>
    public IReadOnlyList<Layer> Seen
    {
        get
        {
            if (now.Film == null) return now.Layers;
            if (seen is not { } known || known.Of != now) seen = known = (now, SeenAt(frame, Time));
            return known.Layers;
        }
    }

    public Layer[] SeenAt(BitmapSource? frame, double time)
    {
        var view = now.Film!.View;
        if (frame != null && (view.Width != frame.PixelWidth || view.Height != frame.PixelHeight))
        {
            frame = new CroppedBitmap(frame, view);
            frame.Freeze();
        }
        return [.. now.Layers.Select(l => l.Paper ? l with { Image = frame ?? l.Image } : l.ShowsAt(time) ? l : l with { Visible = false })];
    }

    /// <summary>The same document for another thread, without its history. Later changes do not reach it.</summary>
    public PaintDocument Snapshot() => new(now);

    /// <summary>Whether two documents are at the same state, as a snapshot is until something changes.</summary>
    public bool IsSameAs(PaintDocument other) => ReferenceEquals(now.Layers, other.now.Layers) && now == other.now;

    /// <summary>What shows right now as a picture of its own that can still be edited. For a video that is the frame with the drawings on it.</summary>
    public PaintDocument Still() => new(Width, Height, now.Film == null ? now.Layers : [.. Seen.Where(l => l.Visible && l.Mark is not { IsFocus: true }).Select(l => l with
    {
        From = null, To = null, Selected = false, Image = l.Image == null ? null : Imaging.Normalize(l.Image), Name = l.Paper ? "Background" : l.Name,
    })]);

    /// <summary>Sets when an element of a video appears and when it is gone.</summary>
    public void SetTimes(int index, double? from, double? to, object? gesture = null) => Edit([index], l => l with { From = from, To = to }, gesture);

    /// <summary>A new element of a video stays for a moment. Redacted areas stay to the end, because what they hide may be there all the time.</summary>
    Layer Timed(Layer layer)
    {
        if (now.Film is not { } film || layer.From != null || layer.Mark is null or { IsCover: true }) return layer;
        double from = Math.Clamp(Time, 0, Math.Max(0, film.Length - Film.Stay / 6));
        return layer with { From = from, To = Math.Min(film.Length, from + Film.Stay) };
    }

    /// <summary>Puts zooms on the clicks of the recording, in place of those that are there.</summary>
    public void ZoomOnClicks()
    {
        var view = now.Film!.View;
        Layer[] rest = [.. now.Layers.Where(l => l.Mark is not { IsFocus: true })], zooms = [.. now.Film.ZoomsOnClicks(Area, new Vector(-view.X, -view.Y)).Select((z, i) => i == 0 ? z : z with { Name = $"{z.Name} ({i + 1})" })];
        // Right above the video, so that drawings on it can still be picked.
        int place = Array.FindIndex(rest, l => l.Paper) + 1;
        if (zooms.Length > 0) Apply(Focus(now with { Layers = [.. rest[..place], .. zooms, .. rest[place..]] }, place));
    }

    public IEnumerable<Mark> Marks => now.Layers.Where(l => l.Mark != null).Select(l => l.Mark!);
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool Dirty => now != saved;

    public void MarkSaved()
    {
        saved = now;
        Changed?.Invoke();
    }

    /// <param name="gesture">Changes in a row with the same gesture count as one undo step.</param>
    void Apply(State next, object? gesture = null)
    {
        if (gesture == null || !gesture.Equals(lastGesture)) undo.Add(now);
        lastGesture = gesture;
        redo.Clear();
        now = next;
        flat = null;
        while (undo.Count > 1 && HistoryBytes() > UndoBytes) undo.RemoveAt(0);
        Changed?.Invoke();
    }

    /// <summary>Memory held by the history, counting pictures shared between steps once.</summary>
    long HistoryBytes() => undo.SelectMany(s => s.Layers).Select(l => l.Image ?? l.Mark!.Image).OfType<BitmapSource>().Distinct().Sum(i => 4L * i.PixelWidth * i.PixelHeight);

    public void Undo() => Step(undo, redo);
    public void Redo() => Step(redo, undo);

    void Step(List<State> from, List<State> to)
    {
        if (from.Count == 0) return;
        to.Add(now);
        now = from[^1];
        from.RemoveAt(from.Count - 1);
        lastGesture = null;
        flat = null;
        Changed?.Invoke();
    }

    /// <summary>All visible layers merged.</summary>
    public BitmapSource Flatten() => flat ??= Imaging.Render(Width, Height, dc => Draw(dc, Area, Seen));

    /// <summary>Draws all visible layers from bottom to top.</summary>
    public static void Draw(DrawingContext dc, Rect area, IReadOnlyList<Layer> layers)
    {
        var looks = LooksOf(area, layers, layers.Count);
        for (int i = 0; i < layers.Count; i++) if (layers[i].Visible) Draw(dc, area, layers[i], looks[i]);
    }

    /// <summary>Draws one of the layers. The others are needed because a pixelated or blurred area shows something of what lies below it.</summary>
    public static void Draw(DrawingContext dc, Rect area, IReadOnlyList<Layer> layers, int index) => Draw(dc, area, layers[index], LooksOf(area, layers, index + 1)[index]);

    static void Draw(DrawingContext dc, Rect area, Layer layer, BitmapSource? look)
    {
        if (layer.Mark is { IsCover: true } cover) { cover.DrawCover(dc, look); return; }
        dc.PushOpacity(layer.Opacity);
        if (layer.Image != null) dc.DrawImage(layer.Image, area);
        else layer.Mark!.Draw(dc);
        dc.Pop();
    }

    /// <summary>What the pixelated and blurred areas among the first layers show. From bottom to top, because they can lie on each other.</summary>
    static BitmapSource?[] LooksOf(Rect area, IReadOnlyList<Layer> layers, int count)
    {
        var looks = new BitmapSource?[count];
        for (int i = 0; i < count; i++)
            if (layers[i].Mark is { IsCover: true, Cover: not Cover.Solid } && (layers[i].Visible || i == count - 1)) looks[i] = LookOf(area, layers, i, looks);
        return looks;
    }

    sealed record Look(Rect Box, double Angle, object[] Below, BitmapSource Image);
    static readonly ConditionalWeakTable<Mark, Look> known = [];

    /// <summary>
    /// What a pixelated or blurred area shows: one color for each block of what lies below, and no more than that. Kept until something changes.
    /// </summary>
    static BitmapSource? LookOf(Rect area, IReadOnlyList<Layer> layers, int index, BitmapSource?[] looks)
    {
        var cover = layers[index].Mark!;
        var (box, extent) = (cover.Covered, cover.Extent);
        if (box.Width < 1 || box.Height < 1) return null;
        int[] below = [.. Enumerable.Range(0, index).Where(i => layers[i].Visible && (layers[i].Mark is not { } m || m.Extent.IntersectsWith(extent)))];
        object[] made = [.. below.SelectMany(i => new object?[] { layers[i].Image, layers[i].Mark, layers[i].Opacity, looks[i] }).Select(x => x ?? "")];
        if (known.TryGetValue(cover, out var old) && old.Box == box && old.Angle == cover.Angle && old.Below.SequenceEqual(made)) return old.Image;

        // Large blocks, and even larger ones on a large area, or a face could still be recognised.
        double block = Math.Max(12, Math.Min(box.Width, box.Height) / 8);
        int columns = Math.Max(1, (int)(box.Width / block)), rows = Math.Max(1, (int)(box.Height / block));
        // On white, because see-through blocks would show what is below them.
        var image = Imaging.OnWhite(Imaging.Render(columns, rows, dc =>
        {
            dc.PushTransform(new ScaleTransform(columns / box.Width, rows / box.Height));
            dc.PushTransform(new TranslateTransform(-box.X, -box.Y));
            dc.PushTransform(new RotateTransform(-cover.Angle, box.X + box.Width / 2, box.Y + box.Height / 2));
            foreach (int i in below) Draw(dc, area, layers[i], looks[i]);
        }, smooth: true));
        known.AddOrUpdate(cover, new Look(box, cover.Angle, made, image));
        return image;
    }

    State WithLayer(int index, Layer layer)
    {
        var layers = now.Layers.ToArray();
        layers[index] = layer;
        return now with { Layers = layers };
    }

    /// <summary>Changes several layers in one step.</summary>
    void Edit(IEnumerable<int> which, Func<Layer, Layer> change, object? gesture = null)
    {
        var layers = now.Layers.ToArray();
        foreach (int i in which) layers[i] = change(layers[i]);
        Apply(now with { Layers = layers }, gesture);
    }

    public IReadOnlyList<Guide> Guides => now.Guides;
    public void SetGuides(IEnumerable<Guide> guides) => Apply(now with { Guides = [.. guides] });

    // ---- Elements ----------------------------------------------------------------------------------------------

    /// <summary>Adds an element as a new layer, on top unless a place is given, and picks it.</summary>
    public void Add(Mark mark, string? name = null, object? gesture = null, int? at = null)
    {
        int index = at ?? now.Layers.Length;
        // Between two layers of the same group it belongs to that group.
        string? group = index > 0 && index < now.Layers.Length && now.Layers[index - 1].Group == now.Layers[index].Group ? now.Layers[index].Group : null;
        Insert([new Layer(FreeName(name ?? mark.Describe()), null, mark, Group: group)], index, gesture);
    }

    /// <summary>Puts in new layers and picks them.</summary>
    void Insert(Layer[] layers, int index, object? gesture = null) => Apply(Focus(now with { Layers = [.. now.Layers[..index], .. layers.Select(Timed), .. now.Layers[index..]] },
        index + layers.Length - 1, Enumerable.Range(index, layers.Length).ToHashSet()), gesture);

    /// <summary>Replaces the element of a layer with an edited copy.</summary>
    public void Change(int index, Mark mark, object? gesture = null) => Change(new Dictionary<int, Mark> { [index] = mark }, gesture);

    /// <summary>Replaces the elements of several layers in one step.</summary>
    public void Change(IReadOnlyDictionary<int, Mark> marks, object? gesture = null)
    {
        var layers = now.Layers.ToArray();
        foreach (var (i, mark) in marks)
        {
            var layer = layers[i];
            // Layers named after their text follow it.
            string name = layer is { Named: false, Mark: { } old } && old.Describe() != mark.Describe() && layer.Name.StartsWith(old.Describe()) ? FreeName(mark.Describe()) : layer.Name;
            layers[i] = layer with { Mark = mark, Name = name };
        }
        Apply(now with { Layers = layers }, gesture);
    }

    /// <summary>Topmost element at a point that is neither hidden nor locked, or -1.</summary>
    public int ElementAt(Point p, double reach) => Seen.ToList().FindLastIndex(l => l.Free && l.Mark!.Hit(p, reach));

    // ---- Pixels ------------------------------------------------------------------------------------------------

    /// <summary>The layer that pixel tools work on: the active one if it holds pixels or a placed picture, or else the closest pixels below it. -1 when there is none.</summary>
    public int PixelLayer
    {
        get
        {
            if (Active.Mark?.Image != null) return now.Active;
            for (int i = now.Active; i >= 0; i--) if (now.Layers[i].Image != null) return i;
            return -1;
        }
    }

    /// <summary>The pixels of a layer. An element is drawn into a picture-sized bitmap.</summary>
    public BitmapSource PixelsOf(int index) => now.Layers[index] is { Image: { } pixels } ? pixels
        : Imaging.Render(Width, Height, dc => { if (now.Layers[index].Mark is { IsCover: false } mark) mark.Draw(dc); else Draw(dc, Area, now.Layers, index); });

    /// <summary>
    /// Gives a layer new pixels. An element stays a movable piece, cut to what is left of it, and disappears when nothing is.
    /// </summary>
    public void SetPixels(int index, BitmapSource image, object? gesture = null)
    {
        var layer = now.Layers[index];
        if (layer.Mark is not { } mark) Apply(WithLayer(index, layer with { Image = image }), gesture);
        else if (Piece(image, mark.IsPicture) is { } rest) Apply(WithLayer(index, layer with { Mark = rest }), gesture);
        else if (now.Layers.Length > 1) Apply(Focus(now with { Layers = [.. now.Layers.Where((_, i) => i != index)] }, Math.Clamp(now.Active - (now.Active >= index ? 1 : 0), 0, now.Layers.Length - 2)), gesture);
        else Apply(WithLayer(index, layer with { Image = image, Mark = null }), gesture);
    }

    /// <summary>An element made of the visible part of picture-sized pixels. Null when there is none.</summary>
    static Mark? Piece(BitmapSource image, bool picture) =>
        Imaging.Trim(image) is { } part ? Mark.Picture(part.Image, part.At, picture ? Tool.Move : Tool.Airbrush) : null;

    /// <summary>The pixels of a layer with the redacted areas above it, for a piece that leaves its place below them.</summary>
    public BitmapSource RedactedPixelsOf(int index) => !Covers.Any(i => i > index) ? PixelsOf(index) : Imaging.Render(Width, Height, dc =>
    {
        dc.DrawImage(PixelsOf(index), Area);
        foreach (int i in Covers.Where(i => i > index)) Draw(dc, Area, now.Layers, i);
    });

    /// <summary>What erased or removed parts leave behind: paper colour on the background, nothing on other layers.</summary>
    public Color Behind(int index, Color paper) => now.Layers[index].Paper ? paper : Colors.Transparent;

    /// <summary>Empties an area of a layer.</summary>
    public void Clear(int index, Geometry area, Color paper, object? gesture = null) => SetPixels(index, Imaging.Render(Width, Height, dc =>
    {
        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Area), area));
        dc.DrawImage(PixelsOf(index), Area);
        dc.Pop();
        dc.DrawGeometry(new SolidColorBrush(Behind(index, paper)), null, area);
    }), gesture);

    /// <summary>Keeps only an area of a layer. A placed picture stays an element.</summary>
    public void Trim(int index, Geometry area)
    {
        var part = Imaging.Trim(Imaging.Render(Width, Height, dc => { dc.PushClip(area); dc.DrawImage(PixelsOf(index), Area); }));
        if (part is not { } p) return;
        Apply(WithLayer(index, now.Layers[index] with { Image = null, Mark = Mark.Picture(p.Image, p.At), Paper = false }));
    }

    /// <summary>
    /// Fills at a point. On an element that changes its colour, so it stays one piece. Anywhere else the area found becomes a new element.
    /// </summary>
    public void Fill(Point at, Color color, double reach)
    {
        int hit = ElementAt(at, reach);
        if (hit >= 0 && now.Layers[hit].Mark is { Image: null } mark)
        {
            Change(hit, mark.With(m => { if (m.Encloses(at) && m.Fill != null) m.Fill = color; else m.Color = color; }));
            return;
        }
        // Inside an outline: fill the shape itself, so both move together.
        for (int i = now.Layers.Length - 1; i > hit; i--)
            if (now.Layers[i] is { Free: true, Mark: { } shape } && shape.Encloses(at))
            {
                Change(i, shape.With(m => m.Fill = color));
                return;
            }

        int x = (int)at.X, y = (int)at.Y;
        int below = hit >= 0 ? hit : Array.FindLastIndex(now.Layers, l => l.Visible && l.Image != null);
        var region = Imaging.Region(Imaging.Pixels(Flatten()), Width, x, y);
        // An open area is taken from the layer itself, or elements on top would leave holes that show once they are moved.
        if (below >= 0 && Imaging.TouchesEdge(region, Width)) region = Imaging.Region(Imaging.Pixels(PixelsOf(below)), Width, x, y);
        int ink = Imaging.Premultiplied(color);
        if (Imaging.Trim(Imaging.FromPixels([.. region.Select(r => r ? ink : 0)], Width, Height)) is { } area)
            Add(Mark.Picture(area.Image, area.At, Tool.Fill), "Fill", at: below + 1);
    }

    // ---- Whole picture -----------------------------------------------------------------------------------------

    void Reshape(int width, int height, Func<Layer, BitmapSource> pixels, Func<Mark, Mark> mark, Func<Guide, Guide> guide, object? gesture = null, Film? film = null) => Apply(now with
    {
        Film = film ?? now.Film,
        Width = width, Height = height, Guides = Inside(now.Guides.Select(guide), width, height),
        Layers = [.. now.Layers.Select(l => l.Mark != null ? l with { Mark = mark(l.Mark) } : l with { Image = pixels(l) })],
    }, gesture);

    static Guide[] Inside(IEnumerable<Guide> guides, int width, int height) => [.. guides.Where(g => g.At >= 0 && g.At <= (g.Vertical ? width : height))];

    public void Crop(Int32Rect r) => Reshape(r.Width, r.Height, l => Imaging.Crop(l.Image!, r), m => m.Moved(new Vector(-r.X, -r.Y)), g => g with { At = g.At - (g.Vertical ? r.X : r.Y) },
        film: now.Film is { View: var view } film ? film with { View = new Int32Rect(view.X + r.X, view.Y + r.Y, r.Width, r.Height) } : null);

    public void Scale(int width, int height)
    {
        double x = (double)width / Width, y = (double)height / Height;
        // Text and turned elements keep their proportions, so stretching would push them out from under a redacted area. Pixels follow it exactly.
        // Drawn in their own box, because one beside the paper could be pushed onto it.
        double even = Math.Sqrt(x * y);
        var pixels = new Dictionary<Mark, Mark?>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < now.Layers.Length; i++)
            if (now.Layers[i].Mark is { IsCover: false, Extent: var box } mark && Math.Max(Math.Abs(even - x) * box.Width, Math.Abs(even - y) * box.Height) > .5
                && Covers.Any(c => c > i && now.Layers[c].Mark!.Extent.IntersectsWith(box)))
            {
                var corner = new Point(Math.Floor(box.X), Math.Floor(box.Y));
                pixels[mark] = Piece(Imaging.Render((int)Math.Ceiling(box.Right - corner.X), (int)Math.Ceiling(box.Bottom - corner.Y), dc =>
                {
                    dc.PushTransform(new TranslateTransform(-corner.X, -corner.Y));
                    mark.Draw(dc);
                }), mark.IsPicture)?.Moved((Vector)corner);
            }
        Reshape(width, height, l => Imaging.Scale(l.Image!, width, height), m => (pixels.GetValueOrDefault(m) ?? m).Scaled(x, y), g => g with { At = Math.Round(g.At * (g.Vertical ? x : y)) });
    }

    /// <summary>Grows or cuts the paper without stretching the picture.</summary>
    public void ResizeCanvas(int width, int height, Color paper, object? gesture = null) => ResizeCanvas(new Int32Rect(0, 0, width, height), paper, gesture);

    /// <param name="area">What the new paper covers of the old one. It can begin left of it or above it.</param>
    public void ResizeCanvas(Int32Rect area, Color paper, object? gesture = null) => Reshape(area.Width, area.Height, l => Extend(l, area, paper), m => m.Moved(new Vector(-area.X, -area.Y)),
        g => g with { At = g.At - (g.Vertical ? area.X : area.Y) }, gesture);

    BitmapSource Extend(Layer layer, Int32Rect area, Color paper) => Imaging.Render(area.Width, area.Height, dc =>
    {
        var old = new Rect(-area.X, -area.Y, Width, Height);
        if (layer.Paper) dc.DrawGeometry(new SolidColorBrush(paper), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, area.Width, area.Height)), new RectangleGeometry(old)));
        dc.DrawImage(layer.Image!, old);
    });

    /// <summary>Turns the whole picture by any angle. The paper grows so that nothing is lost, and its colour fills the new corners.</summary>
    public void Rotate(double degrees, Color paper)
    {
        degrees = (degrees % 360 + 360) % 360;
        if (degrees % 90 == 0)
        {
            var step = new object();
            for (int i = 0; i < degrees / 90; i++) Turn(SnipPro.Turn.Right, step);
            return;
        }
        var size = new RotateTransform(degrees).TransformBounds(Area).Size;
        int width = (int)Math.Ceiling(size.Width - 0.01), height = (int)Math.Ceiling(size.Height - 0.01);
        if (width > MaxSide || height > MaxSide) return;
        var by = new Vector((width - Width) / 2.0, (height - Height) / 2.0);
        Reshape(width, height, l => Imaging.Render(width, height, dc =>
        {
            if (l.Paper) dc.DrawRectangle(new SolidColorBrush(paper), null, new Rect(0, 0, width, height));
            dc.PushTransform(new RotateTransform(degrees, width / 2.0, height / 2.0));
            Imaging.DrawScaled(dc, l.Image!, Rect.Offset(Area, by), BitmapScalingMode.HighQuality);
        }), m => m.Rotated(degrees, Mark.Middle(Area)).Moved(by).Settled(), g => g with { At = Math.Round(g.At + (g.Vertical ? by.X : by.Y)) });
    }

    public void Turn(Turn turn, object? gesture = null)
    {
        Transform change = turn switch
        {
            SnipPro.Turn.Left => new RotateTransform(270),
            SnipPro.Turn.Right => new RotateTransform(90),
            SnipPro.Turn.FlipHorizontal => new ScaleTransform(-1, 1),
            _ => new ScaleTransform(1, -1),
        };
        bool sideways = turn is SnipPro.Turn.Left or SnipPro.Turn.Right;
        Reshape(sideways ? Height : Width, sideways ? Width : Height, l => Imaging.Transform(l.Image!, change), m => m.Turned(turn, Width, Height), g => turn switch
        {
            SnipPro.Turn.Left => new Guide(!g.Vertical, g.Vertical ? Width - g.At : g.At),
            SnipPro.Turn.Right => new Guide(!g.Vertical, g.Vertical ? g.At : Height - g.At),
            SnipPro.Turn.FlipHorizontal => g.Vertical ? g with { At = Width - g.At } : g,
            _ => g.Vertical ? g : g with { At = Height - g.At },
        }, gesture);
    }

    /// <summary>Visible placed pictures, the pieces of a collage.</summary>
    int[] Pictures => [.. Enumerable.Range(0, now.Layers.Length).Where(i => now.Layers[i] is { Visible: true, Mark.IsPicture: true })];

    public bool CanArrange => Pictures.Length > 1;

    /// <summary>Lays all visible placed pictures out next to each other and fits the paper around them. What is drawn on a picture moves along.</summary>
    public void Arrange(Color paper, double gap = 16)
    {
        if (!CanArrange) return;
        var pictures = Pictures;
        var old = pictures.Select(i => now.Layers[i].Mark!.Bounds).ToArray();
        var (places, total) = Pack([.. old.Select(b => b.Size)], gap);
        int width = Math.Min(MaxSide, (int)Math.Ceiling(total.Width)), height = Math.Min(MaxSide, (int)Math.Ceiling(total.Height));
        Apply(now with { Width = width, Height = height, Guides = Inside(now.Guides, width, height), Layers = [.. now.Layers.Select((layer, i) =>
        {
            if (layer.Mark is not { } mark) return layer with { Image = Extend(layer, new Int32Rect(0, 0, width, height), paper) };
            int piece = Array.IndexOf(pictures, i);
            if (piece < 0)
            {
                // The picture right under the middle of a drawing is the one it belongs to.
                var box = mark.Bounds;
                var middle = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                piece = Array.FindLastIndex(pictures, p => p < i && old[Array.IndexOf(pictures, p)].Contains(middle));
            }
            return piece < 0 ? layer : layer with { Mark = mark.Moved(places[piece] - old[piece].TopLeft) };
        })] });
    }

    /// <summary>Places boxes in rows, in order, so that the whole comes out roughly as wide as a screen.</summary>
    public static (Point[] Places, Size Total) Pack(Size[] sizes, double gap)
    {
        double wanted = Math.Max(sizes.Max(s => s.Width), Math.Sqrt(sizes.Sum(s => (s.Width + gap) * (s.Height + gap)) * 1.6));
        var places = new Point[sizes.Length];
        double x = gap, y = gap, row = 0, right = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            if (x > gap && x + sizes[i].Width > wanted + gap) { x = gap; y += row + gap; row = 0; }
            places[i] = new Point(Math.Round(x), Math.Round(y));
            x += sizes[i].Width + gap;
            row = Math.Max(row, sizes[i].Height);
            right = Math.Max(right, x);
        }
        return (places, new Size(right, y + row + gap));
    }

    // ---- Layers ------------------------------------------------------------------------------------------------

    /// <summary>Adds an empty pixel layer above the active one.</summary>
    public void AddLayer() => Insert([new Layer(FreeName("Layer"), Imaging.Render(Width, Height, _ => { }), Group: Active.Group)], now.Active + 1);

    /// <summary>Copies the picked layers and picks the copies. Elements are moved a little, so they can be seen.</summary>
    public void DuplicateLayer() => Duplicate(new Vector(16, 16));

    public void Duplicate(Vector by, object? gesture = null)
    {
        var picked = Selection;
        var groups = FreeGroups(WholeGroups(picked));
        int top = picked[^1];
        string? inside = GroupAround(picked);
        // Copies of single layers stay in their group; all others go above the whole group.
        while (inside == null && top + 1 < now.Layers.Length && now.Layers[top].Group is { } g && now.Layers[top + 1].Group == g) top++;
        Insert(Copies(picked.Select(i => now.Layers[i]), by, group => group != null && groups.TryGetValue(group, out var copy) ? copy : inside), top + 1, gesture);
    }

    /// <summary>Copies of layers, with names that are not in use yet.</summary>
    Layer[] Copies(IEnumerable<Layer> layers, Vector by, Func<string?, string?> group)
    {
        var names = now.Layers.Select(l => l.Name).ToList();
        return [.. layers.Select(layer =>
        {
            string name = FreeName(layer.Name, names);
            names.Add(name);
            return layer with { Name = name, Mark = layer.Mark?.Moved(by), Paper = false, Locked = false, Group = group(layer.Group) };
        })];
    }

    /// <summary>New names for copies of groups.</summary>
    Dictionary<string, string> FreeGroups(IEnumerable<string> groups)
    {
        var used = GroupNames.ToList();
        return groups.ToDictionary(g => g, g => { used.Add(FreeName(g, used)); return used[^1]; });
    }

    /// <summary>Some layers as a picture of their own. A group that is there as a whole stays one.</summary>
    public PaintDocument Excerpt(IReadOnlyList<int> which)
    {
        var whole = WholeGroups(which);
        return new(Width, Height, which.Select(i => now.Layers[i]).Select(l => l.Group != null && whole.Contains(l.Group) ? l : l with { Group = null }));
    }

    /// <summary>Puts elements of another picture on top, moved a little, and picks them.</summary>
    public void Paste(IReadOnlyList<Layer> layers, Vector by, object? gesture = null)
    {
        var groups = FreeGroups(layers.Select(l => l.Group).OfType<string>().Distinct());
        Insert(Copies(layers, by, group => group == null ? null : groups[group]), now.Layers.Length, gesture);
    }

    /// <summary>The wanted name, with a number when it is already in use.</summary>
    static string FreeName(string wanted, IEnumerable<string> used)
    {
        if (!used.Contains(wanted)) return wanted;
        // A copy of "Arrow (2)" is "Arrow (3)", not "Arrow (2) (2)".
        int number = wanted.LastIndexOf(" (");
        if (number > 0 && wanted.EndsWith(')') && int.TryParse(wanted[(number + 2)..^1], out _)) wanted = wanted[..number];
        return Enumerable.Range(2, used.Count() + 1).Select(i => $"{wanted} ({i})").First(n => !used.Contains(n));
    }

    string FreeName(string wanted) => FreeName(wanted, now.Layers.Select(l => l.Name));

    /// <summary>Deletes the picked layers, except locked ones. One layer always stays.</summary>
    public void DeleteLayer()
    {
        var gone = Selection.Where(i => !now.Layers[i].Locked).ToHashSet();
        if (gone.Count == now.Layers.Length) gone.Remove(0);
        if (gone.Count > 0) Apply(Focus(now with { Layers = [.. now.Layers.Where((_, i) => !gone.Contains(i))] }, Math.Max(0, gone.Min() - 1)));
    }

    /// <summary>
    /// Puts the picked layers above the first <paramref name="place"/> layers. They join the given group, or else groups that are picked as a whole stay together.
    /// </summary>
    public void MoveTo(int place, string? group = null)
    {
        var picked = Selection.ToHashSet();
        var whole = WholeGroups(picked);
        var moved = Selection.Select(i => now.Layers[i]).Select(l => l with { Group = group ?? (l.Group != null && whole.Contains(l.Group) ? l.Group : null) }).ToList();
        var rest = now.Layers.Where((_, i) => !picked.Contains(i)).ToList();
        int at = Enumerable.Range(0, now.Layers.Length).Count(i => i < place && !picked.Contains(i));
        // Never into the middle of a group they don't belong to.
        while (at > 0 && at < rest.Count && rest[at].Group is { } g && g != group && rest[at - 1].Group == g) at++;
        Layer[] layers = [.. rest[..at], .. moved, .. rest[at..]];
        if (!layers.SequenceEqual(now.Layers)) Apply(now with { Layers = layers, Active = at + Selection.ToList().IndexOf(now.Active) });
    }

    /// <summary>Moves the picked layers one place up (1) or down (-1). A group counts as one place, and layers at its edge leave it.</summary>
    public void MoveLayer(int by)
    {
        var picked = Selection;
        string? inside = GroupAround(picked);
        int next = by > 0 ? picked[^1] + 1 : picked[0] - 1;
        bool within = next >= 0 && next < now.Layers.Length;
        if (inside != null && !(within && now.Layers[next].Group == inside)) { MoveTo(by > 0 ? next : next + 1); return; }
        if (!within) return;
        if (inside == null) while (now.Layers[next].Group is { } g && next + by >= 0 && next + by < now.Layers.Length && now.Layers[next + by].Group == g) next += by;
        MoveTo(by > 0 ? next + 1 : next, inside);
    }

    /// <summary>Moves the picked layers above or below all others, or all others of their group. The background stays at the bottom.</summary>
    public void MoveToEnd(bool top)
    {
        string? inside = GroupAround(Selection);
        int first = inside == null ? now.Layers[0].Paper ? 1 : 0 : Array.FindIndex(now.Layers, l => l.Group == inside);
        int last = inside == null ? now.Layers.Length : Array.FindLastIndex(now.Layers, l => l.Group == inside) + 1;
        MoveTo(top ? last : first, inside);
    }

    // ---- Groups ------------------------------------------------------------------------------------------------

    IEnumerable<string> GroupNames => now.Layers.Select(l => l.Group).OfType<string>().Distinct();

    public IReadOnlyList<int> Members(string group) => [.. Enumerable.Range(0, now.Layers.Length).Where(i => now.Layers[i].Group == group)];

    /// <summary>The layer, or all layers of its group.</summary>
    public IReadOnlyList<int> UnitOf(int index) => now.Layers[index].Group is { } group ? Members(group) : [index];

    HashSet<string> WholeGroups(IEnumerable<int> picked) => picked.ToHashSet() is var set ? [.. GroupNames.Where(g => Members(g).All(set.Contains))] : [];

    /// <summary>The group all picked layers belong to, unless they are the whole group.</summary>
    string? GroupAround(IReadOnlyList<int> picked) => now.Layers[picked[0]].Group is { } g && picked.All(i => now.Layers[i].Group == g) && picked.Count < Members(g).Count ? g : null;

    /// <summary>The given layers as things to arrange. A group counts as one when all that can be moved in it is among them.</summary>
    public IReadOnlyList<int[]> Units(IReadOnlyList<int> which)
    {
        var set = which.ToHashSet();
        return [.. which.GroupBy(i => now.Layers[i].Group is { } g && Members(g).All(m => set.Contains(m) || !now.Layers[m].Free) ? g : (object)i).Select(u => u.ToArray())];
    }

    public bool CanGroup => Selection.Count(i => !now.Layers[i].Paper) > 1;

    /// <summary>Joins the picked layers in a new group, at the place of the topmost one.</summary>
    public void Group()
    {
        if (!CanGroup) return;
        Select(Selection.Where(i => !now.Layers[i].Paper));
        MoveTo(Selection[^1] + 1, FreeName("Group", GroupNames));
    }

    /// <summary>Dissolves the groups of the picked layers.</summary>
    public void Ungroup()
    {
        var groups = Selection.Select(i => now.Layers[i].Group).OfType<string>().ToHashSet();
        if (groups.Count > 0) Edit(Enumerable.Range(0, now.Layers.Length).Where(i => now.Layers[i].Group is { } g && groups.Contains(g)), l => l with { Group = null });
    }

    public void Rename(int index, string name)
    {
        if (name.Trim() is { Length: > 0 } wanted && wanted != now.Layers[index].Name) Edit([index], l => l with { Name = wanted, Named = true });
    }

    public void RenameGroup(string group, string name)
    {
        if (name.Trim() is { Length: > 0 } wanted && wanted != group && FreeName(wanted, GroupNames) is var free) Edit(Members(group), l => l with { Group = free });
    }

    /// <summary>Joins the picked layers, or the active one with the one below. Elements become one movable piece; with the background they become part of it.</summary>
    public void MergeDown()
    {
        int[] which = Selection.Count > 1 ? [.. Selection] : [now.Active - 1, now.Active];
        if (which[0] < 0) return;
        var parts = which.Select(i => now.Layers[i]).ToArray();
        var pixels = Imaging.Render(Width, Height, dc => { foreach (int i in which) Draw(dc, Area, now.Layers, i); });
        // Once a redacted area is only pixels, nobody could tell any more that there is something below it.
        var left = parts.Any(l => l.Mark is { IsCover: true }) ? Emptied(which) : now.Layers;
        var piece = parts.All(l => l.Mark != null) ? Piece(pixels, parts.Any(l => l.Mark!.IsPicture)) : null;
        // Pixels stay at the bottom, or they would cover what lies between. A piece takes the place of the topmost one.
        int place = piece == null ? which[0] : which[^1];
        var named = parts.FirstOrDefault(l => l.Paper) ?? parts[0];
        // The name of a text is what it says.
        if (!named.Paper && parts.Any(l => l.Mark is { IsCover: true })) named = named with { Name = FreeName("Cutout"), Named = false };
        var merged = named with { Image = piece == null ? pixels : null, Mark = piece, Opacity = 1, Visible = true, Paper = parts.Any(l => l.Paper), Group = now.Layers[place].Group };
        int gone = Enumerable.Range(0, place).Count(i => which.Contains(i) || left[i] == null);
        Apply(Focus(now with { Layers = [.. left.Select((l, i) => i == place ? merged : l).Where((l, i) => i == place || l != null && !which.Contains(i))!] }, place - gone));
    }

    // ---- Redacted areas ----------------------------------------------------------------------------------------

    /// <summary>The file that the user wants to keep what is redacted, and how many areas there were then. Another file or number asks again.</summary>
    public (string Path, int Areas)? KeepsHidden;

    /// <summary>The redacted areas that hide something. One in a hidden layer does not, and what it lies on is in plain sight.</summary>
    int[] Covers => [.. Enumerable.Range(0, now.Layers.Length).Where(i => now.Layers[i] is { Visible: true, Mark.IsCover: true })];
    public int CoverCount => Covers.Length;
    public bool HasCovers => CoverCount > 0;

    /// <summary>Whether moving a redacted area away would bring something to light, also in a layer that is hidden.</summary>
    public bool HidesContent => Covers.Any(i => Enumerable.Range(0, i).Any(j => now.Layers[j].Mark is not { IsCover: true } && Holds(now.Layers[j], now.Layers[i].Mark!)));

    /// <summary>Whether a layer has more than one plain color below an area.</summary>
    bool Holds(Layer layer, Mark cover)
    {
        if (layer.Mark is { } element)
        {
            var both = Rect.Intersect(cover.Extent, element.Extent);
            if (both.IsEmpty) return false;
            // Beside the paper, after a crop for example. Nobody sees it there, but a project has it.
            if (!Area.Contains(both)) return true;
        }
        var box = Rect.Intersect(cover.Extent, Area);
        if (box.IsEmpty || Box.ToPixels(box, Width, Height) is not { IsEmpty: false } r) return false;
        int[] Cut(Action<DrawingContext> draw) => Imaging.Pixels(Imaging.Render(r.Width, r.Height, dc =>
        {
            dc.PushTransform(new TranslateTransform(-r.X, -r.Y));
            dc.PushClip(cover.CoveredShape);
            draw(dc);
        }));
        // Without the opacity of the layer, which can be changed.
        var pixels = Cut(dc => { if (layer.Mark is { } mark) mark.Draw(dc); else dc.DrawImage(layer.Image!, Area); });
        int middle = pixels[r.Height / 2 * r.Width + r.Width / 2];
        // Compared with an area that really is plain, because the edges of a turned one are mixed with nothing.
        var plain = Cut(dc => dc.DrawImage(Imaging.FromPixels([middle], 1, 1), Area));
        return pixels.Zip(plain).Any(p => Enumerable.Range(0, 4).Any(c => Math.Abs((p.First >>> c * 8 & 255) - (p.Second >>> c * 8 & 255)) > 2));
    }

    /// <summary>
    /// All layers with nothing left below the redacted areas. What lies beside them stays as it is, and so do elements that do not touch them.
    /// Null stands for a layer that was covered completely.
    /// </summary>
    /// <param name="which">Only these areas, or null for all.</param>
    Layer?[] Emptied(int[]? which = null)
    {
        int[] covers = [.. Covers.Where(i => which?.Contains(i) != false)];
        return [.. now.Layers.Select((layer, i) =>
        {
            // What a pixelated area shows comes from the pixels that go now.
            if (covers.Contains(i) && layer.Mark!.Cover != Cover.Solid) layer = layer with { Mark = Piece(PixelsOf(i), false) ?? layer.Mark, Opacity = 1 };
            if (layer.Mark is { IsCover: true }) return layer;
            var above = covers.Where(c => c > i && (layer.Mark == null || now.Layers[c].Mark!.Extent.IntersectsWith(layer.Mark.Extent))).Select(c => now.Layers[c].Mark!.CoveredShape).ToList();
            if (above.Count == 0) return layer;
            var hole = new GeometryGroup { FillRule = FillRule.Nonzero, Children = [.. above] };
            var rest = Imaging.Render(Width, Height, dc =>
            {
                dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Area), hole));
                dc.DrawImage(PixelsOf(i), Area);
                dc.Pop();
                dc.DrawGeometry(new SolidColorBrush(Behind(i, Colors.White)), null, hole);
            });
            // The name of a text is what it says, and it stays when the text becomes pixels.
            var plain = layer.Paper ? layer : layer with { Name = FreeName(layer.Mark == null ? "Layer" : "Cutout"), Named = false };
            if (layer.Mark is not { } mark) return plain with { Image = rest };
            return Piece(rest, mark.IsPicture) is { } piece ? plain with { Mark = piece } : null;
        })];
    }

    /// <summary>Deletes for good what lies below the redacted areas, so that not even a project file holds it.</summary>
    public void MakePermanent()
    {
        if (!HasCovers) return;
        var left = Emptied();
        Apply(Focus(now with { Layers = [.. left.OfType<Layer>()] }, left.Take(now.Active + 1).OfType<Layer>().Count() - (left[now.Active] == null ? 0 : 1)));
    }

    /// <summary>Joins everything visible into one background and drops hidden layers.</summary>
    public void MergeAll()
    {
        if (now.Layers.Length > 1) Apply(now with { Layers = [new Layer("Background", Flatten(), Paper: true)], Active = 0 });
    }

    public void SetVisible(int index, bool visible) => SetVisible([index], visible);
    public void SetVisible(IEnumerable<int> which, bool visible) => Edit(which, l => l with { Visible = visible });
    public void SetLocked(IEnumerable<int> which, bool locked) => Edit(which, l => l with { Locked = locked });

    /// <summary>Dragging the opacity slider reports many values; together they are one undo step.</summary>
    public void SetOpacity(double opacity) => Edit(Selection, l => l with { Opacity = opacity }, $"opacity {string.Join(' ', Selection)}");
}
