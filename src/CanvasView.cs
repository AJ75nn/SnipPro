using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

/// <summary>
/// The paper in the editor: shows the document and turns mouse input into elements, selections and edits. 1 unit is 1 image pixel.
/// Everything drawn becomes an element with its own layer. The picked element shows handles and follows the style controls.
/// </summary>
sealed class CanvasView : Canvas
{
    enum Drag { None, Marquee, Lasso, Stroke, Shape, Bend, Rub, MoveElement, ResizeElement, Rotate, ResizeCanvas, RotateCanvas, Band, Guide, TextWidth }

    PaintDocument doc = PaintDocument.Blank(1, 1);
    Tool tool = Tool.Move;

    /// <summary>What is being drawn right now; it joins the document when finished.</summary>
    Mark? drawing;
    /// <summary>The picked elements while they are being dragged, by layer. The document only changes once, on release.</summary>
    Dictionary<int, Mark>? moving;
    bool picked;
    /// <summary>Joins several document changes into one undo step.</summary>
    object? gesture;
    Rect selection = Rect.Empty;
    List<Point>? lasso;
    /// <summary>Live pixels while an eraser or airbrush works, and the layer they replace (-1 for a new one).</summary>
    WriteableBitmap? working;
    int workingLayer;
    TextEntry? entry;
    /// <summary>The layer whose text is being retyped, or -1.</summary>
    int retyping = -1;
    Drag drag;
    int dragHandle;
    Point dragStart, last;
    Color ink;
    Rect newCanvas;
    /// <summary>How far several elements, or the whole picture, are turned by the drag so far.</summary>
    double turning;
    /// <summary>The drag began on a selected area, which is cut out as soon as the mouse really moves.</summary>
    bool lifting;
    /// <summary>The area that was cut out by this drag.</summary>
    (Rect Selection, List<Point>? Lasso)? lifted;
    /// <summary>What the drag can snap to, looked up once when it starts.</summary>
    Snapper? snapper;
    List<SnapLine> snapLines = [];
    /// <summary>Frame drawn over empty paper to pick what it touches.</summary>
    Rect band = Rect.Empty;
    /// <summary>What a click without a drag does on release: drop these layers from the picked ones, or pick this one alone.</summary>
    IReadOnlyList<int>? dropping;
    int narrowing = -1;
    /// <summary>Alt is held: the drag moves a copy. The second is set once that copy exists.</summary>
    bool copying, copied;
    /// <summary>The guide being dragged, and its number or -1 when it comes out of a ruler.</summary>
    Guide? guide;
    int guideIndex = -1;

    public Color Color1 = Colors.Black, Color2 = Colors.White;
    public double StrokeSize = 5, StrokeOpacity = 1;
    public ShapeKind Shape = ShapeKind.Rectangle;
    public Cover Cover;
    public bool Outline = true, Filled;
    public TextStyle Font = new("Segoe UI", 24);
    public readonly Numbering Numbers = new();
    public Aids Aids;

    /// <summary>Selection, picked element or cursor changed.</summary>
    public event Action? StatusChanged;
    /// <summary>Another element was picked; the style controls should show its look.</summary>
    public event Action<Mark>? Picked;
    public event Action<Color, bool>? ColorPicked;
    public event Action<Point, bool>? ZoomClicked;
    public event Action<string>? Hint;

    public Point? Pointer { get; private set; }

    public CanvasView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public PaintDocument Doc
    {
        get => doc;
        set
        {
            Children.Clear();
            entry = null;
            retyping = -1;
            drawing = null;
            moving = null;
            working = null;
            gesture = null;
            selection = Rect.Empty;
            lasso = null;
            drag = Drag.None;
            picked = false;
            doc.Changed -= Refresh;
            doc.FrameChanged -= InvalidateVisual;
            doc = value;
            doc.Changed += Refresh;
            doc.FrameChanged += InvalidateVisual;
            Refresh();
        }
    }

    public Tool Tool
    {
        get => tool;
        set
        {
            if (value == Tool.Number) Numbers.Restart();
            if (tool == value) return;
            Commit();
            if (value is not (Tool.Select or Tool.Lasso)) Deselect();
            // An element stays picked for the tools that can edit it.
            picked = Elements.Count > 0 && (value == Tool.Move || Element is { Image: null } mark && mark.Tool == value);
            tool = value;
            Redraw();
        }
    }

    /// <summary>The picked elements that can be edited, as the document has them.</summary>
    List<(int Index, Mark Mark)> Still => picked ? [.. doc.Selection.Where(i => doc.Seen[i].Free).Select(i => (i, doc.Layers[i].Mark!))] : [];

    /// <summary>The picked elements as they look right now, also in the middle of a drag.</summary>
    public IReadOnlyList<(int Index, Mark Mark)> Elements => moving == null ? Still : [.. moving.Select(m => (m.Key, m.Value))];

    /// <summary>The picked element when it is the only one, or null.</summary>
    public Mark? Element => Elements is [var only] ? only.Mark : null;

    /// <summary>An element is picked, even if it does not show at this moment of a video.</summary>
    public bool HasPick => picked;

    bool playing;
    /// <summary>A video plays, so it looks like the finished one, without anything to grab.</summary>
    public bool Playing { get => playing; set { playing = value; InvalidateVisual(); } }

    /// <summary>Something is being typed or clicked together and is not in the document yet.</summary>
    public bool HasUncommitted => drawing != null || entry != null;
    public bool IsDrawing => drawing != null;
    public bool HasArea => !selection.IsEmpty;
    public Rect SelectionBox => Elements is { Count: > 0 } some ? Around(some) : drawing?.Bounds ?? selection;

    static Rect Around(IEnumerable<(int, Mark Mark)> elements) => elements.Aggregate(Rect.Empty, (all, e) => Rect.Union(all, e.Mark.Bounds));

    void Refresh()
    {
        Width = doc.Width;
        Height = doc.Height;
        // Undo and layer changes can leave a selection hanging outside a smaller picture.
        if (!selection.IsEmpty) selection.Intersect(doc.Area);
        if (selection.IsEmpty || selection.Width < 1 || selection.Height < 1) { selection = Rect.Empty; if (drag != Drag.Lasso) lasso = null; }
        Redraw();
    }

    void Redraw()
    {
        InvalidateVisual();
        StatusChanged?.Invoke();
    }

    /// <summary>Size of one screen pixel in image pixels, to keep frames and handles the same size at any zoom.</summary>
    double Px => LayoutTransform is ScaleTransform { ScaleX: > 0 } t ? 1 / t.ScaleX : 1;

    // ---- Picture -----------------------------------------------------------------------------------------------

    static readonly Brush Checker = MakeChecker();

    static Brush MakeChecker()
    {
        var brush = new DrawingBrush(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))),
                new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xDC)), null, Geometry.Parse("M0,0 H8 V8 H0 Z M8,8 H16 V16 H8 Z")),
            }
        }) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    /// <summary>The angle of the picked element, or of whatever is being turned.</summary>
    public double Angle => drag == Drag.RotateCanvas || Elements.Count > 1 ? turning : Element?.Angle ?? 0;

    protected override void OnRender(DrawingContext dc)
    {
        if (drag == Drag.RotateCanvas) dc.PushTransform(new RotateTransform(turning, doc.Width / 2.0, doc.Height / 2.0));
        Paint(dc);
        if (drag == Drag.RotateCanvas) dc.Pop();
    }

    void Paint(DrawingContext dc)
    {
        var paper = new RectangleGeometry(doc.Area);
        dc.DrawGeometry(Checker, null, paper);
        if (playing) { FilmPainter.Draw(dc, doc, doc.Seen, doc.Time); return; }
        dc.PushClip(paper);
        var layers = new List<Layer>();
        for (int i = 0; i < doc.Layers.Count; i++)
        {
            var layer = doc.Seen[i];
            if (i == retyping) continue;
            if (working != null && workingLayer == i) layer = layer with { Image = working };
            else if (moving != null && moving.TryGetValue(i, out var live)) layer = layer with { Mark = live };
            layers.Add(layer);
        }
        if (working != null && workingLayer < 0) layers.Add(new Layer("", working));
        if (drawing != null) layers.Add(new Layer("", null, drawing));
        PaintDocument.Draw(dc, doc.Area, layers);
        if (doc.Film != null)
        {
            FilmPainter.DrawClicks(dc, doc, doc.Time);
            FilmPainter.DrawKeys(dc, doc, doc.Time);
            foreach (var layer in layers) if (layer is { Visible: true, Mark: { IsFocus: true } zoom }) DrawFocus(dc, zoom.Frame);
        }
        dc.Pop();
        DrawGuides(dc);

        if (drag is Drag.Stroke or Drag.Rub or Drag.Shape || entry != null) return;
        if (drawing != null) drawing.DrawHandles(dc, Px, knob: false);
        else if (Elements is { Count: > 0 } elements) DrawPicked(dc, elements);
        else if (HasArea || lasso is { Count: > 1 })
        {
            if (lasso is { Count: > 1 })
            {
                var outline = LassoShape();
                dc.DrawGeometry(null, new Pen(Brushes.Black, Px), outline);
                dc.DrawGeometry(null, new Pen(Brushes.White, Px) { DashStyle = new DashStyle([4, 4], 0) }, outline);
            }
            bool ready = drag is not (Drag.Marquee or Drag.Lasso);
            if (HasArea && drag != Drag.Lasso) Box.DrawFrame(dc, selection, Px, handles: ready);
            if (HasArea && ready) Box.DrawKnob(dc, selection, Px);
        }
        else if (drag != Drag.Band && doc.Film == null)
        {
            if (drag == Drag.ResizeCanvas) Box.DrawFrame(dc, newCanvas, Px, handles: false);
            var edges = Edges(drag == Drag.ResizeCanvas ? newCanvas : doc.Area);
            foreach (var h in Box.Handles(edges))
                dc.DrawRoundedRectangle(Brushes.White, new Pen(Brushes.Gray, Px), new Rect(h.X - 4 * Px, h.Y - 4 * Px, 8 * Px, 8 * Px), 2 * Px, 2 * Px);
            if (drag != Drag.ResizeCanvas) Box.DrawKnob(dc, edges, Px);
        }
    }

    static readonly Brush Accent = Box.Accent, GuideInk = new SolidColorBrush(Color.FromRgb(0x00, 0xB4, 0xE6)), SnapInk = new SolidColorBrush(Color.FromRgb(0xFF, 0x2D, 0x92));

    /// <summary>The area a video zooms in on. Only the editor shows it.</summary>
    void DrawFocus(DrawingContext dc, Rect box)
    {
        dc.DrawRectangle(null, new Pen(Brushes.White, 3 * Px), box);
        dc.DrawRectangle(null, new Pen(Accent, 2 * Px) { DashStyle = new DashStyle([4, 2], 0) }, box);
    }

    /// <summary>One element shows its own handles. Several get a thin frame each and share one big frame that scales them together.</summary>
    void DrawPicked(DrawingContext dc, IReadOnlyList<(int Index, Mark Mark)> elements)
    {
        if (elements is [var only]) { only.Mark.DrawHandles(dc, Px); return; }
        // While they are turned, the frames they had before turn with them.
        bool turned = drag == Drag.Rotate && moving != null;
        if (turned) elements = Still;
        var box = Around(elements);
        if (turned) dc.PushTransform(new RotateTransform(turning, Mark.Middle(box).X, Mark.Middle(box).Y));
        foreach (var (_, mark) in elements) dc.DrawRectangle(null, new Pen(Accent, Px), mark.Bounds);
        Box.DrawFrame(dc, box, Px, handles: false);
        foreach (var corner in Box.Handles(box).Where((_, i) => i % 2 == 0)) Box.DrawHandle(dc, corner, Px);
        Box.DrawKnob(dc, box, Px);
        if (turned) dc.Pop();
    }

    /// <summary>Guides run across the whole view, also beside the paper. On top come the lines of whatever snaps right now.</summary>
    void DrawGuides(DrawingContext dc)
    {
        double far = 5000 * Px;
        void Line(Guide g, bool dim = false)
        {
            if (dim) dc.PushOpacity(0.4);
            dc.DrawLine(new Pen(GuideInk, Px), g.Vertical ? new Point(g.At, -far) : new Point(-far, g.At), g.Vertical ? new Point(g.At, doc.Height + far) : new Point(doc.Width + far, g.At));
            if (dim) dc.Pop();
        }
        if (Aids.HasFlag(Aids.Guides)) for (int i = 0; i < doc.Guides.Count; i++) if (guide == null || i != guideIndex) Line(doc.Guides[i]);
        if (guide != null) Line(guide, dim: !OnPaper(guide));

        var pen = new Pen(SnapInk, Px);
        foreach (var (from, to, gap) in snapLines)
        {
            dc.DrawLine(pen, from, to);
            if (!gap) continue;
            // Little end marks make a gap look like a measure.
            var end = from.X == to.X ? new Vector(4 * Px, 0) : new Vector(0, 4 * Px);
            dc.DrawLine(pen, from - end, from + end);
            dc.DrawLine(pen, to - end, to + end);
        }
        if (!band.IsEmpty) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x28, 0x4C, 0x6F, 0xFF)), new Pen(Accent, Px), band);
    }

    bool OnPaper(Guide g) => g.At >= 0 && g.At <= (g.Vertical ? doc.Width : doc.Height);

    /// <summary>The grips that change the size of the paper sit just outside it, so they are not in the way of drawing.</summary>
    Rect Edges(Rect paper) => Rect.Inflate(paper, 7 * Px, 7 * Px);

    int EdgeAt(Point p) => Elements.Count > 0 || HasArea || drawing != null || doc.Film != null ? -1 : Box.GripAt(Edges(doc.Area), p, Px);

    Geometry LassoShape() => new PathGeometry([new PathFigure(lasso![0], [new PolyLineSegment(lasso.Skip(1), true)], true)]);

    Geometry SelectionShape() => lasso != null ? LassoShape() : new RectangleGeometry(selection);

    // ---- Picked element ----------------------------------------------------------------------------------------

    /// <summary>Picks the element of a layer, or nothing when the layer holds pixels.</summary>
    public void Pick(int index) => Pick([index]);

    /// <summary>Picks several layers. The style controls show the look of the active one.</summary>
    public void Pick(IEnumerable<int> which, int? active = null)
    {
        doc.Select(which, active);
        picked = doc.Selection.Any(i => doc.Layers[i].Mark != null);
        if (picked) { selection = Rect.Empty; lasso = null; }
        if (picked && doc.Active.Mark is { } mark) Picked?.Invoke(mark);
        Redraw();
    }

    public void PickAll()
    {
        Commit();
        if (Enumerable.Range(0, doc.Layers.Count).Where(i => doc.Seen[i].Free).ToList() is { Count: > 0 } all) Pick(all);
    }

    void Unpick()
    {
        picked = false;
        Redraw();
    }

    void AddElement(Mark mark, bool pick, string? name = null)
    {
        // A zoom goes right above the video, so that drawings on it can still be picked.
        doc.Add(mark, name, gesture, mark.IsFocus ? 1 : null);
        gesture = null;
        picked = pick;
        Redraw();
    }

    /// <summary>Finishes whatever is being typed or clicked together.</summary>
    public void Commit()
    {
        entry?.Commit();
        if (drawing == null) return;
        var mark = drawing;
        drawing = null;
        if (mark.Points.Count > 1) AddElement(mark, pick: true);
    }

    /// <summary>Drops what is being drawn, or else unpicks. True when there was something to cancel.</summary>
    public bool Cancel()
    {
        if (drawing != null) drawing = null;
        else if (moving != null || guide != null || lifting || drag is Drag.Band or Drag.ResizeCanvas or Drag.RotateCanvas)
        {
            bool undo = copied || lifted != null;
            var area = lifted;
            EndDrag();
            gesture = null;
            drag = Drag.None;
            ReleaseMouseCapture();
            if (undo) doc.Undo();
            if (area is { } cut) (picked, selection, lasso) = (false, cut.Selection, cut.Lasso);
        }
        else if (picked) { picked = false; LetGo(); }
        else if (HasArea) Deselect();
        else return false;
        Redraw();
        return true;
    }

    void Deselect()
    {
        selection = Rect.Empty;
        lasso = null;
        Redraw();
    }

    /// <summary>Forgets everything that belongs to a single drag.</summary>
    void EndDrag()
    {
        moving = null;
        snapper = null;
        snapLines = [];
        band = Rect.Empty;
        dropping = null;
        narrowing = -1;
        copying = copied = lifting = false;
        lifted = null;
        turning = 0;
        guide = null;
        guideIndex = -1;
    }

    /// <summary>A key took away what the mouse holds, so the rest of that drag does nothing.</summary>
    void LetGo()
    {
        if (drag is not (Drag.MoveElement or Drag.ResizeElement or Drag.Rotate)) return;
        EndDrag();
        gesture = null;
        drag = Drag.None;
    }

    /// <summary>Applies the current colours, thickness and font to the picked elements and to text being typed.</summary>
    /// <param name="change">Changes only one property, so that picked elements which differ otherwise stay different. Leave it out to set everything.</param>
    /// <param name="what">The property; repeated changes of the same one are a single undo step.</param>
    /// <param name="fits">Tells which elements have that property. The others are left alone.</param>
    public void ApplyStyle(Action<Mark>? change = null, string what = "", Func<Mark, bool>? fits = null)
    {
        bool Fits(Mark m) => m.Image == null && fits?.Invoke(m) != false;
        if (entry != null) { if (Fits(entry.Mark)) entry.Change(change ?? Styled); }
        else if (drawing is { Tool: Tool.Shape }) Styled(drawing);
        else ChangeAll(m => Fits(m) ? m.Edited(change ?? Styled) : m, $"style {what}");
        Redraw();
    }

    /// <summary>Changes all picked elements in one undo step.</summary>
    void ChangeAll(Func<Mark, Mark> change, string? repeat = null)
    {
        var changed = Still.Select(e => (e.Index, Old: e.Mark, New: change(e.Mark))).Where(e => e.New != e.Old).ToDictionary(e => e.Index, e => e.New);
        if (changed.Count > 0) doc.Change(changed, repeat == null ? null : $"{repeat} {string.Join(' ', changed.Keys)}");
    }

    void Styled(Mark mark)
    {
        mark.Color = Color1;
        mark.Opacity = StrokeOpacity;
        if (mark.IsText) mark.Font = Font;
        // A dot's size comes from its handles, because the slider's range would make it tiny.
        if (!mark.IsNumber && !mark.IsText) mark.Size = StrokeSize;
        if (mark.Tool != Tool.Shape) return;
        mark.Outline = Outline || !Filled;
        mark.Fill = Filled ? Color2 : null;
    }

    /// <summary>Opens the text of an element, or the label of a dot, for typing.</summary>
    void Retype(int index)
    {
        Pick(index);
        var mark = doc.Active.Mark!;
        retyping = index;
        entry = new TextEntry(this, mark, Px, typed =>
        {
            entry = null;
            retyping = -1;
            if (typed is { Text: "" }) { if (mark.IsText) DeleteLayers(); }
            else if (typed != null)
            {
                doc.Change(index, mark.IsText ? typed : mark.With(m => m.Text = typed.Text.Trim()));
                Picked?.Invoke(doc.Layers[index].Mark!);
            }
            Redraw();
        });
        Redraw();
    }

    // ---- Selected area -----------------------------------------------------------------------------------------

    public void SelectAll()
    {
        Commit();
        picked = false;
        lasso = null;
        selection = doc.Area;
        Redraw();
    }

    BitmapSource Cut(BitmapSource from)
    {
        var shape = SelectionShape();
        return Imaging.Render((int)selection.Width, (int)selection.Height, dc =>
        {
            dc.PushTransform(new TranslateTransform(-selection.X, -selection.Y));
            dc.PushClip(shape);
            dc.DrawImage(from, doc.Area);
        });
    }

    /// <summary>The layer an area is cut from, or -1 with a hint when there is none.</summary>
    int CutLayer()
    {
        if (doc.Film != null) { Hint?.Invoke(T("Crop the video to this area, or hide it with the redact tool.")); return -1; }
        int layer = doc.PixelLayer;
        if (layer >= 0 && doc.Layers[layer] is { Visible: true, Locked: false }) return layer;
        Hint?.Invoke(layer < 0 ? T("There is no picture layer to cut from.") : doc.Layers[layer].Locked ? Locked(layer) : T("“{0}” is hidden. Show it first.", NameOf(doc.Layers[layer])));
        return -1;
    }

    string Locked(int layer) => T("“{0}” is locked. Unlock it first.", NameOf(doc.Layers[layer]));

    /// <summary>Cuts the selected area out of its layer and makes it an element. False when there is nothing to cut from.</summary>
    bool Lift()
    {
        int layer = CutLayer();
        if (layer < 0) return false;
        var piece = Mark.Picture(Cut(doc.RedactedPixelsOf(layer)), selection.TopLeft);
        var shape = SelectionShape();
        lifted = (selection, lasso);
        selection = Rect.Empty;
        lasso = null;
        gesture = new object();
        doc.Clear(layer, shape, Color2, gesture);
        doc.Add(piece, "Cutout", gesture);
        picked = true;
        return true;
    }

    /// <summary>The picked elements as a picture of their own, or null.</summary>
    public PaintDocument? CopyElements() => Elements is { Count: > 0 } some && CoversOver(some).Count == 0 ? doc.Excerpt([.. some.Select(e => e.Index)]) : null;

    /// <summary>The redacted areas that hide something of these elements, picked themselves or not. Copied without them, it would be out in the open.</summary>
    List<int> CoversOver(IReadOnlyList<(int Index, Mark Mark)> elements) => [.. Enumerable.Range(0, doc.Layers.Count).Where(i => doc.Seen[i] is { Visible: true, Mark: { IsCover: true } cover }
        && elements.Any(e => e.Index < i && !e.Mark.IsCover && e.Mark.Extent.IntersectsWith(cover.Extent)))];

    /// <summary>The picked element, the selected area as seen, or the whole picture.</summary>
    public BitmapSource Copy()
    {
        Commit();
        if (Elements is { Count: > 0 } elements)
        {
            var box = Rect.Empty;
            foreach (var (_, mark) in elements) box.Union(mark.Extent);
            var alone = Imaging.Render((int)Math.Ceiling(box.Width), (int)Math.Ceiling(box.Height), dc =>
            {
                dc.PushTransform(new TranslateTransform(-box.X, -box.Y));
                foreach (int i in elements.Select(e => e.Index).Union(CoversOver(elements)).Order()) PaintDocument.Draw(dc, doc.Area, doc.Seen, i);
            });
            return Imaging.Trim(alone)?.Image ?? alone;
        }
        return HasArea ? Cut(doc.Flatten()) : doc.Flatten();
    }

    /// <summary>Deletes the picked elements, or empties the selected area.</summary>
    public void Delete()
    {
        if (drawing != null) { drawing = null; Redraw(); }
        else if (picked) DeleteLayers();
        else if (HasArea && CutLayer() is >= 0 and var layer)
        {
            var shape = SelectionShape();
            Deselect();
            doc.Clear(layer, shape, Color2);
        }
    }

    /// <summary>Deletes the picked layers.</summary>
    public void DeleteLayers()
    {
        if (doc.Selection.All(i => doc.Layers[i].Locked)) { Hint?.Invoke(Locked(doc.ActiveIndex)); return; }
        if (doc.Film != null && doc.Selection.Any(i => doc.Layers[i].Paper)) { Hint?.Invoke(T("The video itself can't be deleted here. Cut out parts of it in the timeline.")); return; }
        picked = false;
        LetGo();
        if (doc.Layers.Count > 1) doc.DeleteLayer();
        else Hint?.Invoke(T("The last layer can't be deleted."));
    }

    /// <summary>Copies the picked layers and picks the copies.</summary>
    public void Duplicate()
    {
        Commit();
        doc.DuplicateLayer();
        Pick(doc.Selection, doc.ActiveIndex);
    }

    /// <summary>Adds a picture as an element. The paper grows when it is bigger.</summary>
    public void Paste(BitmapSource image, Point at, string? name = null)
    {
        Commit();
        Deselect();
        // The size of a video is fixed.
        double fits = Math.Min((double)doc.Width / image.PixelWidth, (double)doc.Height / image.PixelHeight);
        if (doc.Film != null && fits < 1) image = Imaging.Scale(image, Math.Max(1, (int)(image.PixelWidth * fits)), Math.Max(1, (int)(image.PixelHeight * fits)));
        int width = Math.Max(doc.Width, image.PixelWidth), height = Math.Max(doc.Height, image.PixelHeight);
        gesture = new object();
        if (width > doc.Width || height > doc.Height) doc.ResizeCanvas(width, height, Color2, gesture);
        AddElement(Mark.Picture(image, new Point(Math.Clamp(Math.Round(at.X), 0, width - image.PixelWidth), Math.Clamp(Math.Round(at.Y), 0, height - image.PixelHeight))), pick: true, name);
    }

    /// <summary>Adds copied elements where they were, or at the given point when that is not on this paper.</summary>
    public void Paste(IReadOnlyList<Layer> elements, Point at) => AddLayers(elements, Around(elements).IntersectsWith(doc.Area) ? default : Rounded(at - Around(elements).TopLeft));

    /// <summary>Adds a snip and everything drawn on it, each as its own element. The paper grows when it is bigger.</summary>
    public void AddSnip(IReadOnlyList<Layer> parts, Point at)
    {
        Commit();
        var box = Around(parts.Where(l => l.Mark!.IsPicture));
        int width = Math.Max(doc.Width, (int)box.Width), height = Math.Max(doc.Height, (int)box.Height);
        var step = new object();
        if (width > doc.Width || height > doc.Height) doc.ResizeCanvas(width, height, Color2, step);
        AddLayers(parts, Rounded(new Point(Math.Clamp(at.X, 0, width - box.Width), Math.Clamp(at.Y, 0, height - box.Height)) - box.TopLeft), step);
    }

    static Rect Around(IEnumerable<Layer> layers) => Around(layers.Select(l => (0, l.Mark!)));
    static Vector Rounded(Vector v) => new(Math.Round(v.X), Math.Round(v.Y));

    void AddLayers(IReadOnlyList<Layer> layers, Vector by, object? step = null)
    {
        Commit();
        // Only videos can zoom.
        if (doc.Film == null) layers = [.. layers.Where(l => l.Mark is not { IsFocus: true })];
        if (layers.Count == 0) return;
        Deselect();
        // Exactly on top of the same thing it would look as if nothing had happened.
        var first = layers[0].Mark!.Bounds.TopLeft;
        while (doc.Marks.Any(m => (m.Bounds.TopLeft - first - by).Length < 1)) by += new Vector(16, 16);
        doc.Paste(layers, by, step);
        Pick(doc.Selection, doc.ActiveIndex);
    }

    /// <summary>Moves the picked elements by keyboard.</summary>
    public void Nudge(Vector by) => ChangeAll(m => m.Moved(by), "nudge");

    // ---- Arranging ---------------------------------------------------------------------------------------------

    /// <summary>The picked elements as things to line up. A whole group is one of them.</summary>
    List<(int[] Layers, Rect Box)> Units()
    {
        var still = Still.ToDictionary(e => e.Index, e => e.Mark);
        return [.. doc.Units([.. still.Keys]).Select(u => (u, Around(u.Select(i => (i, still[i])))))];
    }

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
        Commit();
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
        Commit();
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
        if (Elements.Count == 0) return;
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

    /// <summary>Crops the whole picture to the selected area or picked element.</summary>
    public void Crop()
    {
        Commit();
        var box = SelectionBox;
        var r = box.IsEmpty ? Int32Rect.Empty : Box.ToPixels(box, doc.Width, doc.Height);
        // Videos have even sides, and not too small ones.
        if (doc.Film != null) r = new Int32Rect(r.X, r.Y, r.Width & ~1, r.Height & ~1);
        if (r.IsEmpty || doc.Film != null && (r.Width < Recorder.MinSide || r.Height < Recorder.MinSide)) return;
        Deselect();
        doc.Crop(r);
    }

    /// <summary>Crops only the active layer to the selected area.</summary>
    public void TrimLayer()
    {
        if (!HasArea || CutLayer() is not (>= 0 and var layer)) return;
        var shape = SelectionShape();
        Deselect();
        doc.Trim(layer, shape);
        Pick(layer);
    }

    /// <summary>Turns the picked elements or selected area, or the whole picture when nothing is selected.</summary>
    public void Turn(Turn turn)
    {
        Commit();
        if (Elements.Count == 0 && HasArea && !Lift()) return;
        if (Element is { } mark) doc.Change(Still[0].Index, mark.Turned(turn), gesture);
        else if (Elements.Count > 1)
        {
            // Several turn around their common middle.
            var box = SelectionBox;
            var turned = turn is SnipPro.Turn.Left or SnipPro.Turn.Right ? new Size(box.Height, box.Width) : box.Size;
            var to = new Vector(Math.Round(box.X + (box.Width - turned.Width) / 2), Math.Round(box.Y + (box.Height - turned.Height) / 2));
            ChangeAll(m => m.Moved(-(Vector)box.TopLeft).Turned(turn, box.Width, box.Height).Moved(to));
        }
        else if (doc.Film == null) doc.Turn(turn);
        gesture = null;
    }

    // ---- Mouse -------------------------------------------------------------------------------------------------

    static Point Pixel(Point p) => new(Math.Floor(p.X), Math.Floor(p.Y));

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right) || e.Handled || drag != Drag.None) return;
        e.Handled = true;
        Focus();
        var p = e.GetPosition(this);
        // The move tool has no use for a second colour, so its right button opens the menu.
        if (e.ChangedButton == MouseButton.Right && tool == Tool.Move && entry == null) PickForMenu(p);
        else Press(p, e.ChangedButton == MouseButton.Right, e.ClickCount, Keyboard.Modifiers);
        if (drag != Drag.None) CaptureMouse();
    }

    void PickForMenu(Point p)
    {
        int hit = doc.ElementAt(p, 5 * Px);
        if (hit < 0) Unpick();
        else if (!picked || !doc.Selection.Contains(hit)) Pick(doc.UnitOf(hit), hit);
    }

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);
        // With the drawing tools the right button draws. The text box has a menu of its own.
        if (e.Source is not TextBox && (tool != Tool.Move || !picked)) e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        Pointer = doc.Area.Contains(p) ? Pixel(p) : null;
        if (drag == Drag.None)
        {
            Cursor = CursorAt(p);
            StatusChanged?.Invoke();
        }
        else MoveTo(p, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (drag == Drag.None) return;
        ReleaseMouseCapture();
        Release();
    }

    /// <summary>Something else took the mouse, such as a dialog or Alt+Tab: finish as if the button was released.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Pointer = null;
        StatusChanged?.Invoke();
    }

    /// <summary>Mouse button pressed at a point of the picture.</summary>
    /// <param name="keys">Shift or Ctrl add to what is picked, Alt drags a copy.</param>
    public void Press(Point p, bool right = false, int clicks = 1, ModifierKeys keys = ModifierKeys.None)
    {
        EndDrag();
        bool typing = entry != null;
        entry?.Commit();
        ink = right ? Color2 : Color1;
        dragStart = last = p;
        Begin(p, right, typing, clicks, keys);
        Redraw();
    }

    void Begin(Point p, bool right, bool typing, int clicks, ModifierKeys keys)
    {
        var at = Pixel(p);
        if (drawing is { Closed: false })
        {
            // Clicking on the first corner, or double-clicking, closes the polygon.
            if (clicks > 1 || (p - drawing.Points[0]).Length < 8 * Px) { drawing.Closed = true; Styled(drawing); Commit(); }
            else { drawing.Points.Add(SnapPoint(at, keys.HasFlag(ModifierKeys.Control))); drag = Drag.Shape; }
            return;
        }
        if (drawing is { Shape: ShapeKind.Curve })
        {
            drawing.Points.Add(at);
            drag = Drag.Bend;
            return;
        }
        if ((dragHandle = GripAt(p)) >= 0)
        {
            lifting = Elements.Count == 0;
            drag = dragHandle == Box.Knob ? Drag.Rotate : Drag.ResizeElement;
            return;
        }
        // The click that ends typing does nothing else.
        if (typing) return;
        if ((guideIndex = GuideAt(p)) >= 0) { guide = doc.Guides[guideIndex]; drag = Drag.Guide; return; }
        if ((dragHandle = EdgeAt(p)) >= 0) { drag = dragHandle == Box.Knob ? Drag.RotateCanvas : Drag.ResizeCanvas; newCanvas = doc.Area; return; }

        int hit = GrabAt(p);
        if (hit >= 0)
        {
            var element = doc.Layers[hit].Mark!;
            if (clicks > 1 && (element.IsText || element.IsNumber)) Retype(hit);
            else
            {
                if (tool == Tool.Move) PickAt(hit, (keys & (ModifierKeys.Shift | ModifierKeys.Control)) != 0); else Pick(hit);
                copying = keys.HasFlag(ModifierKeys.Alt);
                drag = Drag.MoveElement;
            }
            return;
        }
        if (tool == Tool.Move)
        {
            if ((keys & (ModifierKeys.Shift | ModifierKeys.Control)) == 0) picked = false;
            drag = Drag.Band;
            return;
        }
        picked = false;

        if (tool is Tool.Select or Tool.Lasso)
        {
            if (HasArea && selection.Contains(p))
            {
                lifting = true;
                drag = Drag.MoveElement;
                return;
            }
            Deselect();
            drag = tool == Tool.Select ? Drag.Marquee : Drag.Lasso;
            if (tool == Tool.Lasso) lasso = [p];
            return;
        }
        if (!doc.Area.Contains(p)) return;
        switch (tool)
        {
            case Tool.Picker:
                int pixel = Imaging.Pixels(Imaging.Crop(doc.Flatten(), new Int32Rect((int)at.X, (int)at.Y, 1, 1)))[0];
                // Fully see-through pixels have no colour worth picking.
                if (pixel >>> 24 != 0) ColorPicked?.Invoke(Color.FromRgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel), right);
                break;
            case Tool.Zoom:
                ZoomClicked?.Invoke(p, !right);
                break;
            case Tool.Fill:
                doc.Fill(at + new Vector(.5, .5), Color.FromArgb((byte)Math.Round(StrokeOpacity * 255), ink.R, ink.G, ink.B), 0);
                break;
            case Tool.Text:
                entry = new TextEntry(this, new Mark { Tool = Tool.Text, Color = ink, Font = Font, Opacity = StrokeOpacity, Points = [at] }, Px, typed =>
                {
                    entry = null;
                    if (typed != null)
                    {
                        AddElement(typed, pick: true);
                        Picked?.Invoke(typed);
                    }
                    Redraw();
                });
                drag = Drag.TextWidth;
                break;
            case Tool.Number:
                AddElement(Mark.Dot(Numbers.Take(doc.Marks), at, DotSize, ink, StrokeOpacity, Numbers.Series), pick: true);
                drag = Drag.MoveElement;
                break;
            case Tool.Eraser:
                BeginErase(p);
                break;
            case Tool.Airbrush:
                working = new WriteableBitmap(Imaging.Render(doc.Width, doc.Height, _ => { }));
                workingLayer = -1;
                drag = Drag.Rub;
                Rub(p);
                break;
            case Tool.Shape:
                at = SnapPoint(at, keys.HasFlag(ModifierKeys.Control));
                drawing = new Mark { Tool = Tool.Shape, Shape = Shape, Points = [at, at], Closed = Shape != ShapeKind.Polygon };
                Styled(drawing);
                drawing.Color = ink;
                if (Filled && right) drawing.Fill = Color1;
                drag = Drag.Shape;
                break;
            case Tool.Redact:
                drawing = Mark.Redaction(Cover, SnapPoint(at, keys.HasFlag(ModifierKeys.Control)));
                drag = Drag.Shape;
                break;
            case Tool.Focus:
                drawing = new Mark { Tool = Tool.Focus, Shape = ShapeKind.Rectangle, Points = [at, at] };
                drag = Drag.Shape;
                break;
            case Tool.Pencil or Tool.Brush or Tool.Calligraphy or Tool.Highlighter:
                drawing = new Mark { Tool = tool, Color = ink, Size = StrokeSize, Opacity = StrokeOpacity, Points = [StrokePoint(p)] };
                drag = Drag.Stroke;
                break;
        }
    }

    /// <summary>The layer whose element a press takes hold of, or -1. Drawing tools grab only the picked element, so they can also draw over others. The move tool grabs anything.</summary>
    int GrabAt(Point p) => tool switch
    {
        Tool.Move => doc.ElementAt(p, 5 * Px),
        Tool.Text => doc.ElementAt(p, 0) is >= 0 and var t && doc.Layers[t].Mark!.IsText ? t : -1,
        Tool.Number => doc.ElementAt(p, 0) is >= 0 and var n && doc.Layers[n].Mark!.IsNumber ? n : -1,
        // These work on what lies under them, picked or not.
        Tool.Airbrush or Tool.Eraser or Tool.Fill or Tool.Picker or Tool.Zoom => -1,
        _ => Element?.Hit(p, 3 * Px) == true ? doc.ActiveIndex : -1,
    };

    /// <summary>A click with the move tool. A member of a group picks the whole group first, and on a second click itself.</summary>
    void PickAt(int hit, bool add)
    {
        var unit = doc.UnitOf(hit);
        bool already = picked && doc.Selection.Contains(hit);
        // What a click takes away is only decided on release, because it can also be the start of a drag of all.
        if (already && add) dropping = unit;
        else if (already) narrowing = hit;
        else Pick(add && picked ? doc.Selection.Concat(unit) : unit, hit);
    }

    /// <summary>Handle of the picked elements or the selected area at a point, or -1. Several elements only have corners.</summary>
    int GripAt(Point p) => Elements switch
    {
        [] => HasArea ? Box.GripAt(selection, p, Px) : -1,
        [var only] => only.Mark.HandleAt(p, Px),
        var some => Box.GripAt(Around(some), p, Px) is var corner && corner % 2 == 0 ? corner : -1,
    };

    int GuideAt(Point p) => tool == Tool.Move && Aids.HasFlag(Aids.Guides) ? doc.Guides.ToList().FindIndex(g => Math.Abs((g.Vertical ? p.X : p.Y) - g.At) <= 4 * Px) : -1;

    /// <summary>Starts pulling a new guide out of a ruler.</summary>
    public void PullGuide(bool vertical)
    {
        Commit();
        EndDrag();
        guide = new Guide(vertical, -1);
        drag = Drag.Guide;
    }

    Snapper MakeSnapper()
    {
        var own = drag is Drag.MoveElement or Drag.ResizeElement ? doc.Selection : [];
        // The paper itself has nothing to line up with on its own old edges.
        bool toPicture = Aids.HasFlag(Aids.SnapToPicture) && drag != Drag.ResizeCanvas;
        double[] Lines(bool vertical, double size) =>
        [
            .. toPicture ? new[] { 0, size / 2, size } : [],
            .. Aids.HasFlag(Aids.SnapToGuides | Aids.Guides) && drag != Drag.Guide ? doc.Guides.Where(g => g.Vertical == vertical).Select(g => g.At) : [],
        ];
        var others = Aids.HasFlag(Aids.SnapToObjects) ? doc.Seen.Where((l, i) => l is { Visible: true, Mark: not null } && !own.Contains(i)).Select(l => l.Mark!.Bounds) : [];
        return new Snapper([.. others], Lines(true, doc.Width), Lines(false, doc.Height), doc.Area.Size, 6 * Px);
    }

    /// <summary>Lets one step of a drag snap and shows the lines, unless Ctrl keeps it free.</summary>
    Vector Snap(bool free, Func<Snapper, (Vector By, List<SnapLine> Lines)> pull)
    {
        snapLines = [];
        if (free || (Aids & (Aids.SnapToObjects | Aids.SnapToGuides | Aids.SnapToPicture)) == 0) return default;
        (var by, snapLines) = pull(snapper ??= MakeSnapper());
        return by;
    }

    Point SnapPoint(Point p, bool free) => p + Snap(free, s => s.Pull(p));

    /// <summary>Dots start readable at any slider setting.</summary>
    double DotSize => 24 + StrokeSize * 2;

    /// <summary>The eraser works on whatever it touches first: an element, or else the pixels below.</summary>
    void BeginErase(Point p)
    {
        int layer = doc.ElementAt(p, StrokeSize / 2);
        if (layer < 0) layer = CutLayer();
        if (layer < 0) return;
        // A half erased one would be an ordinary picture that nobody recognises as hiding something.
        if (doc.Layers[layer].Mark is { IsCover: true }) { Hint?.Invoke(T("Redacted areas can't be erased. Make them smaller or delete them.")); return; }
        if (doc.Layers[layer].Mark is { Image: null }) Hint?.Invoke(T("“{0}” is partly erased now. You can still move it, but no longer edit its text, shape or color. Undo brings that back.", NameOf(doc.Layers[layer])));
        doc.ActiveIndex = layer;
        working = new WriteableBitmap(doc.PixelsOf(layer));
        workingLayer = layer;
        drag = Drag.Rub;
        Rub(p);
    }

    /// <summary>The pencil works on whole pixels, so thin lines stay sharp and single dots hit exactly one pixel.</summary>
    Point StrokePoint(Point p) => tool != Tool.Pencil ? p : Pixel(p) + (StrokeSize % 2 == 1 ? new Vector(.5, .5) : new Vector());

    void Rub(Point p)
    {
        if (workingLayer >= 0) Imaging.Erase(working!, last, p, StrokeSize, Imaging.Premultiplied(doc.Behind(workingLayer, Color2)));
        else Imaging.Spray(working!, p, StrokeSize, ink, StrokeOpacity);
    }

    /// <summary>Mouse moved with the button held.</summary>
    /// <param name="free">Ctrl is held: nothing snaps.</param>
    public void MoveTo(Point p, bool shift = false, bool free = false)
    {
        var by = Pixel(p) - Pixel(dragStart);
        if (lifting)
        {
            if (by.Length < 3 * Px) return;
            lifting = false;
            if (!Lift()) { drag = Drag.None; return; }
        }
        switch (drag)
        {
            case Drag.None:
                return;
            case Drag.Marquee:
                var box = Rect.Intersect(new Rect(dragStart, shift ? Mark.Constrain(dragStart, p, ShapeKind.Rectangle) : p), doc.Area);
                selection = !box.IsEmpty && Box.ToPixels(box, doc.Width, doc.Height) is { IsEmpty: false } r ? r.ToRect() : Rect.Empty;
                break;
            case Drag.Lasso:
                lasso!.Add(new Point(Math.Clamp(p.X, 0, doc.Width), Math.Clamp(p.Y, 0, doc.Height)));
                break;
            case Drag.Rub:
                Rub(p);
                break;
            case Drag.Stroke when shift:
                drawing!.Points = [drawing.Points[0], StrokePoint(Mark.Constrain(drawing.Points[0], p, ShapeKind.Line))];
                break;
            case Drag.Stroke:
                var next = StrokePoint(p);
                if (next != drawing!.Points[^1]) drawing.Points.Add(next);
                break;
            case Drag.Shape when drawing!.IsFocus:
                // It has the shape of the video from the start, so it shows exactly what will be seen.
                var way = p - drawing.Points[0];
                double part = Math.Max(Math.Abs(way.X) / doc.Width, Math.Abs(way.Y) / doc.Height);
                drawing.Points[1] = Pixel(drawing.Points[0] + new Vector((way.X < 0 ? -1 : 1) * part * doc.Width, (way.Y < 0 ? -1 : 1) * part * doc.Height));
                break;
            case Drag.Shape:
                drawing!.Points[^1] = shift ? Mark.Constrain(drawing.Points[^2], Pixel(p), drawing.Shape) : SnapPoint(Pixel(p), free);
                break;
            case Drag.Bend:
                drawing!.Points[2] = Pixel(p);
                break;
            case Drag.MoveElement:
                // A shaky click must not shift anything.
                if (moving == null && by.Length < 3 * Px) break;
                if (copying)
                {
                    (copying, copied, gesture) = (false, true, new object());
                    doc.Duplicate(default, gesture);
                }
                bool sideways = !shift || Math.Abs(by.X) > Math.Abs(by.Y), upright = !shift || !sideways;
                by = new Vector(sideways ? by.X : 0, upright ? by.Y : 0);
                by += Snap(free, s => s.Move(Rect.Offset(Around(Still), by), sideways, upright));
                moving = Still.ToDictionary(e => e.Index, e => e.Mark.Moved(by));
                break;
            case Drag.ResizeElement when Still is [var (index, mark)]:
                if (mark.HasPointHandles) { if (!shift) by += Snap(free, s => s.Pull(mark.Points[dragHandle] + by)); }
                else if (!free && mark.Angle == 0) Snap(free, s => { var (snapped, lines) = s.Resize(mark.Bounds, dragHandle, by, mark.KeepsRatio(shift)); by = snapped; return (default, lines); });
                moving = new() { [index] = mark.DragHandle(dragHandle, by, shift) };
                break;
            case Drag.ResizeElement:
                // Several scale together and always keep their proportions.
                var old = Around(Still);
                Snap(free, s => { var (snapped, lines) = s.Resize(old, dragHandle, by, true); by = snapped; return (default, lines); });
                var size = Box.Resize(old, dragHandle, by, keepRatio: true);
                double scale = old.Width > 0 ? size.Width / old.Width : size.Height / old.Height;
                moving = Still.ToDictionary(e => e.Index, e => e.Mark.Moved(-(Vector)old.TopLeft).Scaled(scale, scale).Moved((Vector)size.TopLeft));
                break;
            case Drag.Rotate when Still is [var (at, one)]:
                moving = new() { [at] = one.TurnedByKnob(dragStart, p, shift, free) };
                break;
            case Drag.Rotate:
                var middle = Mark.Middle(Around(Still));
                turning = Box.Turning(middle, dragStart, p, 0, shift, free);
                moving = Still.ToDictionary(e => e.Index, e => e.Mark.Rotated(turning, middle));
                break;
            case Drag.RotateCanvas:
                turning = Box.Turning(Mark.Middle(doc.Area), dragStart, p, 0, shift, free);
                break;
            case Drag.TextWidth:
                // A click makes a text as wide as what is typed, a drag sets the width.
                if (by.X > 20) entry?.Change(m => m.Wrap = by.X);
                break;
            case Drag.Band:
                band = new Rect(dragStart, p);
                break;
            case Drag.Guide:
                var spot = SnapPoint(p, free);
                guide = guide! with { At = Math.Round(guide.Vertical ? spot.X : spot.Y) };
                // Only what the guide itself lines up with is of interest.
                snapLines.RemoveAll(l => l.From.X == l.To.X != guide.Vertical);
                Pointer = Pixel(p);
                break;
            case Drag.ResizeCanvas:
                Snap(free, s => { var (snapped, lines) = s.Resize(doc.Area, dragHandle, by, false); by = snapped; return (default, lines); });
                var (gx, gy) = Box.Grips[dragHandle];
                newCanvas = new Rect(
                    new Point(gx == 0 ? Math.Clamp(by.X, doc.Width - PaintDocument.MaxSide, doc.Width - 1) : 0, gy == 0 ? Math.Clamp(by.Y, doc.Height - PaintDocument.MaxSide, doc.Height - 1) : 0),
                    new Point(gx == 1 ? Math.Clamp(doc.Width + by.X, 1, PaintDocument.MaxSide) : doc.Width, gy == 1 ? Math.Clamp(doc.Height + by.Y, 1, PaintDocument.MaxSide) : doc.Height));
                break;
        }
        last = p;
        Redraw();
    }

    /// <summary>Mouse button released.</summary>
    public void Release()
    {
        var was = drag;
        drag = Drag.None;
        switch (was)
        {
            case Drag.None:
                return;
            case Drag.MoveElement or Drag.ResizeElement or Drag.Rotate:
                if (moving is { } moved)
                {
                    moving = null;
                    doc.Change(moved.ToDictionary(m => m.Key, m => m.Value.Settled()), gesture);
                    if (doc.Active.Mark is { } look) Picked?.Invoke(look);
                }
                else if (dropping != null)
                {
                    var rest = doc.Selection.Except(dropping).ToList();
                    if (rest.Count > 0) Pick(rest); else picked = false;
                }
                else if (narrowing >= 0 && doc.Selection.Count > 1)
                {
                    var unit = doc.UnitOf(narrowing);
                    if (doc.Selection.SequenceEqual(unit)) Pick(narrowing); else Pick(unit, narrowing);
                }
                // The text tool drags a text, and a click without a drag types in it.
                else if (was == Drag.MoveElement && tool == Tool.Text && picked) Retype(doc.ActiveIndex);
                gesture = null;
                break;
            case Drag.Band when !band.IsEmpty:
                var touched = Enumerable.Range(0, doc.Layers.Count).Where(i => doc.Seen[i].Free && band.IntersectsWith(doc.Layers[i].Mark!.Bounds)).SelectMany(doc.UnitOf).ToList();
                if (picked) touched.AddRange(doc.Selection);
                if (touched.Count > 0) Pick(touched);
                break;
            case Drag.Guide:
                var others = doc.Guides.Where((_, i) => i != guideIndex).ToList();
                // Dropped beside the paper it is gone.
                if (OnPaper(guide!) && !others.Contains(guide!)) others.Add(guide!);
                if (!others.ToHashSet().SetEquals(doc.Guides)) doc.SetGuides(others);
                break;
            case Drag.Rub:
                var done = working!;
                done.Freeze();
                working = null;
                if (workingLayer >= 0) doc.SetPixels(workingLayer, done);
                else if (Imaging.Trim(done) is { } spray) AddElement(Mark.Picture(spray.Image, spray.At, Tool.Airbrush), pick: false, "Airbrush");
                break;
            case Drag.Stroke:
                var stroke = drawing!;
                drawing = null;
                // Strokes are not picked, so the next one can start on top of this one.
                AddElement(stroke, pick: false);
                break;
            case Drag.Shape when !drawing!.Closed:
                Hint?.Invoke(T("Click to add corners. Double-click to finish."));
                break;
            case Drag.Shape when drawing.Points[0] == drawing.Points[1]:
                // Just a click: nothing was drawn, but it can pick what is there.
                drawing = null;
                if (doc.ElementAt(dragStart, 5 * Px) is >= 0 and var hit) Pick(hit);
                break;
            case Drag.Shape when drawing.Shape == ShapeKind.Curve:
                Hint?.Invoke(T("Drag to bend the curve."));
                break;
            case Drag.Shape or Drag.Bend:
                Commit();
                break;
            case Drag.Lasso:
                var bounds = lasso!.Count < 3 ? Int32Rect.Empty : Box.ToPixels(LassoShape().Bounds, doc.Width, doc.Height);
                if (bounds.IsEmpty) lasso = null; else selection = bounds.ToRect();
                break;
            case Drag.RotateCanvas:
                doc.Rotate(turning, Color2);
                break;
            case Drag.ResizeCanvas when newCanvas != doc.Area:
                doc.ResizeCanvas(new Int32Rect((int)newCanvas.X, (int)newCanvas.Y, (int)newCanvas.Width, (int)newCanvas.Height), Color2);
                break;
        }
        EndDrag();
        Redraw();
    }

    Cursor CursorAt(Point p)
    {
        if (GripAt(p) is >= 0 and var grip) return Element?.HandleCursor(grip) ?? Box.CursorFor(grip);
        if (GuideAt(p) is >= 0 and var line) return doc.Guides[line].Vertical ? Cursors.SizeWE : Cursors.SizeNS;
        if (GrabAt(p) >= 0) return Cursors.SizeAll;
        if (HasArea && selection.Contains(p)) return Cursors.SizeAll;
        int edge = EdgeAt(p);
        if (edge >= 0) return Box.CursorFor(edge);
        return tool switch
        {
            Tool.Move => Cursors.Arrow,
            Tool.Text => Cursors.IBeam,
            Tool.Picker or Tool.Fill or Tool.Zoom => Cursors.Hand,
            _ => Cursors.Cross,
        };
    }
}
