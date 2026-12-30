using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace SnipPro;

enum SnipMode { Rectangle, Window, Screen, Freeform, Several, Last }

/// <summary>What happens as soon as an area is picked, when a shortcut was made for only that.</summary>
enum SnipGoal { None, Text, Pin }

/// <summary>Canvas whose background is painted by its owner; children such as the text box sit on top.</summary>
sealed class Surface : Canvas
{
    public Action<DrawingContext>? Paint;
    protected override void OnRender(DrawingContext dc) => Paint?.Invoke(dc);
}

/// <summary>
/// Frozen, dimmed picture of all monitors on which an area is picked and annotated.
/// Positions are physical pixels counted from the top left of the whole desktop.
/// </summary>
sealed partial class OverlayWindow : Window
{
    enum Drag { None, Select, Move, Resize, Draw, MoveMark, ResizeMark, TurnMark, TextWidth }

    /// <summary>One of several windows or areas picked together. Window is null for a free area.</summary>
    sealed record Piece(Rect Area, WindowInfo? Window);

    public static readonly Color[] QuickColors =
    [
        Color.FromRgb(0xFF, 0x3B, 0x30), Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0xD6, 0x0A), Color.FromRgb(0x34, 0xC7, 0x59),
        Color.FromRgb(0x32, 0xAD, 0xE6), Color.FromRgb(0x2F, 0x6B, 0xFF), Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0xFF, 0x2D, 0x92),
        Colors.Black, Color.FromRgb(0x8E, 0x8E, 0x93), Colors.White, Color.FromRgb(0x8B, 0x57, 0x2A),
    ];

    // Kept between snips, so the next one starts with the same pen.
    internal static readonly string[] QuickNames = ["Red", "Orange", "Yellow", "Green", "Light blue", "Blue", "Purple", "Pink", "Black", "Gray", "White", "Brown"];

    static Color color = QuickColors[0];
    static double size = 4;
    static Cover cover;

    /// <summary>The picked area is only going to be recorded, so there is nothing to draw or save.</summary>
    readonly bool record;
    /// <summary>The snip is meant for the picture that is open, so that is what Enter does.</summary>
    readonly bool adding;
    readonly SnipGoal goal;
    /// <summary>The mouse pointer when the screen was frozen, if the user wants it in the snip.</summary>
    readonly Mark? pointer;
    readonly bool showSelectionMagnifier = App.ShowsSelectionMagnifier;
    /// <summary>The pixel that the loupe shows, or null without one.</summary>
    Point? loupe;
    readonly BitmapSource screen;
    readonly Int32Rect desktop;
    readonly Rect full;
    /// <summary>The area of the snip before, on the screen.</summary>
    readonly Int32Rect? last;
    readonly IReadOnlyList<WindowInfo> windows;
    readonly List<Piece> pieces = [];
    readonly Numbering numbers = new();

    /// <summary>Everything drawn, bottom first. Lists are replaced, never changed, so undo can keep the old ones.</summary>
    List<Mark> marks = [];
    readonly Stack<List<Mark>> undo = new(), redo = new();
    /// <summary>The picked mark, or -1.</summary>
    int picked = -1;
    /// <summary>The picked mark while it is dragged.</summary>
    Mark? moving;
    /// <summary>The mark being drawn.</summary>
    Mark? drawing;
    /// <summary>The mark whose text is being retyped, or -1.</summary>
    int retyping = -1;

    SnipMode mode;
    Rect selection = Rect.Empty, hover = Rect.Empty;
    List<Point>? lasso;
    /// <summary>A <see cref="Tool"/> or <see cref="ShapeKind"/>; null picks and moves.</summary>
    object? tool;
    TextEntry? entry;
    Drag drag;
    Point dragStart;
    Rect dragBox;
    int dragHandle;
    bool syncing;

    /// <summary>The user wants the snip in the editor, with everything drawn on it still editable.</summary>
    public event Action<PaintDocument>? EditRequested;
    /// <summary>The user wants the snip added to the picture that is already open.</summary>
    public event Action<IReadOnlyList<Layer>>? AddRequested;
    /// <summary>The user wants the snip in the Windows share sheet.</summary>
    public event Action<PaintDocument>? ShareRequested;
    /// <summary>The user wants the snip to stay on the screen, where it was taken.</summary>
    public event Action<PaintDocument, Int32Rect>? PinRequested;
    /// <summary>The snip was copied or saved, and the overlay is closed.</summary>
    public event Action<PaintDocument>? Finished;
    /// <summary>The snip was put on the clipboard.</summary>
    public event Action<PaintDocument>? Copied;
    public event Action<SnipMode, int>? DelayRequested;
    /// <summary>The user wants this screen area recorded.</summary>
    public event Action<Int32Rect, TimeSpan?>? RecordRequested;
    static readonly int[] StopSeconds = [0, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];
    internal TimeSpan? RecordLimit => StopAfter.SelectedIndex > 0 ? TimeSpan.FromSeconds(StopSeconds[StopAfter.SelectedIndex]) : null;
    /// <summary>The user wants this screen area scrolled and captured as one long picture.</summary>
    public event Action<Int32Rect>? ScrollRequested;

    /// <summary>Set when what follows needs the desktop exactly as it was, so hidden editors must not come back yet.</summary>
    public bool KeepDesktop { get; private set; }

    /// <summary>The area that was snipped, or null when there was none or it is no rectangle.</summary>
    public Int32Rect? Taken { get; private set; }

    public OverlayWindow(BitmapSource screen, Int32Rect desktop, IReadOnlyList<WindowInfo> windows, SnipMode mode, bool canAdd = false, bool record = false, bool adding = false, Int32Rect? last = null, SnipGoal goal = SnipGoal.None, Mark? pointer = null)
    {
        (this.record, this.adding, this.last, this.goal, this.pointer) = (record, adding, last, goal, pointer);
        this.screen = screen;
        this.desktop = desktop;
        this.windows = windows;
        full = new Rect(0, 0, desktop.Width, desktop.Height);
        InitializeComponent();
        StopAfter.ItemsSource = StopSeconds.Select(seconds => seconds == 0 ? "∞" : TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss")).ToList();
        StopAfter.SelectedIndex = 0;
        Root.Width = Surface.Width = desktop.Width;
        Root.Height = Surface.Height = desktop.Height;
        Surface.Paint = PaintSurface;
        BrushRing.Track(Surface, () => tool is Tool.Brush or Tool.Highlighter && selection.Contains(Mouse.GetPosition(Surface))
            ? StrokeWidth(tool) : 0);
        AddButton.Visibility = canAdd && !adding ? Visibility.Visible : Visibility.Collapsed;
        AddNowButton.Visibility = adding ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (c, name) in QuickColors.Zip(QuickNames))
        {
            var swatch = new Button { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28,
                Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) } };
            swatch.SetBinding(ToolTipProperty, Bind(name));
            swatch.Click += (_, _) => SetPen(c, size);
            Swatches.Children.Add(swatch);
        }
        foreach (RadioButton b in Modes.Children) b.Visibility = Offers((SnipMode)b.Tag) ? Visibility.Visible : Visibility.Collapsed;
        SyncRecordChoices();
        SetPen(color, size);
        SourceInitialized += (_, _) => Fit();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Fit);
        Loaded += (_, _) => { Activate(); Surface.Focus(); PlaceModeBar(); SetMode(mode); };
    }

    /// <summary>Videos are always rectangles.</summary>
    public static bool CanRecord(SnipMode mode) => mode is SnipMode.Rectangle or SnipMode.Window or SnipMode.Screen or SnipMode.Last;

    bool Offers(SnipMode mode) => (!record || CanRecord(mode)) && (mode != SnipMode.Last || last != null);

    /// <summary>Covers the desktop exactly and cancels the scaling WPF applies for the window's monitor.</summary>
    void Fit()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Root.LayoutTransform = new ScaleTransform(1 / dpi, 1 / dpi);
        Native.Place(this, desktop);
    }

    Rect ToLocal(Int32Rect r) => Rect.Intersect(new Rect(r.X - desktop.X, r.Y - desktop.Y, r.Width, r.Height), full);

    Int32Rect ToScreen(Rect r) => new((int)r.X + desktop.X, (int)r.Y + desktop.Y, (int)r.Width, (int)r.Height);

    /// <summary>The monitor at a point, in overlay coordinates, and its scaling.</summary>
    (Rect Area, double Scale) MonitorAt(Point p)
    {
        int x = (int)p.X + desktop.X, y = (int)p.Y + desktop.Y;
        var b = Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).Bounds;
        return (ToLocal(new Int32Rect(b.X, b.Y, b.Width, b.Height)), Native.ScaleAt(x, y));
    }

    Point CursorPoint()
    {
        var c = Forms.Cursor.Position;
        return new Point(c.X - desktop.X, c.Y - desktop.Y);
    }

    // ---- Picture -----------------------------------------------------------------------------------------------

    static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0));

    Mark? Picked => picked >= 0 ? moving ?? marks[picked] : null;

    Geometry SelectionShape() => lasso is { Count: > 2 }
        ? new PathGeometry([new PathFigure(lasso[0], [new PolyLineSegment(lasso.Skip(1), true)], true)])
        : new RectangleGeometry(selection);

    void PaintSurface(DrawingContext dc)
    {
        dc.DrawImage(screen, full);
        pointer?.Draw(dc);
        if (selection.IsEmpty || mode == SnipMode.Several) { PaintPicking(dc); PaintLoupe(dc); return; }

        var shape = SelectionShape();
        dc.PushClip(shape);
        List<Layer> layers = [new("", screen), .. pointer == null ? [] : new[] { new Layer("", null, pointer) }, .. marks.Select((m, i) => i == picked ? Picked! : m).Where((_, i) => i != retyping).Select(m => new Layer("", null, m))];
        if (drawing != null) layers.Add(new Layer("", null, drawing));
        PaintDocument.Draw(dc, full, layers);
        dc.Pop();
        dc.DrawGeometry(Dim, null, new GeometryGroup { Children = { new RectangleGeometry(full), shape } });

        double scale = MonitorAt(new Point(selection.X + 1, selection.Y + 1)).Scale;
        if (lasso != null) dc.DrawGeometry(null, new Pen(Brushes.White, 1.5 * scale) { DashStyle = DashStyles.Dash }, shape);
        else Box.DrawFrame(dc, selection, Math.Max(1, Math.Round(scale)), handles: drag != Drag.Select);
        if (entry == null) Picked?.DrawHandles(dc, scale);
        PaintLabel(dc, selection, $"{selection.Width:0} × {selection.Height:0}", scale);
        PaintLoupe(dc);
    }

    /// <summary>The pixels around the pointer, enlarged, with its place on the screen and its color. So an edge can be hit at the first try.</summary>
    void PaintLoupe(DrawingContext dc)
    {
        if (!showSelectionMagnifier || loupe is not { } at) return;
        const int around = 7, cells = 2 * around + 1;
        var (monitor, scale) = MonitorAt(at);
        double cell = Math.Round(8 * scale), side = cells * cell, gap = 22 * scale, line = 18 * scale;
        var box = new Rect(at.X + gap, at.Y + gap, side, side + 2 * line + 6 * scale);
        // The toolbars lie right of and below a finished area. While its corner is moved by keys, the loupe goes to the other side.
        bool barred = drag == Drag.None && !selection.IsEmpty && at != selection.TopLeft;
        if (box.Right > monitor.Right || barred && at.X - gap - box.Width >= monitor.X) box.X = at.X - gap - box.Width;
        if (box.Bottom > monitor.Bottom || barred && at.Y - gap - box.Height >= monitor.Y) box.Y = at.Y - gap - box.Height;
        dc.PushClip(new RectangleGeometry(box, 8 * scale, 8 * scale));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x22)), null, box);
        var part = Rect.Intersect(new Rect(at.X - around, at.Y - around, cells, cells), full);
        var pixels = new CroppedBitmap(screen, new Int32Rect((int)part.X, (int)part.Y, (int)part.Width, (int)part.Height));
        Imaging.DrawScaled(dc, pixels, new Rect(box.X + (part.X - at.X + around) * cell, box.Y + (part.Y - at.Y + around) * cell, part.Width * cell, part.Height * cell), BitmapScalingMode.NearestNeighbor);
        var middle = new Rect(box.X + around * cell, box.Y + around * cell, cell, cell);
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x4C, 0x6F, 0xFF)), cell);
        double x = middle.X + cell / 2, y = middle.Y + cell / 2;
        dc.DrawLine(thin, new Point(box.X, y), new Point(middle.X, y));
        dc.DrawLine(thin, new Point(middle.Right, y), new Point(box.Right, y));
        dc.DrawLine(thin, new Point(x, box.Y), new Point(x, middle.Y));
        dc.DrawLine(thin, new Point(x, middle.Bottom), new Point(x, box.Y + side));
        dc.DrawRectangle(null, new Pen(Brushes.Black, 3 * scale), middle);
        dc.DrawRectangle(null, new Pen(Brushes.White, 1.5 * scale), middle);
        int pixel = Imaging.Pixels(new CroppedBitmap(screen, new Int32Rect((int)at.X, (int)at.Y, 1, 1)))[0];
        string[] texts = [$"{at.X + desktop.X:0}, {at.Y + desktop.Y:0}", $"#{pixel & 0xFFFFFF:X6}"];
        for (int i = 0; i < 2; i++)
        {
            var text = new FormattedText(texts[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12 * scale, Brushes.White, 1);
            dc.DrawText(text, new Point(box.X + (side - text.Width) / 2, box.Y + side + 2 * scale + i * line));
        }
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), scale), box, 8 * scale, 8 * scale);
    }

    /// <summary>Only while an edge is being placed, or it would be in the way of everything else.</summary>
    bool WantsLoupe => drag is Drag.Select or Drag.Resize || drag == Drag.None && selection.IsEmpty && mode is SnipMode.Rectangle or SnipMode.Freeform or SnipMode.Several;

    /// <summary>The window under the pointer, or the pieces picked so far.</summary>
    void PaintPicking(DrawingContext dc)
    {
        var holes = pieces.Select(p => p.Area).Append(drag == Drag.Select ? selection : hover).Where(r => !r.IsEmpty).ToList();
        Geometry open = new RectangleGeometry(full);
        foreach (var hole in holes) open = new CombinedGeometry(GeometryCombineMode.Exclude, open, new RectangleGeometry(hole));
        dc.DrawGeometry(Dim, null, open);
        for (int i = 0; i < holes.Count; i++)
        {
            double scale = MonitorAt(new Point(holes[i].X + 1, holes[i].Y + 1)).Scale;
            Box.DrawFrame(dc, holes[i], Math.Max(1, Math.Round(scale)), handles: false);
            PaintLabel(dc, holes[i], (i < pieces.Count ? $"{i + 1}:  " : "") + $"{holes[i].Width:0} × {holes[i].Height:0}", scale);
        }
    }

    void PaintLabel(DrawingContext dc, Rect box, string label, double scale)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12 * scale, Brushes.White, 1);
        double width = text.Width + 12 * scale, height = text.Height + 4 * scale;
        double y = box.Y - height - 8 * scale;
        if (y < 0) y = box.Y + 8 * scale;
        double x = Math.Min(box.X, full.Right - width);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0x20, 0x20, 0x22)), null, new Rect(x, y, width, height), 5 * scale, 5 * scale);
        dc.DrawText(text, new Point(x + 6 * scale, y + 2 * scale));
    }

    /// <summary>The picked area without the drawings. A freeform snip is transparent outside its outline.</summary>
    BitmapSource Cut() => Imaging.Render((int)selection.Width, (int)selection.Height, dc =>
    {
        dc.PushTransform(new TranslateTransform(-selection.X, -selection.Y));
        dc.PushClip(SelectionShape());
        dc.DrawImage(screen, full);
    });

    /// <summary>The drawings, placed relative to the picked area.</summary>
    List<Mark> CutMarks() => [.. (pointer != null && pointer.Bounds.IntersectsWith(selection) ? marks.Prepend(pointer) : marks).Select(m => m.Moved(-(Vector)selection.TopLeft))];

    /// <summary>The snip with every drawing as a layer of its own.</summary>
    public PaintDocument Compose()
    {
        CommitText();
        return new PaintDocument(Cut(), CutMarks());
    }

    /// <summary>The snip and every drawing as elements for a picture that is already open.</summary>
    IReadOnlyList<Layer> Parts()
    {
        CommitText();
        return [new Layer("Snip", null, Mark.Picture(Cut(), default)), .. CutMarks().Select(m => new Layer(m.Describe(), null, m))];
    }

    // ---- Picking an area ---------------------------------------------------------------------------------------

    void Mode_Checked(object sender, RoutedEventArgs e) => SetMode((SnipMode)((FrameworkElement)e.OriginalSource).Tag);

    internal void SetMode(SnipMode value)
    {
        if (value == SnipMode.Last)
        {
            // Only a way to get there: from then on it is like a rectangle that was just drawn.
            SetMode(SnipMode.Rectangle);
            if (last is { } area) Select(Again(new Rect((double)area.X - desktop.X, (double)area.Y - desktop.Y, area.Width, area.Height), full, Forms.Screen.AllScreens.Select(s => ToLocal(new Int32Rect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)))));
            return;
        }
        mode = value;
        foreach (RadioButton b in Modes.Children) b.IsChecked = (SnipMode)b.Tag == mode;
        Clear();
        if (mode == SnipMode.Screen) Select(MonitorAt(CursorPoint()).Area);
        else UpdateHover(CursorPoint());
    }

    /// <summary>Where an area can be taken again. When its monitor is gone it moves to the nearest one, and only shrinks when that is too small.</summary>
    public static Rect Again(Rect area, Rect full, IEnumerable<Rect> monitors)
    {
        double Shared(Rect monitor) => Rect.Intersect(area, monitor) is { IsEmpty: false } both ? both.Width * both.Height : 0;
        var there = monitors.Where(m => !m.IsEmpty).DefaultIfEmpty(full).OrderByDescending(Shared).ThenBy(m => (Mark.Middle(m) - Mark.Middle(area)).Length).First();
        if (full.Contains(area) && Shared(there) > 0) return area;
        return Box.MoveInside(new Rect(area.X, area.Y, Math.Min(area.Width, there.Width), Math.Min(area.Height, there.Height)), default, there);
    }

    void Clear()
    {
        selection = Rect.Empty;
        hover = Rect.Empty;
        lasso = null;
        marks = [];
        picked = -1;
        undo.Clear();
        redo.Clear();
        pieces.Clear();
        ShowBars();
    }

    /// <summary>Makes this the picked area and shows the toolbars.</summary>
    public void Select(Rect area)
    {
        selection = area;
        hover = Rect.Empty;
        ShowBars();
    }

    WindowInfo? WindowAt(Point p) => windows.FirstOrDefault(w => ToLocal(w.Frame).Contains(p));

    internal void UpdateHover(Point p)
    {
        hover = mode is not (SnipMode.Window or SnipMode.Several) ? Rect.Empty : WindowAt(p) is { } window ? ToLocal(window.Frame) : MonitorAt(p).Area;
        Surface.InvalidateVisual();
    }

    /// <summary>Box from one pixel to another including both, so the outermost row and column can be reached.</summary>
    static Rect Span(Point a, Point b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);

    /// <summary>A click picks the window under it, or drops it again; a drag picks a free area.</summary>
    void PickPiece(Point p, Rect dragged)
    {
        if (dragged.Width >= 4 || dragged.Height >= 4) pieces.Add(new Piece(dragged, null));
        else
        {
            // Free areas lie on top of windows, so they are looked at first.
            int old = pieces.FindLastIndex(x => x.Window == null && x.Area.Contains(p));
            var window = WindowAt(p);
            if (old < 0 && window != null) old = pieces.FindIndex(x => x.Window?.Handle == window.Handle);
            if (old >= 0) pieces.RemoveAt(old);
            else pieces.Add(new Piece(window != null ? ToLocal(window.Frame) : MonitorAt(p).Area, window));
        }
        ShowBars();
    }

    /// <summary>The picked pieces as layers on white paper, where they were on the screen.</summary>
    PaintDocument ComposePieces()
    {
        var around = pieces.Aggregate(Rect.Empty, (all, p) => Rect.Union(all, p.Area));
        var picture = PaintDocument.Blank((int)around.Width, (int)around.Height);
        picture.AddFirst(pieces.Select(p =>
        {
            // A window that others cover is asked to draw itself, so it comes out whole.
            bool covered = p.Window != null && windows.TakeWhile(w => w != p.Window).Any(w => !Rect.Intersect(ToLocal(w.Frame), p.Area).IsEmpty);
            var image = (covered ? Native.GrabWindow(p.Window!.Handle) : null) ?? Imaging.Crop(screen, Box.ToPixels(p.Area, desktop.Width, desktop.Height));
            string name = p.Window?.Title ?? "Area";
            return (name.Length > 28 ? name[..28] + "…" : name, Mark.Picture(image, p.Area.TopLeft - (Vector)around.TopLeft));
        }).ToList());
        if (pointer != null && pieces.Any(p => p.Area.IntersectsWith(pointer.Bounds))) picture.AddFirst([(pointer.Describe(), pointer.Moved(-(Vector)around.TopLeft))]);
        return picture;
    }

    void Done_Click(object sender, RoutedEventArgs e)
    {
        if (pieces.Count == 0) return;
        var picture = ComposePieces();
        Close();
        // The first layer is only the paper around the pieces.
        if (adding) AddRequested?.Invoke([.. picture.Layers.Skip(1)]);
        else EditRequested?.Invoke(picture);
    }

    // ---- Mouse -------------------------------------------------------------------------------------------------

    Point PixelAt(MouseEventArgs e)
    {
        var p = e.GetPosition(Surface);
        return new Point(Math.Clamp(Math.Floor(p.X), 0, full.Width - 1), Math.Clamp(Math.Floor(p.Y), 0, full.Height - 1));
    }

    void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        Surface.Focus();
        Press(PixelAt(e), e.ClickCount);
        if (drag != Drag.None) Surface.CaptureMouse();
    }

    void Surface_Move(object sender, MouseEventArgs e)
    {
        var p = PixelAt(e);
        loupe = WantsLoupe ? p : null;
        if (drag != Drag.None) { MoveTo(p, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); return; }
        if (selection.IsEmpty) UpdateHover(p);
        Surface.Cursor = CursorAt(p);
    }

    void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        Surface.ReleaseMouseCapture();
        bool picking = drag == Drag.Select || mode == SnipMode.Window && drag == Drag.None;
        loupe = null;
        Release();
        if (picking) ReachGoal();
    }

    /// <summary>Does at once what the shortcut was made for.</summary>
    void ReachGoal()
    {
        if (goal == SnipGoal.None || selection.IsEmpty || mode == SnipMode.Several) return;
        if (goal == SnipGoal.Text) Text_Click(this, new()); else Pin_Click(this, new());
    }

    /// <summary>A dialog or another program took the mouse, so the button release will never arrive here.</summary>
    void Surface_LostMouse(object sender, MouseEventArgs e) => Release();

    double Reach(Point p) => 7 * MonitorAt(p).Scale;

    /// <summary>Mouse button pressed at a pixel.</summary>
    public void Press(Point p, int clicks = 1)
    {
        bool typing = entry != null;
        CommitText();
        dragStart = p;
        dragBox = selection;
        if (mode == SnipMode.Several) { drag = Drag.Select; selection = Rect.Empty; }
        else if (selection.IsEmpty)
        {
            if (mode == SnipMode.Window) { Select(hover); return; }
            BeginSelect(p);
        }
        else if (!typing) BeginEdit(p, clicks);
        ShowBars();
    }

    void BeginEdit(Point p, int clicks)
    {
        if (Picked is { } mark && (dragHandle = mark.HandleAt(p, Reach(p) / 7)) >= 0) { drag = dragHandle == Box.Knob ? Drag.TurnMark : Drag.ResizeMark; return; }
        dragHandle = lasso == null ? Box.HandleAt(selection, p, Reach(p)) : -1;
        if (dragHandle >= 0) { drag = Drag.Resize; return; }
        // The picked mark shows its frame beside the selection too, so it can be grabbed there.
        if (!selection.Contains(p) && Picked?.Hit(p, 0) != true)
        {
            // Clicking beside the selection starts over, unless that would throw away drawings.
            if (marks.Count == 0) { Clear(); BeginSelect(p); }
            else picked = -1;
            return;
        }

        int hit = GrabAt(p);
        if (hit >= 0)
        {
            Pick(hit);
            if (clicks > 1 && (marks[hit].IsText || marks[hit].IsNumber)) Retype(hit);
            else drag = Drag.MoveMark;
            return;
        }
        picked = -1;
        switch (tool)
        {
            case null:
                if (lasso == null) drag = Drag.Move;
                break;
            case Tool.Text:
                entry = new TextEntry(Surface, new Mark { Tool = Tool.Text, Color = color, Font = TextLook, Points = [p] }, MonitorAt(p).Scale, typed =>
                {
                    entry = null;
                    if (typed != null)
                    {
                        Change([.. marks, typed]);
                        Pick(marks.Count - 1);
                    }
                    Surface.InvalidateVisual();
                    Surface.Focus();
                });
                drag = Drag.TextWidth;
                break;
            case Tool.Number:
                Change([.. marks, Mark.Dot(numbers.Take(marks), p, 22 + size * 2, color, 1, numbers.Series)]);
                Pick(marks.Count - 1);
                drag = Drag.MoveMark;
                break;
            default:
                drag = Drag.Draw;
                drawing = tool is Tool.Redact ? Mark.Redaction(cover, p) : new Mark { Tool = tool as Tool? ?? Tool.Shape, Shape = tool as ShapeKind? ?? default, Color = color, Points = [p],
                    Size = StrokeWidth(tool) };
                break;
        }
    }

    /// <summary>The mark that a press takes hold of, or -1. Without a tool everything can be grabbed. Tools for text and dots grab their own kind, and shapes the picked one, so they can also be drawn over others.</summary>
    int GrabAt(Point p) => tool is ShapeKind or Tool.Redact ? Picked?.Hit(p, Reach(p) / 2) == true ? picked : -1
        : marks.FindLastIndex(m => tool switch { null => m.Hit(p, Reach(p) / 2), Tool.Text => m.IsText && m.Hit(p, 0), Tool.Number => m.IsNumber && m.Hit(p, 0), _ => false });

    static TextStyle TextLook => new("Segoe UI", 12 + size * 3);

    void BeginSelect(Point p)
    {
        drag = Drag.Select;
        if (mode == SnipMode.Freeform) lasso = [p];
        selection = Span(p, p);
    }

    /// <summary>Mouse moved with the button held.</summary>
    /// <param name="free">Ctrl is held: turning does not halt anywhere.</param>
    public void MoveTo(Point p, bool shift = false, bool free = false)
    {
        switch (drag)
        {
            case Drag.Select when lasso != null:
                lasso.Add(p);
                selection = Rect.Union(selection, Span(p, p));
                break;
            case Drag.Select:
                hover = Rect.Empty;
                selection = Rect.Intersect(Span(dragStart, shift ? Mark.Constrain(dragStart, p, ShapeKind.Rectangle) : p), full);
                break;
            case Drag.Move:
                selection = Box.MoveInside(dragBox, p - dragStart, full);
                break;
            case Drag.Resize:
                selection = Rect.Intersect(Box.Resize(dragBox, dragHandle, p - dragStart, shift), full);
                // Whole pixels only, and never thinner than one.
                selection = new Rect(Math.Round(selection.X), Math.Round(selection.Y), Math.Max(1, Math.Round(selection.Width)), Math.Max(1, Math.Round(selection.Height)));
                break;
            case Drag.MoveMark:
                // A shaky click must not shift anything.
                if (moving != null || (p - dragStart).Length >= 3 * MonitorAt(p).Scale) moving = marks[picked].Moved(p - dragStart);
                break;
            case Drag.ResizeMark:
                moving = marks[picked].DragHandle(dragHandle, p - dragStart, shift);
                break;
            case Drag.TurnMark:
                moving = marks[picked].TurnedByKnob(dragStart, p, shift, free);
                break;
            case Drag.TextWidth:
                // A click makes a text as wide as what is typed, a drag sets the width.
                if (p.X - dragStart.X > 20) entry?.Change(m => m.Wrap = p.X - dragStart.X);
                break;
            case Drag.Draw when drawing!.IsSpanned:
                drawing.Points = [drawing.Points[0], shift ? Mark.Constrain(drawing.Points[0], p, drawing.Shape) : p];
                break;
            case Drag.Draw:
                // Shift keeps freehand strokes straight.
                if (shift) drawing!.Points = [drawing.Points[0], Mark.Constrain(drawing.Points[0], p, ShapeKind.Line)];
                else drawing!.Points.Add(p);
                break;
        }
        Surface.InvalidateVisual();
    }

    /// <summary>Mouse button released.</summary>
    public void Release()
    {
        if (drag == Drag.None) return;
        var was = drag;
        drag = Drag.None;
        if (was == Drag.Select && mode == SnipMode.Several)
        {
            var dragged = selection;
            selection = Rect.Empty;
            PickPiece(dragStart, dragged.IsEmpty ? new Rect(dragStart, new Size(1, 1)) : dragged);
            return;
        }
        // A click without dragging does not pick anything.
        if (was == Drag.Select && (selection.Width < 4 && selection.Height < 4 || lasso is { Count: < 3 })) Clear();
        if (moving is { } moved)
        {
            moving = null;
            Change([.. marks.Select((m, i) => i == picked ? moved.Settled() : m)]);
        }
        // The text tool drags a text, and a click without a drag types in it.
        else if (was == Drag.MoveMark && tool is Tool.Text && picked >= 0) Retype(picked);
        if (drawing is { } drawn)
        {
            drawing = null;
            if (!drawn.IsSpanned) Change([.. marks, drawn]);
            else if (drawn.Points.Count > 1 && (drawn.Points[1] - drawn.Points[0]).Length >= 3)
            {
                Change([.. marks, drawn]);
                // It shows its grips at once, so it can be corrected without another tool.
                Pick(marks.Count - 1);
            }
            // Just a click: nothing was drawn, but it can pick what is there.
            else if (marks.FindLastIndex(m => m.Hit(dragStart, Reach(dragStart) / 2)) is >= 0 and var hit) Pick(hit);
        }
        ShowBars();
    }

    Cursor CursorAt(Point p)
    {
        if (selection.IsEmpty) return mode is SnipMode.Window ? Cursors.Hand : Cursors.Cross;
        if (Picked is { } mark && mark.HandleAt(p, Reach(p) / 7) is >= 0 and var grip) return mark.HandleCursor(grip);
        int handle = lasso == null ? Box.HandleAt(selection, p, Reach(p)) : -1;
        if (handle >= 0) return Box.CursorFor(handle);
        if (!selection.Contains(p) && Picked?.Hit(p, 0) != true) return marks.Count == 0 ? Cursors.Cross : Cursors.Arrow;
        if (tool != null) return GrabAt(p) >= 0 ? Cursors.SizeAll : tool is Tool.Text ? Cursors.IBeam : Cursors.Cross;
        return marks.Exists(m => m.Hit(p, Reach(p) / 2)) ? Cursors.Hand : lasso == null ? Cursors.SizeAll : Cursors.Arrow;
    }

    static double StrokeWidth(object? kind) => kind is Tool.Highlighter ? size * 4 + 6 : size;

    void Surface_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (tool is Tool.Redact || (tool == null && picked < 0) || Picked is { IsCover: true } or { IsNumber: true }) return;
        double next = Math.Clamp(size + Math.Sign(e.Delta), 1, 40);
        if (next != size) SetPen(color, next);
        var kind = Picked?.Tool ?? tool;
        double pixels = kind switch
        {
            Tool.Text => TextLook.Size,
            Tool.Number => 22 + size * 2,
            _ => StrokeWidth(kind)
        };
        BrushRing.ShowSize(e.GetPosition(BrushRing), pixels, kind is Tool.Text or Tool.Number ? 0 : pixels);
        e.Handled = true;
    }

    // ---- Drawings ----------------------------------------------------------------------------------------------

    /// <summary>Everything drawn, for the self-check.</summary>
    public IReadOnlyList<Mark> Marks => marks;

    void Change(List<Mark> next)
    {
        undo.Push(marks);
        redo.Clear();
        marks = next;
        if (picked >= marks.Count) picked = -1;
        ShowNext();
        Surface.InvalidateVisual();
    }

    /// <summary>Picks a mark and shows its colour in the toolbar.</summary>
    void Pick(int index)
    {
        picked = index;
        // The pen keeps its own color, or the next arrow would be black.
        if (marks[index].IsCover) { cover = marks[index].Cover; ShowCover(); return; }
        syncing = true;
        SetPen(marks[index].Color, marks[index] is { IsText: false, IsNumber: false, Tool: not Tool.Highlighter } m ? Math.Clamp(m.Size, 1, 40) : size);
        syncing = false;
    }

    /// <summary>A key can do this while the mouse holds the mark. The rest of that drag then does nothing.</summary>
    void Unpick()
    {
        picked = -1;
        moving = null;
        if (drag is Drag.MoveMark or Drag.ResizeMark or Drag.TurnMark) drag = Drag.None;
    }

    void Retype(int index)
    {
        var mark = marks[index];
        retyping = index;
        entry = new TextEntry(Surface, mark, MonitorAt(mark.Bounds.TopLeft).Scale, typed =>
        {
            entry = null;
            retyping = -1;
            if (typed is { Text: "" }) { if (mark.IsText) DeletePicked(); }
            else if (typed != null) Change([.. marks.Select((m, i) => i != index ? m : mark.IsText ? typed : m.With(x => x.Text = typed.Text.Trim()))]);
            Surface.InvalidateVisual();
            Surface.Focus();
        });
        Surface.InvalidateVisual();
    }

    public void DeletePicked()
    {
        if (picked < 0) return;
        int index = picked;
        Unpick();
        Change([.. marks.Where((_, i) => i != index)]);
        ShowBars();
    }

    void CommitText()
    {
        entry?.Commit();
    }

    void Undo_Click(object sender, RoutedEventArgs e) => Step(undo, redo);

    void Step(Stack<List<Mark>> from, Stack<List<Mark>> to)
    {
        CommitText();
        if (!from.TryPop(out var state)) return;
        to.Push(marks);
        marks = state;
        Unpick();
        ShowNext();
        ShowBars();
    }

    // ---- Toolbars ----------------------------------------------------------------------------------------------

    void PlaceModeBar()
    {
        var (area, scale) = MonitorAt(CursorPoint());
        ModeBar.LayoutTransform = new ScaleTransform(scale, scale);
        ModeBar.Visibility = Visibility.Visible;
        ModeBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(ModeBar, area.X + (area.Width - ModeBar.DesiredSize.Width) / 2);
        Canvas.SetTop(ModeBar, area.Y + 16 * scale);
    }

    void ShowBars()
    {
        ModeBar.Visibility = (selection.IsEmpty || mode == SnipMode.Several) && drag == Drag.None ? Visibility.Visible : Visibility.Collapsed;
        DoneButton.Visibility = pieces.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DoneButton.Content = $"{T(adding ? "Add pieces: {0}" : "Open pieces: {0}", pieces.Count)} ({Keys("Enter")})";
        // How a redacted area hides can be changed whenever it is picked, and it has no thickness.
        bool covers = tool is Tool.Redact || Picked is { IsCover: true };
        RedactOptions.Visibility = covers ? Visibility.Visible : Visibility.Collapsed;
        SizeText.Visibility = SizeSlider.Visibility = covers ? Visibility.Collapsed : Visibility.Visible;
        bool show = !selection.IsEmpty && mode != SnipMode.Several && drag is not (Drag.Select or Drag.Move or Drag.Resize);
        var actionBar = record ? RecordBar : ActionBar;
        actionBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToolBar.Visibility = record ? Visibility.Collapsed : actionBar.Visibility;
        StartButton.IsEnabled = RecordButton.IsEnabled = ScrollButton.IsEnabled = lasso == null && selection.Width >= Recorder.MinSide && selection.Height >= Recorder.MinSide;
        if (show)
        {
            if (record) RecordingDetails.Text = RecordingProfile.Current.Summary(ToScreen(selection), RecordChoice.Sound || RecordChoice.Microphone);
            var (area, scale) = MonitorAt(new Point(selection.Right - 1, selection.Bottom - 1));
            foreach (var bar in new[] { ToolBar, actionBar })
            {
                bar.LayoutTransform = new ScaleTransform(scale, scale);
                bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }
            // Both bars must fit even on a small display at high DPI. Leave a lane beside the action row.
            double fit = Math.Min(1, Math.Min(area.Width / (ToolBar.DesiredSize.Width + actionBar.DesiredSize.Width + 12 * scale),
                area.Height / Math.Max(ToolBar.DesiredSize.Height, actionBar.DesiredSize.Height)));
            if (fit > 0 && fit < 1)
            {
                scale *= fit;
                foreach (var bar in new[] { ToolBar, actionBar })
                {
                    bar.LayoutTransform = new ScaleTransform(scale, scale);
                    bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                }
            }
            var (tools, actions) = PlaceBars(selection, area, ToolBar.DesiredSize, actionBar.DesiredSize, 10 * scale);
            Canvas.SetLeft(ToolBar, tools.X);
            Canvas.SetTop(ToolBar, tools.Y);
            Canvas.SetLeft(actionBar, actions.X);
            Canvas.SetTop(actionBar, actions.Y);
        }
        Surface.InvalidateVisual();
    }

    /// <summary>Puts the actions under and the tools right of the selection, or on the other side or inside it when there is no room.</summary>
    public static (Rect Tools, Rect Actions) PlaceBars(Rect sel, Rect monitor, Size tools, Size actions, double gap)
    {
        double y = sel.Bottom + gap;
        if (y + actions.Height > monitor.Bottom) y = sel.Top - gap - actions.Height;
        if (y < monitor.Top) y = Math.Min(sel.Bottom, monitor.Bottom) - gap - actions.Height;
        double x = Math.Clamp(sel.Right - actions.Width, monitor.Left, Math.Max(monitor.Left, monitor.Right - actions.Width));
        var a = new Rect(new Point(x, y), actions);

        x = sel.Right + gap;
        if (x + tools.Width > monitor.Right) x = sel.Left - gap - tools.Width;
        if (x < monitor.Left) x = Math.Min(sel.Right, monitor.Right) - gap - tools.Width;
        y = Math.Clamp(sel.Bottom - tools.Height, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - tools.Height));
        var t = new Rect(new Point(x, y), tools);
        if (t.IntersectsWith(a))
        {
            if (a.Top - gap - tools.Height >= monitor.Top) t.Y = a.Top - gap - tools.Height;
            else if (a.Bottom + gap + tools.Height <= monitor.Bottom) t.Y = a.Bottom + gap;
            else if (a.Width + gap + t.Width <= monitor.Width)
            {
                // Reserve a side lane rather than pushing a tall palette below the display.
                if (t.Left >= a.Left)
                {
                    a.X = Math.Min(a.Left, monitor.Right - t.Width - gap - a.Width);
                    t.X = a.Right + gap;
                }
                else
                {
                    a.X = Math.Max(a.Left, monitor.Left + t.Width + gap);
                    t.X = a.Left - gap - t.Width;
                }
            }
        }
        return (t, a);
    }

    void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is ToggleButton pressed) SetTool(pressed.IsChecked == true ? pressed.Tag : null);
    }

    /// <summary>Picks a tool; null goes back to picking and moving.</summary>
    public void SetTool(object? value)
    {
        CommitText();
        BrushRing.Clear();
        tool = value;
        Unpick();
        // The pointer has no tag, so it is lit when there is no tool.
        foreach (var b in Tools.Children.OfType<ToggleButton>()) b.IsChecked = Equals(value, b.Tag);
        if (tool is Tool.Number)
        {
            numbers.Restart();
            // The label can be changed there, so the panel opens by itself.
            Palette.Visibility = Visibility.Visible;
        }
        // The kind can be changed there too.
        if (tool is Tool.Redact) Palette.Visibility = Visibility.Visible;
        NumberOptions.Visibility = tool is Tool.Number ? Visibility.Visible : Visibility.Collapsed;
        ShowCover();
        ShowNext();
        ShowBars();
        Surface.Focus();
    }

    void ShowCover()
    {
        foreach (var button in Covers.Children.OfType<RadioButton>()) button.IsChecked = Equals(button.Tag, cover);
    }

    void Cover_Click(object sender, RoutedEventArgs e)
    {
        cover = (Cover)((FrameworkElement)e.OriginalSource).Tag;
        if (Picked is { IsCover: true } && marks[picked] is var old && old.Cover != cover) Change([.. marks.Select(m => m == old ? m.With(x => x.Cover = cover) : m)]);
        Surface.InvalidateVisual();
        Surface.Focus();
    }

    void ShowNext()
    {
        syncing = true;
        NextBox.Text = numbers.Next(marks);
        syncing = false;
    }

    void Next_Changed(object sender, TextChangedEventArgs e)
    {
        if (!syncing && IsInitialized) numbers.Set(NextBox.Text);
    }

    void NumberStyle_Click(object sender, RoutedEventArgs e)
    {
        numbers.Restart();
        numbers.Set((string)((FrameworkElement)e.OriginalSource).Tag);
        ShowNext();
        Surface.Focus();
    }

    void Palette_Click(object sender, RoutedEventArgs e)
    {
        Palette.Visibility = Palette.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        ShowBars();
    }

    void Size_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // The slider also reports its starting value while the window is still loading.
        if (IsInitialized && !syncing) SetPen(color, Math.Round(e.NewValue));
    }

    void MoreColors_Click(object sender, RoutedEventArgs e)
    {
        if (ColorPicker.Ask(this, color) is { } chosen) SetPen(chosen, size);
    }

    /// <summary>Sets colour and thickness for new drawings, and for the picked one.</summary>
    void SetPen(Color newColor, double newSize)
    {
        bool resized = newSize != size;
        color = newColor;
        size = newSize;
        ColorChip.Background = new SolidColorBrush(color);
        bool was = syncing;
        syncing = true;
        SizeSlider.Value = size;
        syncing = was;
        SizeText.Text = T("Thickness: {0}", $"{size:0}");
        if (entry != null && (retyping < 0 || marks[retyping].IsText))
        {
            entry.Change(m =>
            {
                m.Color = color;
                if (resized) m.Font = TextLook;
            });
            return;
        }
        if (syncing || picked < 0) return;
        var old = marks[picked];
        Change([.. marks.Select(m => m != old ? m : m.Edited(x =>
        {
            x.Color = color;
            if (resized && x.IsText) x.Font = TextLook;
            else if (resized && !x.IsNumber) x.Size = StrokeWidth(x.Tool);
        }))]);
    }

    // ---- Actions -----------------------------------------------------------------------------------------------

    void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Closes the overlay after a snip, whose area can be taken again then. A freeform one has none.</summary>
    void CloseTaken()
    {
        if (lasso == null) Taken = ToScreen(selection);
        Close();
    }

    /// <summary>Closes the overlay and hands the finished snip on.</summary>
    void Finish(Action<PaintDocument> use)
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        CloseTaken();
        use(picture);
    }

    void Edit_Click(object sender, RoutedEventArgs e) => Finish(p => EditRequested?.Invoke(p));

    void Add_Click(object sender, RoutedEventArgs e)
    {
        if (selection.IsEmpty) return;
        var parts = Parts();
        CloseTaken();
        AddRequested?.Invoke(parts);
    }

    void Share_Click(object sender, RoutedEventArgs e) => Finish(p => ShareRequested?.Invoke(p));

    void Pin_Click(object sender, RoutedEventArgs e)
    {
        var place = ToScreen(selection);
        Finish(p => PinRequested?.Invoke(p, place));
    }

    void Text_Click(object sender, RoutedEventArgs e) => Finish(async p => await ImageActions.ShowText(p.Flatten()));

    void Search_Click(object sender, RoutedEventArgs e) => Finish(p => ImageActions.SearchWeb(p.Flatten()));

    // Cancelling the print dialog must not lose the snip, so it lands in the editor.
    void Print_Click(object sender, RoutedEventArgs e) => Finish(p => { if (!ImageActions.Print(p.Flatten())) EditRequested?.Invoke(p); });

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        if (!ImageActions.Copy(picture.Flatten())) return;
        CloseTaken();
        Copied?.Invoke(picture);
        Finished?.Invoke(picture);
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        // The overlay spans all monitors, so a dialog centred on it could end up across two of them.
        Hide();
        if (ImageActions.SaveAs(picture) == null) { Show(); Activate(); return; }
        CloseTaken();
        Finished?.Invoke(picture);
    }

    void SyncRecordChoices()
    {
        foreach (ToggleButton choice in RecordChoices.Children) choice.IsChecked = choice.Tag switch { "Sound" => RecordChoice.Sound, "Microphone" => RecordChoice.Microphone, "Camera" => RecordChoice.Camera, "Clicks" => RecordChoice.Clicks, _ => RecordChoice.Keys };
    }

    void RecordingSettings_Click(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow { Owner = this, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        settings.ShowRecording(ToScreen(selection));
        settings.ShowDialog();
        SyncRecordChoices();
        ShowBars();
        Surface.Focus();
    }

    void RecordChoice_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not ToggleButton { IsChecked: { } on } choice) return;
        switch (choice.Tag)
        {
            case "Camera": RecordChoice.Camera = on; break;
            case "Sound": RecordChoice.Sound = on; break;
            case "Microphone": RecordChoice.Microphone = on; break;
            case "Clicks": RecordChoice.Clicks = on; break;
            default: RecordChoice.Keys = on; break;
        }
        ShowBars();
        // Enter should start the recording and not press this button again.
        Surface.Focus();
    }

    /// <summary>
    /// Places the area by keyboard. Without one the arrow keys move the mouse pointer to its first corner. Then they move the area, or its far corner when Shift is held.
    /// A picked drawing is moved instead. Ctrl goes 10 pixels at once.
    /// </summary>
    internal void Nudge(Vector by, bool size)
    {
        if (drag != Drag.None) return;
        if (selection.IsEmpty)
        {
            if (mode is SnipMode.Screen) return;
            var c = Forms.Cursor.Position;
            Forms.Cursor.Position = new System.Drawing.Point(c.X + (int)by.X, c.Y + (int)by.Y);
            return;
        }
        if (mode == SnipMode.Several) return;
        if (picked >= 0) { Change([.. marks.Select((m, i) => i == picked ? m.Moved(by) : m)]); return; }
        if (lasso != null) return;
        selection = size ? new Rect(selection.TopLeft, new Size(Math.Clamp(selection.Width + by.X, 1, full.Right - selection.X), Math.Clamp(selection.Height + by.Y, 1, full.Bottom - selection.Y))) : Box.MoveInside(selection, by, full);
        loupe = size ? selection.BottomRight - new Vector(1, 1) : selection.TopLeft;
        ShowBars();
    }

    /// <summary>Starts an area at the pointer without the mouse button.</summary>
    internal void BeginByKey(Point at)
    {
        double side = 100 * MonitorAt(at).Scale;
        Select(Rect.Intersect(new Rect(at, new Size(Math.Round(side), Math.Round(side))), full));
        loupe = selection.TopLeft;
        Surface.InvalidateVisual();
    }

    void Record_Click(object sender, RoutedEventArgs e)
    {
        var area = ToScreen(selection);
        KeepDesktop = true;
        var limit = RecordLimit;
        CloseTaken();
        RecordRequested?.Invoke(area, limit);
    }

    void Scroll_Click(object sender, RoutedEventArgs e)
    {
        var area = ToScreen(selection);
        KeepDesktop = true;
        CloseTaken();
        ScrollRequested?.Invoke(area);
    }

    void Delay_Click(object sender, RoutedEventArgs e)
    {
        var menu = ((Button)sender).ContextMenu;
        menu.PlacementTarget = (Button)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void DelayItem_Click(object sender, RoutedEventArgs e)
    {
        int seconds = int.Parse((string)((MenuItem)e.OriginalSource).Tag);
        Close();
        DelayRequested?.Invoke(mode, seconds);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // While typing, only the text box sees the keys. Its own Esc drops the text.
        if (entry != null || e.Handled) return;
        if (Keyboard.FocusedElement == NextBox)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            Surface.Focus();
            e.Handled = true;
            return;
        }
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (record && ctrl && e.Key is not (Key.A or Key.Left or Key.Right or Key.Up or Key.Down)) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape when picked >= 0: Unpick(); ShowBars(); break;
            case Key.Escape: Close(); break;
            case Key.Delete or Key.Back: DeletePicked(); break;
            case Key.Left or Key.Right or Key.Up or Key.Down when e.OriginalSource == Surface:
                Nudge(new Vector(e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0) * (ctrl ? 10 : 1), size: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                break;
            case Key.Enter when mode == SnipMode.Several && e.OriginalSource == Surface: Done_Click(this, e); break;
            case Key.Enter when selection.IsEmpty && mode == SnipMode.Rectangle && e.OriginalSource == Surface: BeginByKey(CursorPoint()); break;
            case Key.Enter when goal != SnipGoal.None && e.OriginalSource == Surface: ReachGoal(); break;
            case Key.Enter when record && e.OriginalSource == Surface: if (StartButton.IsEnabled) Record_Click(this, e); break;
            case Key.Enter when adding && e.OriginalSource == Surface: Add_Click(this, e); break;
            case Key.Enter when e.OriginalSource == Surface: Copy_Click(this, e); break;
            case Key.C when ctrl: Copy_Click(this, e); break;
            case Key.S when ctrl: Save_Click(this, e); break;
            case Key.E when ctrl: if (mode == SnipMode.Several) Done_Click(this, e); else Edit_Click(this, e); break;
            case Key.V when !ctrl: SetTool(null); break;
            case Key.L when ctrl && (adding || AddButton.Visibility == Visibility.Visible): Add_Click(this, e); break;
            case Key.T when ctrl: Text_Click(this, e); break;
            case Key.P when ctrl: Print_Click(this, e); break;
            case Key.Z when ctrl: Step(undo, redo); break;
            case Key.Y when ctrl: Step(redo, undo); break;
            case Key.A when ctrl: SetMode(SnipMode.Rectangle); Select(full); break;
            case >= Key.D1 and <= Key.D6 when selection.IsEmpty && Offers((SnipMode)(e.Key - Key.D1)): SetMode((SnipMode)(e.Key - Key.D1)); break;
            default: e.Handled = false; break;
        }
    }
}
