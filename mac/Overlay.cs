using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace SnipPro;

enum SnipMode { Rectangle, Window, Screen, Freeform }

/// <summary>
/// Frozen, dimmed picture of one display on which an area is picked and drawn on. macOS keeps windows on one display, so each has its own.
/// Positions are real pixels counted from the top left of the display.
/// </summary>
sealed class Overlay : Window
{
    enum Drag { None, Select, Move, Resize, Board }

    readonly BitmapSource screen;
    readonly Rect full;
    /// <summary>Pixels per point.</summary>
    readonly double scale;
    readonly IReadOnlyList<Rect> windows;
    readonly Board board;
    readonly ToolBar tools;
    readonly Border modeBar, toolBar, actionBar;
    readonly StackPanel modes = new() { Orientation = Orientation.Horizontal };

    SnipMode mode;
    Rect selection = Rect.Empty, hover = Rect.Empty;
    List<Point>? lasso;
    Drag drag;
    Point from;
    Rect dragBox;
    int handle;

    /// <summary>The user wants the snip in the editor, with everything drawn on it still editable.</summary>
    public event Action<PaintDocument>? EditRequested;
    public event Action<PaintDocument, bool>? Completed;
    public Point? PointerAt;
    internal Rect SelectedArea => selection;
    internal bool? ExtractOnEnter;
    Board? colorTarget;
    internal void PickColor(Board target)
    {
        colorTarget = target;
        modeBar.IsVisible = false;
        board.Cursor = Cursors.Cross;
    }
    Point? lens;
    /// <summary>An area is being picked here, so those on other displays are off.</summary>
    public event Action? Started;
    public event Action<SnipMode>? ModeChanged;
    /// <summary>A dialog opens (true) or was cancelled (false).</summary>
    public event Action<bool>? Paused;

    /// <param name="size">The display in points.</param>
    /// <param name="windows">Frames of the open windows in pixels of this display, topmost first.</param>
    public Overlay(BitmapSource screen, Size size, IReadOnlyList<Rect> windows, SnipMode mode)
    {
        (this.screen, this.windows, this.mode) = (screen, windows, mode);
        full = new Rect(0, 0, screen.PixelWidth, screen.PixelHeight);
        scale = screen.PixelWidth / size.Width;
        (Title, Width, Height, Background) = ("SnipPro", size.Width, size.Height, Avalonia.Media.Brushes.Black);
        (WindowDecorations, CanResize, ShowInTaskbar, RequestedThemeVariant) = (WindowDecorations.None, false, false, Avalonia.Styling.ThemeVariant.Dark);

        board = new Board(new PaintDocument(screen)) { Px = scale, Density = scale, Over = PaintSelection, RenderTransformOrigin = Avalonia.RelativePoint.TopLeft, RenderTransform = new Avalonia.Media.ScaleTransform(1 / scale, 1 / scale) };
        foreach (var (kind, icon, name) in new[] { (SnipMode.Rectangle, "area", "Rectangle"), (SnipMode.Window, "window", "Window"), (SnipMode.Screen, "screen", "Full screen"), (SnipMode.Freeform, "free", "Freeform") })
            modes.Children.Add(Ui.Toggle<RadioButton>(icon, Tip(name, $"{(int)kind + 1}"), kind, _ => SetMode(kind)));
        // Radio buttons are round in the theme; here they look like the other buttons.
        foreach (RadioButton b in modes.Children) b.Theme = (Avalonia.Styling.ControlTheme?)Avalonia.Application.Current!.FindResource(typeof(Avalonia.Controls.Primitives.ToggleButton));
        modeBar = Ui.Bar(new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = Flow, Children = { modes, Ui.Divider(), Ui.Button("close", Tip("Close", "Esc"), Close) } });
        toolBar = Ui.Bar(tools = new ToolBar(board));
        actionBar = Ui.Bar(new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = Flow, Children =
        {
            Ui.Button("open", Tip("Open in editor", "Ctrl+E"), Edit), Ui.Button("copy", Tip("Copy ({0} or {1})", "Ctrl+C|Enter"), Copy), Ui.Button("save", Tip("Save", "Ctrl+S"), Save),
            Ui.Button("pin",T("Pin to the screen"),() => Extract(true)), Ui.Button("text",T("Get text from picture"),() => Extract(false)),
            Ui.Divider(), Ui.Button("close", Tip("Close", "Esc"), Close),
        } });
        tools.Resized += ShowBars;

        Content = new Canvas { ClipToBounds = true, Children = { board, modeBar, toolBar, actionBar } };
        board.PointerPressed += (_, e) =>
        {
            board.Focus();
            if (e.Properties.IsLeftButtonPressed) Press(board.PixelAt(e), e.ClickCount);
        };
        board.PointerMoved += (_, e) =>
        {
            var p = board.PixelAt(e);
            lens = p;
            if (drag != Drag.None) { MoveTo(p, e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Meta)); return; }
            if (selection.IsEmpty) UpdateHover(p);
            board.Cursor = colorTarget == null ? CursorAt(p) : Cursors.Cross;
        };
        board.PointerExited += (_, _) => { lens = null; if (selection.IsEmpty) UpdateHover(null); };
        board.PointerReleased += (_, _) => Release();
        // Another program took the mouse, so the button release will never arrive here.
        board.PointerCaptureLost += (_, _) => Release();
        SetMode(mode, tell: false);
        Opened += (_, _) => { Activate(); board.Focus(); };
    }

    // ---- Picture -----------------------------------------------------------------------------------------------

    static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0));

    Geometry SelectionShape() => lasso is { Count: > 2 } ? new PathGeometry([new PathFigure(lasso[0], [new PolyLineSegment(lasso.Skip(1), true)], true)]) : new RectangleGeometry(selection);

    void PaintSelection(DrawingContext dc)
    {
        var (box, shape) = selection.IsEmpty ? (hover, hover.IsEmpty ? null : new RectangleGeometry(hover)) : (selection, SelectionShape());
        dc.DrawGeometry(Dim, null, shape == null ? new RectangleGeometry(full) : new GeometryGroup { Children = { new RectangleGeometry(full), shape } });
        if ((Preferences.Current.Magnifier || colorTarget != null) && mode == SnipMode.Rectangle && (selection.IsEmpty || drag is Drag.Select or Drag.Resize) && lens is { } p)
        {
            double r = 44 * scale, gap = 22 * scale, zoom = 6 * scale;
            var c = new Point(p.X + (p.X + 2*r + gap < full.Width ? 1 : -1) * (gap + r),
                Math.Clamp(p.Y, r, Math.Max(r, full.Height - r)));
            var circle = new EllipseGeometry(new Rect(c.X-r,c.Y-r,2*r,2*r));
            dc.PushClip(circle);
            dc.DrawGeometry(Brushes.Black, null, circle);
            dc.DrawImage(screen, new Rect(c.X-(p.X+.5)*zoom, c.Y-(p.Y+.5)*zoom, full.Width*zoom, full.Height*zoom));
            dc.Pop();
            dc.DrawGeometry(null, new Pen(Brushes.White, 2*scale), circle);
            dc.DrawRectangle(null, new Pen(Brushes.Black, scale), new Rect(c.X-zoom/2,c.Y-zoom/2,zoom,zoom));
        }
        if (shape == null) return;
        if (lasso != null) dc.DrawGeometry(null, new Pen(Brushes.White, 1.5 * scale) { DashStyle = new DashStyle([2, 2], 0) }, shape);
        else Box.DrawFrame(dc, box, Math.Max(1, Math.Round(scale)), handles: !selection.IsEmpty && drag != Drag.Select);
        PaintLabel(dc, box, $"{box.Width:0} × {box.Height:0}");
    }

    void PaintLabel(DrawingContext dc, Rect box, string label)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12 * scale, Brushes.White, 1);
        double width = text.Width + 12 * scale, height = text.Height + 4 * scale, y = box.Y - height - 8 * scale, x = Math.Min(box.X, full.Right - width);
        if (y < 0) y = box.Y + 8 * scale;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0x20, 0x20, 0x22)), null, new Rect(x, y, width, height), 5 * scale, 5 * scale);
        dc.DrawText(text, new Point(x + 6 * scale, y + 2 * scale));
    }

    /// <summary>The snip with every drawing as a layer of its own. A freeform snip is transparent outside its outline.</summary>
    public PaintDocument Compose()
    {
        board.CommitText();
        var cut = Imaging.Render((int)selection.Width, (int)selection.Height, dc =>
        {
            dc.PushTransform(new TranslateTransform(-selection.X, -selection.Y));
            dc.PushClip(SelectionShape());
            dc.DrawImage(screen, full);
        });
        var marks = board.Doc.Marks.Select(m => m.Moved(-(Vector)selection.TopLeft)).ToList();
        if (PointerAt is { } p && SelectionShape().FillContains(p))
        {
            var arrow = Imaging.Render((int)(20*scale), (int)(26*scale), dc =>
            {
                Point At(double x, double y) => new(x * scale, y * scale);
                var path = new PathGeometry([new PathFigure(At(1,1), [new PolyLineSegment([At(1,20),At(6,15),At(10,24),At(14,22),At(10,14),At(17,14)],true)],true)]);
                dc.DrawGeometry(Brushes.Black, new Pen(Brushes.White, scale), path);
            });
            marks.Insert(0, Mark.Picture(arrow, p - (Vector)selection.TopLeft));
        }
        return new PaintDocument(cut, marks);
    }

    // ---- Picking an area ---------------------------------------------------------------------------------------

    public void SetMode(SnipMode value, bool tell = true)
    {
        mode = value;
        foreach (RadioButton b in modes.Children) b.IsChecked = (SnipMode)b.Tag! == mode;
        Clear();
        if (!tell) return;
        ModeChanged?.Invoke(mode);
        if (mode == SnipMode.Screen) SelectAll();
    }

    /// <summary>Picks the whole display.</summary>
    public void SelectAll()
    {
        if (!selection.IsEmpty && board.Doc.CanUndo) { selection = full; lasso = null; ShowBars(); return; }
        Clear();
        Started?.Invoke();
        Select(full);
    }

    /// <summary>Back to the start, without a selection and drawings.</summary>
    public void Clear()
    {
        (selection, hover, lasso, drag) = (Rect.Empty, Rect.Empty, null, Drag.None);
        if (board.Doc.CanUndo || board.Doc.CanRedo || board.IsTyping) board.Doc = new PaintDocument(screen);
        ShowBars();
    }

    /// <summary>Makes this the picked area and shows the toolbars.</summary>
    public void Select(Rect area)
    {
        (selection, hover) = (area, Rect.Empty);
        ShowBars();
    }

    void UpdateHover(Point? p)
    {
        hover = mode != SnipMode.Window || p is not { } at ? Rect.Empty : windows.Select(w => (Rect?)Rect.Intersect(w, full)).FirstOrDefault(w => w!.Value.Contains(at)) ?? full;
        board.InvalidateVisual();
    }

    /// <summary>Box from one pixel to another including both, so the outermost row and column can be reached.</summary>
    static Rect Span(Point a, Point b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);

    // ---- Mouse -------------------------------------------------------------------------------------------------

    /// <summary>Mouse button pressed at a pixel.</summary>
    public void Press(Point p, int clicks = 1)
    {
        if (colorTarget != null)
        {
            var color = Board.SampleColor(screen,p);
            Close();
            colorTarget.SetPen(color,Board.Thickness);
            return;
        }
        bool typing = board.IsTyping;
        board.CommitText();
        (from, dragBox) = (p, selection);
        if (selection.IsEmpty)
        {
            Started?.Invoke();
            if (mode == SnipMode.Window) { UpdateHover(p); Select(hover); return; }
            BeginSelect(p);
        }
        // A click beside a text only ends the typing.
        else if (!typing) BeginEdit(p, clicks);
        ShowBars();
    }

    void BeginSelect(Point p)
    {
        drag = Drag.Select;
        if (mode == SnipMode.Freeform) lasso = [p];
        selection = Span(p, p);
    }

    void BeginEdit(Point p, int clicks)
    {
        if (!board.IsOnGrip(p))
        {
            handle = lasso == null ? Box.HandleAt(selection, p, 7 * scale) : -1;
            if (handle >= 0) { drag = Drag.Resize; return; }
            // The picked element shows its frame beside the selection too, so it can be grabbed there.
            if (!selection.Contains(p) && board.Picked?.Hit(p, 0) != true)
            {
                // Clicking beside the selection starts over, unless that would throw away drawings.
                if (board.Doc.Marks.Any()) board.Unpick();
                else { Clear(); BeginSelect(p); }
                return;
            }
        }
        if (board.Press(p, clicks)) drag = Drag.Board;
        else if (lasso == null) drag = Drag.Move;
    }

    /// <summary>Mouse moved with the button held.</summary>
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
                selection = Rect.Intersect(Span(from, shift ? Mark.Constrain(from, p, ShapeKind.Rectangle) : p), full);
                break;
            case Drag.Move: selection = Box.MoveInside(dragBox, p - from, full); break;
            case Drag.Resize:
                selection = Rect.Intersect(Box.Resize(dragBox, handle, p - from, shift), full);
                // Whole pixels only, and never thinner than one.
                selection = new Rect(Math.Round(selection.X), Math.Round(selection.Y), Math.Max(1, Math.Round(selection.Width)), Math.Max(1, Math.Round(selection.Height)));
                break;
            case Drag.Board: board.MoveTo(p, shift, free); break;
        }
        board.InvalidateVisual();
    }

    /// <summary>Mouse button released.</summary>
    public void Release()
    {
        if (drag == Drag.None) return;
        var was = drag;
        drag = Drag.None;
        if (was == Drag.Board) board.Release();
        // A click without dragging does not pick anything.
        if (was == Drag.Select && (selection.Width < 4 && selection.Height < 4 || lasso is { Count: < 3 })) Clear();
        ShowBars();
    }

    Cursor CursorAt(Point p)
    {
        if (selection.IsEmpty) return mode == SnipMode.Window ? Cursors.Hand : Cursors.Cross;
        if (!board.IsOnGrip(p))
        {
            if (lasso == null && Box.HandleAt(selection, p, 7 * scale) is >= 0 and var grip) return Box.CursorFor(grip);
            if (!selection.Contains(p) && board.Picked?.Hit(p, 0) != true) return board.Doc.Marks.Any() ? Cursors.Arrow : Cursors.Cross;
        }
        var cursor = board.CursorAt(p);
        return cursor == Cursors.Arrow && lasso == null ? Cursors.SizeAll : cursor;
    }

    // ---- Toolbars ----------------------------------------------------------------------------------------------

    void ShowBars()
    {
        board.Area = selection.IsEmpty ? null : SelectionShape();
        modeBar.IsVisible = selection.IsEmpty && drag == Drag.None;
        toolBar.IsVisible = actionBar.IsVisible = !selection.IsEmpty && drag is Drag.None or Drag.Board;
        var all = new Rect(0, 0, full.Width / scale, full.Height / scale);
        Size Measure(Border bar) { bar.Measure(Avalonia.Size.Infinity); return bar.DesiredSize; }
        void Place(Border bar, Rect at) { Canvas.SetLeft(bar, at.X); Canvas.SetTop(bar, at.Y); }
        // Below the menu bar, and below the camera of a MacBook.
        if (modeBar.IsVisible) Place(modeBar, new Rect((all.Width - Measure(modeBar).Width) / 2, 48, 0, 0));
        if (toolBar.IsVisible)
        {
            var (t, a) = PlaceBars(new Rect(selection.X / scale, selection.Y / scale, selection.Width / scale, selection.Height / scale), all, Measure(toolBar), Measure(actionBar), 8);
            Place(toolBar, t);
            Place(actionBar, a);
        }
        board.InvalidateVisual();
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
        if (t.IntersectsWith(a)) t.Y = a.Top - gap - tools.Height >= monitor.Top ? a.Top - gap - tools.Height : a.Bottom + gap;
        return (t, a);
    }

    // ---- Actions -----------------------------------------------------------------------------------------------

    void Extract(bool pin)
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        Close();
        if (pin) PictureActions.Pin(picture.Flatten());
        else PictureActions.Read(picture.Flatten());
        Completed?.Invoke(picture,false);
    }

    void Edit()
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        Close();
        EditRequested?.Invoke(picture);
        Completed?.Invoke(picture, false);
    }

    async void Copy()
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        await ImageActions.Copy(this, picture.Flatten());
        Close();
        Completed?.Invoke(picture, true);
    }

    async void Save()
    {
        if (selection.IsEmpty) return;
        var picture = Compose();
        Paused?.Invoke(true);
        string? path = null;
        try { path = await ImageActions.SaveAs(this, picture); }
        finally { if (path == null) Paused?.Invoke(false); }
        if (path != null) { Close(); Completed?.Invoke(picture, false); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (colorTarget != null && e.Key != Key.Escape) return;
        // While typing, only the text box sees the keys. Its own Esc drops the text.
        if (e.Handled || board.IsTyping) return;
        if (tools.IsTyping)
        {
            if (e.Key is Key.Enter or Key.Escape) { board.Focus(); e.Handled = true; }
            return;
        }
        bool command = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape: if (!board.Unpick()) Close(); break;
            case Key.Delete or Key.Back: board.Delete(); break;
            case Key.Enter when ExtractOnEnter is { } pin: Extract(pin); break;
            case Key.Enter: Copy(); break;
            case Key.C when command: Copy(); break;
            case Key.S when command: Save(); break;
            case Key.E when command: Edit(); break;
            case Key.Z when command && shift: board.Redo(); break;
            case Key.Z when command: board.Undo(); break;
            case Key.A when command: SelectAll(); break;
            case Key.V when !command: board.SetTool(null); break;
            case >= Key.D1 and <= Key.D4 when selection.IsEmpty && !command: SetMode((SnipMode)(e.Key - Key.D1)); break;
            default: e.Handled = false; break;
        }
    }
}
